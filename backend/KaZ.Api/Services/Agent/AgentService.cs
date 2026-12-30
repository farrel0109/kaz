using System.Text.Json;
using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;

namespace KaZ.Api.Services.Agent;

public sealed record ServiceResult<T>(T? Value, string? Error = null, int StatusCode = StatusCodes.Status200OK) where T : class
{
    public static ServiceResult<T> Conflict(string error) => new(null, error, StatusCodes.Status409Conflict);
    public static ServiceResult<T> NotFound(string error) => new(null, error, StatusCodes.Status404NotFound);
    public static ServiceResult<T> Invalid(string error) => new(null, error, StatusCodes.Status400BadRequest);
}

public class AgentService(AgentRepository repository, AgentRunner runner, RuleProposer proposer)
{
    private const string NoContext = "Belum ada target kas yang aktif atau catatan kas nyata.";
    private const string Busy = "Agen masih berjalan untuk target ini. Tunggu sampai selesai.";

    private sealed record ActionPayload(DateOnly Date);

    public async Task<ServiceResult<AgentRunResultResponse>> RunAsync(
        AgentRunTrigger trigger, CancellationToken cancellationToken)
    {
        if (await repository.GetContextAsync(cancellationToken) is not { } context)
            return ServiceResult<AgentRunResultResponse>.Conflict(NoContext);

        var goal = context.Cash.Goal;
        if (await repository.TryStartRunAsync(goal, trigger, cancellationToken) is not { } run)
            return ServiceResult<AgentRunResultResponse>.Conflict(Busy);

        try
        {
            var stepNo = 0;
            var outcome = await runner.RunAsync(
                context, trigger, step => repository.AddStepAsync(run, ++stepNo, step, cancellationToken), cancellationToken);

            if (outcome.Draft is not { } draft) return await FinishAsync(run, outcome);

            // Data bisa berubah selama agen berjalan, jadi hasilnya dihitung ulang dari database sebelum disimpan.
            var current = await repository.GetContextAsync(cancellationToken);
            if (current is null || !IsStillValid(current, draft))
                return await FinishAsync(run, new AgentOutcome(
                    AgentRunStatus.Failed, null, "Data berubah saat agen berjalan. Jalankan agen lagi.", CanRetry: true));

            var (plan, actions) = CreatePlan(current, draft);
            await repository.SavePlanAsync(run, plan, actions, outcome.Status, cancellationToken);
            return new(new AgentRunResultResponse(run.Id, outcome.Status, outcome.Message, outcome.CanRetry, ToResponse(plan, actions, current)));
        }
        catch
        {
            await repository.MarkRunFailedAsync(run);
            throw;
        }
    }

    public async Task<ServiceResult<RuleProposalResponse>> RejectAsync(
        Guid actionId, string reason, CancellationToken cancellationToken)
    {
        if (await repository.FindActionAsync(actionId, cancellationToken) is not { } found)
            return ServiceResult<RuleProposalResponse>.NotFound("Aksi tidak ditemukan.");
        var (action, plan) = found;
        if (action.Status != PlanActionStatus.Pending || plan.Status is not (PlanStatus.Proposed or PlanStatus.Rejected))
            return ServiceResult<RuleProposalResponse>.Conflict("Aksi ini sudah diputuskan atau rencananya sudah diganti.");
        if (await repository.GetContextAsync(cancellationToken) is not { } context || context.Cash.Goal.Id != plan.GoalId)
            return ServiceResult<RuleProposalResponse>.Conflict("Target rencana ini sudah tidak aktif.");
        if (await repository.TryStartRunAsync(context.Cash.Goal, AgentRunTrigger.RuleProposal, cancellationToken) is not { } run)
            return ServiceResult<RuleProposalResponse>.Conflict(Busy);

        try
        {
            // Penolakan disimpan sebelum memanggil LLM, supaya tidak hilang jika LLM gagal.
            if (!await repository.TryRejectAsync(action, cancellationToken))
            {
                await repository.FinishRunAsync(run, AgentRunStatus.Failed);
                return ServiceResult<RuleProposalResponse>.Conflict("Aksi ini sudah diputuskan.");
            }

            var (proposal, step) = await proposer.ProposeAsync(context, action, reason, cancellationToken);
            await repository.AddStepAsync(run, 1, step, cancellationToken);
            await repository.FinishRunAsync(run, proposal.FromLlm ? AgentRunStatus.Completed : AgentRunStatus.Failed);
            return new(new RuleProposalResponse(proposal.RuleType, proposal.ValidUntil, proposal.Reason, proposal.FromLlm));
        }
        catch
        {
            await repository.MarkRunFailedAsync(run);
            throw;
        }
    }

