using System.Text.Json;
using KaZ.Api.Contracts;
using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

/// <summary>Isi langkah penutup run yang berhenti tanpa rencana.</summary>
public sealed record StoppedOutput(string Message, bool CanRetry);

/// <summary>Menyusun jawaban API tentang rencana dan run dari data yang sudah dibaca. Tidak membuka database dan tidak memanggil LLM.</summary>
public static class AgentResponses
{
    private const string Crashed = "Agen berhenti karena kesalahan di server. Silakan coba lagi.";

    public static AgentRunResponse OfRun(AgentRun run, List<AgentStep> steps, AgentContext? context)
    {
        var codes = context is null ? null : new CodeNames(context);

        var stopped = steps.LastOrDefault(s => s.ToolName == AgentService.StoppedStep) is { } last
            ? JsonSerializer.Deserialize<StoppedOutput>(last.Output)
            : null;
        // Run yang gagal tanpa langkah penutup berarti prosesnya terputus.
        if (run.Status == AgentRunStatus.Failed) stopped ??= new StoppedOutput(Crashed, CanRetry: true);

        return new AgentRunResponse(
            run.Id, run.Trigger, run.Status, stopped?.Message, stopped?.CanRetry ?? false,
            run.StartedAt, run.FinishedAt, steps.Sum(s => s.TokenCount),
            steps.ConvertAll(s => OfStep(s, codes)));
    }

    public static PlanResponse OfPlan(
        Plan plan, IEnumerable<PlanAction> actions, AgentContext? context, IReadOnlyDictionary<Guid, string> messages)
    {
        var rows = actions.Select(a => (Action: a, Payload: ActionContent.ReadPayload(a))).ToList();
        var proposed = rows.ConvertAll(r => ActionContent.ToProposed(r.Action));
        // Aksi yang ditolak tidak akan berjalan, jadi tidak ikut dihitung.
        var kept = proposed.Where((_, i) => rows[i].Action.Status != PlanActionStatus.Rejected).ToList();
        // Dihitung dari data terbaru. Null jika rencana lama sudah tidak bisa dijalankan pada data sekarang.
        var isInfeasible = plan.Status == PlanStatus.Infeasible;
        var isExecuted = plan.Status == PlanStatus.Executed;
        var projection = context is null ? null
            : isInfeasible ? PlanPolicy.BestCase(context)
            // Rencana yang sudah berjalan dihitung dari kabar terbaru, misalnya janji bayar yang mundur.
            : isExecuted ? PlanPolicy.Simulate(context, []).Projection
            : PlanPolicy.Simulate(context, kept).Projection;
        var breaksRule = context is not null && plan.Status == PlanStatus.Proposed && kept.Exists(a => PlanPolicy.BreaksRule(context, a));
        var ownTargets = proposed.Select(a => a.TargetId).ToHashSet();
        var others = context?.Sent.Where(s => !ownTargets.Contains(s.TargetId)).ToList();

        return new PlanResponse(
            plan.Id, plan.Version, plan.Status, plan.ProjectedCash, plan.Explanation,
            projection is null ? null : CashSummary.Of(projection, isInfeasible),
            others is { Count: > 0 } ? CashEngine.Simulate(context!.Cash, others).Projection?.AtTarget.Cash : null,
            rows.Select((r, i) =>
            {
                var po = context?.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == r.Action.TargetId);
                var content = context is null || plan.Status != PlanStatus.Proposed || breaksRule ? null : ActionContent.Of(context, proposed[i]);
                var promised = isExecuted ? context?.Cash.Invoices.FirstOrDefault(i => i.Id == r.Action.TargetId)?.PromisedDate : null;
                var isExpected = isExecuted && context?.SentIds.Contains(r.Action.Id) == true;
                // Kabar terbaru menggantikan perkiraan lama: janji pelanggan, pembayaran sebagian, dan jawaban supplier.
                var (cashImpact, certainty) = !isExecuted || context is null ? (r.Action.CashImpact, r.Action.Certainty)
                    : isExpected ? PlanPolicy.Impact(context, context.Sent.Single(s => s.TargetId == r.Action.TargetId))
                    : (0m, r.Action.SupplierAnswer == SupplierAnswer.Agreed ? CashCertainty.Certain : r.Action.Certainty);
                var date = r.Action.AgreedDate ?? promised ?? r.Payload.Date;
                return new PlanActionResponse(
                    r.Action.Id, r.Action.ActionType, r.Action.TargetId, TargetName(r.Action, context), date,
                    cashImpact, certainty, r.Action.Status, r.Payload.Reason ?? "", promised,
                    !isExecuted && projection is { TargetMet: true } && kept.Contains(proposed[i]) && PlanPolicy.IsOptional(context!, kept, proposed[i]),
                    po?.StockDaysLeftOn(context!.Today), context is null ? null : ActionReasons.StockWarning(context, proposed[i] with { Date = date }),
                    messages.GetValueOrDefault(r.Action.Id) ?? content?.Body, content?.Hash, r.Action.SupplierAnswer, isExpected);
            }).ToList(), breaksRule);
    }

    private static string TargetName(PlanAction action, AgentContext? context)
    {
        var invoice = context?.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId);
        var po = context?.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId);
        return context?.Customers.FirstOrDefault(c => c.Id == invoice?.CustomerId)?.Name
            ?? context?.Suppliers.FirstOrDefault(s => s.Id == po?.SupplierId)?.Name
            ?? "";
    }

    private static AgentStepResponse OfStep(AgentStep step, CodeNames? codes)
    {
        var input = JsonSerializer.Deserialize<JsonElement>(step.Input);
        var output = JsonSerializer.Deserialize<JsonElement>(step.Output);
        return new AgentStepResponse(
            step.StepNo, StepSummary.Of(step.ToolName, input, output, codes),
            step.ToolName, input, output, step.DurationMs, step.TokenCount, step.Model);
    }
}
