using System.Text.Json;
using System.Text.Json.Serialization;
using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services.Agent;

public sealed record ServiceResult<T>(T? Value, string? Error = null, int StatusCode = StatusCodes.Status200OK) where T : class
{
    public static ServiceResult<T> Conflict(string error) => new(null, error, StatusCodes.Status409Conflict);
    public static ServiceResult<T> NotFound(string error) => new(null, error, StatusCodes.Status404NotFound);
    public static ServiceResult<T> TooMany(string error) => new(null, error, StatusCodes.Status429TooManyRequests);
    public static ServiceResult<T> Invalid(string error) => new(null, error, StatusCodes.Status400BadRequest);
}

public class AgentService(
    AgentRepository repository, AgentRunner runner, RuleProposer proposer, AgentJobQueue queue,
    IOptions<DemoOptions> demo, IOptions<BusinessOptions> real, TimeProvider clock)
{
    /// <summary>Langkah terakhir run yang berhenti tanpa rencana. Isinya pesan untuk pemilik.</summary>
    public const string StoppedStep = "berhenti";

    /// <summary>Langkah pertama run otomatis. Isinya penyebab pemeriksaan ulang, bukan pemanggilan tool.</summary>
    public const string DataChangedStep = "data_berubah";

    public const string NoContext = "Belum ada target kas yang aktif atau catatan kas nyata.";
    private const string Busy = "Agen masih berjalan untuk target ini. Tunggu sampai selesai.";
    private const string NotNeeded = "Rencana baru tidak diperlukan.";
    private const string DailyLimit = "Batas pemakaian agen untuk hari ini sudah habis. Coba lagi besok.";
    private const string AlreadyExecuted = "Rencana untuk target ini sudah dijalankan.";
    private const string StillOnTrack = "Rencana sudah dijalankan dan targetnya masih tercapai, jadi tidak perlu rencana baru.";
    private const string Crashed = "Agen berhenti karena kesalahan di server. Silakan coba lagi.";

    private sealed record StoppedOutput(string Message, bool CanRetry);

    /// <summary>Mencatat run baru dan langsung kembali. Agennya dijalankan oleh AgentWorker.</summary>
    public async Task<ServiceResult<AgentRunStartedResponse>> StartAsync(
        AgentRunTrigger trigger, CancellationToken cancellationToken)
    {
        if (await repository.GetContextAsync(cancellationToken) is not { } context)
            return ServiceResult<AgentRunStartedResponse>.Conflict(NoContext);
        // Setelah eksekusi, rencana lanjutan hanya dibuat jika kabar baru membuat target tidak lagi tercapai.
        if (context.ExecutedVersion > 0 && PlanPolicy.Simulate(context, []).Projection is { TargetMet: true })
            return ServiceResult<AgentRunStartedResponse>.Conflict(StillOnTrack);

        var started = await TryStartLimitedAsync(context.Cash.Goal, trigger, cancellationToken);
        if (started.Value is not { } run) return new(null, started.Error, started.StatusCode);
        queue.Add(new AgentJob(run.BusinessId, run.Id));
        return new(new AgentRunStartedResponse(run.Id));
    }

    /// <summary>
    /// Pemeriksaan otomatis setelah data berubah. Kode menghitung kas lebih dulu, dan agen hanya dimulai jika rencana baru diperlukan.
    /// Hasilnya tetap usulan, sama seperti run yang dimulai pemilik.
    /// </summary>
    public async Task<RecheckResult> RecheckAsync(DataChange changes, CancellationToken cancellationToken)
    {
        if (await repository.GetContextAsync(cancellationToken) is not { } before) return RecheckResult.NotNeeded;
        var isNeeded = true;
        var started = await TryStartLimitedAsync(before.Cash.Goal, AgentRunTrigger.DataChanged, cancellationToken, async run =>
        {
            // Dihitung setelah run tercatat, supaya penolakan atau rencana lain tidak bisa menyelip di antaranya.
            isNeeded = await repository.GetContextAsync(cancellationToken) is { } context
                && await ProjectAsync(context, cancellationToken) is not { TargetMet: true }
                && (changes == DataChange.MorningCheck
                    ? await IsNeededThisMorningAsync(context, cancellationToken)
                    : !await repository.IsOwnerDecidingAsync(context.Cash.Goal.Id, null, cancellationToken));
            if (isNeeded) await repository.AddStepAsync(run, 1, await DescribeCauseAsync(changes, cancellationToken), cancellationToken);
            return isNeeded;
        });

        if (started.Value is { } saved)
        {
            queue.Add(new AgentJob(saved.BusinessId, saved.Id));
            return RecheckResult.Started;
        }
        return !isNeeded ? RecheckResult.NotNeeded
            : started.StatusCode == StatusCodes.Status429TooManyRequests ? RecheckResult.LimitReached
            : RecheckResult.Busy;
    }

    /// <summary>
    /// Pagi hari belum tentu ada yang berubah. Target yang sudah terbukti mustahil tidak diperiksa ulang setiap hari,
    /// dan penolakan kemarin yang aturannya tidak pernah dipilih tidak menahan agen selamanya.
    /// </summary>
    private async Task<bool> IsNeededThisMorningAsync(AgentContext context, CancellationToken cancellationToken)
    {
        var goalId = context.Cash.Goal.Id;
        if (await repository.IsLatestPlanInfeasibleAsync(goalId, cancellationToken) && !PlanPolicy.BestCase(context).TargetMet) return false;
        var zone = (await repository.GetBusinessAsync(cancellationToken)).TimeZone;
        return !await repository.IsOwnerDecidingAsync(goalId, zone is { } z ? BusinessClock.StartOfDay(z, clock.GetUtcNow()) : null, cancellationToken);
    }

    private async Task<StepRecord> DescribeCauseAsync(DataChange changes, CancellationToken cancellationToken)
    {
        IReadOnlyList<MorningEvent>? events = null;
        if (changes.HasFlag(DataChange.MorningCheck) && await repository.GetContextAsync(cancellationToken) is { } context)
            events = MorningCheck.FindCauses(context, await repository.GetExecutedCollectionsAsync(context.Cash.Goal.Id, cancellationToken));
        return new StepRecord(DataChangedStep, "{}", JsonSerializer.Serialize(
            new { penyebab = changes.ToString(), kejadian = events }, CauseOptions), 0, 0, null);
    }

    private static readonly JsonSerializerOptions CauseOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Kas dengan rencana yang sedang diajukan. Jika rencana itu tidak ada atau tidak lagi sah, kas tanpa rencana itu.</summary>
    public async Task<CashProjection?> ProjectAsync(AgentContext context, CancellationToken cancellationToken)
    {
        var without = PlanPolicy.Simulate(context, []).Projection;
        if (without is { TargetMet: true }) return without;
        var proposed = await repository.GetProposedActionsAsync(context.Cash.Goal.Id, cancellationToken);
        return proposed.Count == 0 ? without : PlanPolicy.Evaluate(context, proposed.ConvertAll(ActionContent.ToProposed)).Projection ?? without;
    }

    /// <summary>Alasan agen tidak bisa dijalankan lagi, atau null jika jatahnya masih ada. Tidak memakai jatah.</summary>
    public async Task<string?> FindLimitErrorAsync(CancellationToken cancellationToken)
    {
        var limit = await GetLimitAsync(cancellationToken);
        if (await repository.CountLimitedRunsAsync(limit.Since, null, cancellationToken) >= limit.Max) return limit.Message;
        var usage = await repository.FindDailyUsageAsync(UsageDay, cancellationToken) ?? new AgentUsage();
        return usage.RunCount >= demo.Value.RunsPerDay || usage.BusinessRunCount >= limit.SharedPerDay ? DailyLimit : null;
    }

    /// <summary>Hari UTC, karena hitungan ini dipakai bersama oleh usaha di semua zona waktu.</summary>
    private DateOnly UsageDay => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <param name="Since">Awal hitungan. Null untuk demo, yang dihitung per sesi.</param>
    /// <param name="SharedPerDay">Batas bersama usaha nyata. Null untuk demo.</param>
    private sealed record RunLimit(int Max, DateTimeOffset? Since, int? SharedPerDay, string Message);

    private async Task<RunLimit> GetLimitAsync(CancellationToken cancellationToken) =>
        (await repository.GetBusinessAsync(cancellationToken)).TimeZone is { } zone
            ? new(real.Value.RunsPerDay, BusinessClock.StartOfDay(zone, clock.GetUtcNow()), real.Value.SharedRunsPerDay,
                $"Usaha ini sudah memakai {real.Value.RunsPerDay} kali jalan agen hari ini. Coba lagi besok.")
            : new(demo.Value.RunsPerSession, null, null,
                $"Sesi demo ini sudah memakai {demo.Value.RunsPerSession} kali jalan agen. Keluar, lalu mulai sesi baru.");

    /// <summary>Mencatat run yang memakai jatah sesi atau usaha, dan jatah harian aplikasi. Jika salah satu habis, keduanya dibatalkan.</summary>
    /// <param name="confirm">Dijalankan di transaksi yang sama. False membatalkan run tanpa memakai jatah.</param>
    public async Task<ServiceResult<AgentRun>> TryStartLimitedAsync(
        CashGoal goal, AgentRunTrigger trigger, CancellationToken cancellationToken, Func<AgentRun, Task<bool>>? confirm = null)
    {
        await using var transaction = await repository.BeginAsync(cancellationToken);
        if (await repository.TryStartRunAsync(goal, trigger, cancellationToken) is not { } run)
            return ServiceResult<AgentRun>.Conflict(Busy);
        if (confirm is not null && !await confirm(run)) return ServiceResult<AgentRun>.Conflict(NotNeeded);
        var limit = await GetLimitAsync(cancellationToken);
        if (await repository.CountLimitedRunsAsync(limit.Since, run.Id, cancellationToken) >= limit.Max)
            return ServiceResult<AgentRun>.TooMany(limit.Message);
        if (!await repository.TryUseDailyRunAsync(UsageDay, demo.Value.RunsPerDay, limit.SharedPerDay, cancellationToken))
            return ServiceResult<AgentRun>.TooMany(DailyLimit);
        await transaction.CommitAsync(cancellationToken);
        return new(run);
    }

    public async Task ExecuteAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunningRunAsync(runId, cancellationToken)
            ?? throw new InvalidOperationException("Run tidak ditemukan di usaha ini atau sudah selesai.");
        // Run otomatis sudah punya satu langkah, yaitu penyebabnya.
        var stepNo = await repository.CountStepsAsync(run.Id, cancellationToken);
        try
        {
            if (await repository.GetContextAsync(cancellationToken) is not { } context)
            {
                await StopAsync(new AgentOutcome(AgentRunStatus.Failed, null, NoContext));
                return;
            }

            var outcome = await runner.RunAsync(
                context, run.Trigger, step => repository.AddStepAsync(run, ++stepNo, step, cancellationToken), cancellationToken);
            if (outcome.Draft is not { } draft)
            {
                await StopAsync(outcome);
                return;
            }

            // Data bisa berubah selama agen berjalan, jadi hasilnya dihitung ulang dari database sebelum disimpan.
            var current = await repository.GetContextAsync(cancellationToken);
            if (current is not null && current.ExecutedVersion != context.ExecutedVersion)
            {
                await StopAsync(new AgentOutcome(AgentRunStatus.Failed, null, AlreadyExecuted));
                return;
            }
            if (current is null || !IsStillValid(current, draft))
            {
                await StopAsync(new AgentOutcome(
                    AgentRunStatus.Failed, null, "Data berubah saat agen berjalan. Jalankan agen lagi.", CanRetry: true));
                return;
            }

            var (plan, actions) = CreatePlan(current, draft);
            if (!await repository.TrySavePlanAsync(run, plan, actions, current.ExecutedVersion, outcome.Status, cancellationToken))
                await StopAsync(new AgentOutcome(AgentRunStatus.Failed, null, AlreadyExecuted));
        }
        catch
        {
            await repository.MarkRunFailedAsync(run);
            throw;
        }

        async Task StopAsync(AgentOutcome outcome)
        {
            await repository.AddStepAsync(run, ++stepNo, new StepRecord(
                StoppedStep, "{}", JsonSerializer.Serialize(new StoppedOutput(outcome.Message, outcome.CanRetry)), 0, 0, null), cancellationToken);
            await repository.FinishRunAsync(run, outcome.Status);
        }
    }

    public async Task<ServiceResult<RuleProposalResponse>> RejectAsync(
        Guid actionId, string reason, CancellationToken cancellationToken)
    {
        if (await repository.FindActionAsync(actionId, cancellationToken) is not { } found)
            return ServiceResult<RuleProposalResponse>.NotFound("Aksi tidak ditemukan.");
        var (action, plan) = found;
        if (action.Status is not (PlanActionStatus.Pending or PlanActionStatus.Approved) || plan.Status is not (PlanStatus.Proposed or PlanStatus.Rejected))
            return ServiceResult<RuleProposalResponse>.Conflict("Aksi ini sudah diputuskan atau rencananya sudah diganti.");
        if (await repository.GetContextAsync(cancellationToken) is not { } context || context.Cash.Goal.Id != plan.GoalId)
            return ServiceResult<RuleProposalResponse>.Conflict("Target rencana ini sudah tidak aktif.");
        if (await repository.TryStartRunAsync(context.Cash.Goal, AgentRunTrigger.RuleProposal, cancellationToken) is not { } run)
            return ServiceResult<RuleProposalResponse>.Conflict(Busy);

        try
        {
            // Penolakan disimpan sebelum memanggil LLM, supaya tidak hilang jika LLM gagal.
            if (!await repository.TryRejectAsync(action, reason, ActionContent.Of(context, ActionContent.ToProposed(action))?.Hash ?? "", cancellationToken))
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

    public async Task<ServiceResult<AgentRunStartedResponse>> ConfirmRuleAsync(
        Guid actionId, ConfirmRuleRequest request, CancellationToken cancellationToken)
    {
        if (await repository.FindActionAsync(actionId, cancellationToken) is not { } found)
            return ServiceResult<AgentRunStartedResponse>.NotFound("Aksi tidak ditemukan.");
        var (action, plan) = found;
        if (action.Status != PlanActionStatus.Rejected || plan.Status != PlanStatus.Rejected)
            return ServiceResult<AgentRunStartedResponse>.Conflict("Aturan hanya bisa dikonfirmasi untuk aksi yang baru ditolak.");
        if (await repository.GetContextAsync(cancellationToken) is not { } context)
            return ServiceResult<AgentRunStartedResponse>.Conflict(NoContext);
        if (!RuleProposer.AllowedTypes(action.ActionType).Contains(request.RuleType))
            return ServiceResult<AgentRunStartedResponse>.Invalid("Jenis aturan tidak cocok dengan aksi yang ditolak.");
        if (request.ValidUntil < context.Today)
            return ServiceResult<AgentRunStartedResponse>.Invalid("Masa berlaku aturan sudah lewat.");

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

        return await StartAsync(AgentRunTrigger.ActionRejected, cancellationToken);
    }

    public async Task<List<PlanResponse>> GetPlansAsync(CancellationToken cancellationToken)
    {
        var context = await repository.GetContextAsync(cancellationToken);
        var plans = await repository.GetPlansAsync(context?.Cash.Goal.Id, cancellationToken);
        var actions = (await repository.GetActionsAsync(cancellationToken)).ToLookup(a => a.PlanId);
        var messages = await repository.GetMessagesAsync(cancellationToken);
        return plans.ConvertAll(p => ToResponse(p, actions[p.Id], context, messages));
    }

    public async Task<AgentRunResponse?> GetRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (await repository.FindRunAsync(runId, cancellationToken) is not { } run) return null;
        var steps = await repository.GetStepsAsync(runId, cancellationToken);
        var context = await repository.GetContextAsync(cancellationToken);
        var codes = context is null ? null : new CodeNames(context);

        var stopped = steps.LastOrDefault(s => s.ToolName == StoppedStep) is { } last
            ? JsonSerializer.Deserialize<StoppedOutput>(last.Output)
            : null;
        // Run yang gagal tanpa langkah penutup berarti prosesnya terputus.
        if (run.Status == AgentRunStatus.Failed) stopped ??= new StoppedOutput(Crashed, CanRetry: true);

        return new AgentRunResponse(
            run.Id, run.Trigger, run.Status, stopped?.Message, stopped?.CanRetry ?? false,
            run.StartedAt, run.FinishedAt, steps.Sum(s => s.TokenCount),
            steps.ConvertAll(s => ToResponse(s, codes)));
    }

    private static AgentStepResponse ToResponse(AgentStep step, CodeNames? codes)
    {
        var input = JsonSerializer.Deserialize<JsonElement>(step.Input);
        var output = JsonSerializer.Deserialize<JsonElement>(step.Output);
        return new AgentStepResponse(
            step.StepNo, StepSummary.Of(step.ToolName, input, output, codes),
            step.ToolName, input, output, step.DurationMs, step.TokenCount, step.Model);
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
                Payload = JsonSerializer.Serialize(new ActionPayload(action.Date, draft.Reasons[index])),
                IdempotencyKey = $"{plan.Id:N}-{index + 1:D3}"
            };
        }).ToList();
        return (plan, actions);
    }

    private static PlanResponse ToResponse(Plan plan, IEnumerable<PlanAction> actions, AgentContext? context, IReadOnlyDictionary<Guid, string> messages)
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
        var ownTargets = proposed.Select(a => a.TargetId).ToHashSet();
        var others = context?.Sent.Where(s => !ownTargets.Contains(s.TargetId)).ToList();

        return new PlanResponse(
            plan.Id, plan.Version, plan.Status, plan.ProjectedCash, plan.Explanation,
            projection is null ? null : CashSummary.Of(projection, isInfeasible),
            others is { Count: > 0 } ? CashEngine.Simulate(context!.Cash, others).Projection?.AtTarget.Cash : null,
            rows.Select((r, i) =>
            {
                var po = context?.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == r.Action.TargetId);
                var content = context is null || plan.Status != PlanStatus.Proposed ? null : ActionContent.Of(context, proposed[i]);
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
            }).ToList());
    }

    private static string TargetName(PlanAction action, AgentContext? context)
    {
        var invoice = context?.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId);
        var po = context?.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId);
        return context?.Customers.FirstOrDefault(c => c.Id == invoice?.CustomerId)?.Name
            ?? context?.Suppliers.FirstOrDefault(s => s.Id == po?.SupplierId)?.Name
            ?? "";
    }
}