    public async Task<ServiceResult<AgentRunResultResponse>> ConfirmRuleAsync(
        Guid actionId, ConfirmRuleRequest request, CancellationToken cancellationToken)
    {
        if (await repository.FindActionAsync(actionId, cancellationToken) is not { } found)
            return ServiceResult<AgentRunResultResponse>.NotFound("Aksi tidak ditemukan.");
        var (action, plan) = found;
        if (action.Status != PlanActionStatus.Rejected || plan.Status != PlanStatus.Rejected)
            return ServiceResult<AgentRunResultResponse>.Conflict("Aturan hanya bisa dikonfirmasi untuk aksi yang baru ditolak.");
        if (await repository.GetContextAsync(cancellationToken) is not { } context)
            return ServiceResult<AgentRunResultResponse>.Conflict(NoContext);
        if (!RuleProposer.AllowedTypes(action.ActionType).Contains(request.RuleType))
            return ServiceResult<AgentRunResultResponse>.Invalid("Jenis aturan tidak cocok dengan aksi yang ditolak.");
        if (request.ValidUntil < context.Today)
            return ServiceResult<AgentRunResultResponse>.Invalid("Masa berlaku aturan sudah lewat.");

        var rule = new OwnerRule
        {
            Id = Guid.NewGuid(),
            BusinessId = action.BusinessId,
            CustomerId = context.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId)?.CustomerId,
            SupplierId = context.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId)?.SupplierId,
            RuleType = request.RuleType,
            Reason = request.Reason,
            ValidUntil = request.ValidUntil
        };
        // Konfirmasi yang diulang setelah agen gagal tidak boleh menggandakan aturan.
        if (!context.Rules.Any(r => r.RuleType == rule.RuleType && r.CustomerId == rule.CustomerId
            && r.SupplierId == rule.SupplierId && r.ValidUntil == rule.ValidUntil))
            await repository.AddRuleAsync(rule, cancellationToken);

        return await RunAsync(AgentRunTrigger.ActionRejected, cancellationToken);
    }

    public async Task<List<PlanResponse>> GetPlansAsync(CancellationToken cancellationToken)
    {
        var plans = await repository.GetPlansAsync(cancellationToken);
        var context = await repository.GetContextAsync(cancellationToken);
        var actions = (await repository.GetActionsAsync(cancellationToken)).ToLookup(a => a.PlanId);
        return plans.ConvertAll(p => ToResponse(p, actions[p.Id], context));
    }

    public async Task<AgentRunResponse?> GetRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (await repository.FindRunAsync(runId, cancellationToken) is not { } run) return null;
        var steps = await repository.GetStepsAsync(runId, cancellationToken);
        return new AgentRunResponse(
            run.Id, run.Trigger, run.Status, run.StartedAt, run.FinishedAt, steps.Sum(s => s.TokenCount),
            steps.ConvertAll(s => new AgentStepResponse(
                s.StepNo, s.ToolName, JsonSerializer.Deserialize<JsonElement>(s.Input),
                JsonSerializer.Deserialize<JsonElement>(s.Output), s.DurationMs, s.TokenCount, s.Model)));
    }

    private async Task<ServiceResult<AgentRunResultResponse>> FinishAsync(AgentRun run, AgentOutcome outcome)
    {
        await repository.FinishRunAsync(run, outcome.Status);
        return new(new AgentRunResultResponse(run.Id, outcome.Status, outcome.Message, outcome.CanRetry, null));
    }

    private static bool IsStillValid(AgentContext current, PlanDraft draft)
    {
        var projection = draft.Infeasible ? PlanPolicy.BestCase(current) : PlanPolicy.Evaluate(current, draft.Actions).Projection;
        return projection is not null
            && projection.AtTarget == draft.Projection.AtTarget && projection.Lowest == draft.Projection.Lowest;
    }

    private static (Plan Plan, List<PlanAction> Actions) CreatePlan(AgentContext context, PlanDraft draft)
    {
        var goal = context.Cash.Goal;
        var plan = new Plan
        {
            Id = Guid.NewGuid(),
            BusinessId = goal.BusinessId,
            GoalId = goal.Id,
            ProjectedCash = draft.Projection.AtTarget.Cash,
            Explanation = draft.Explanation,
            Status = draft.Infeasible ? PlanStatus.Infeasible : PlanStatus.Proposed
        };
        var actions = draft.Actions.Select((action, index) =>
        {
            var (cashImpact, certainty) = PlanPolicy.Impact(context, action);
            return new PlanAction
            {
                Id = Guid.NewGuid(),
                BusinessId = goal.BusinessId,
                PlanId = plan.Id,
                ActionType = action.Type,
                TargetId = action.TargetId,
                CashImpact = cashImpact,
                Certainty = certainty,
                Payload = JsonSerializer.Serialize(new ActionPayload(action.Date)),
                IdempotencyKey = $"{plan.Id:N}-{index + 1:D3}"
            };
        }).ToList();
        return (plan, actions);
    }

    private static PlanResponse ToResponse(Plan plan, IEnumerable<PlanAction> actions, AgentContext? context) => new(
        plan.Id, plan.Version, plan.Status, plan.ProjectedCash, plan.Explanation,
        actions.Select(a => new PlanActionResponse(
            a.Id, a.ActionType, a.TargetId, TargetName(a, context),
            JsonSerializer.Deserialize<ActionPayload>(a.Payload)!.Date, a.CashImpact, a.Certainty, a.Status)).ToList());

    private static string TargetName(PlanAction action, AgentContext? context)
    {
        var invoice = context?.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId);
        var po = context?.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId);
        return context?.Customers.FirstOrDefault(c => c.Id == invoice?.CustomerId)?.Name
            ?? context?.Suppliers.FirstOrDefault(s => s.Id == po?.SupplierId)?.Name
            ?? "";
    }
}
