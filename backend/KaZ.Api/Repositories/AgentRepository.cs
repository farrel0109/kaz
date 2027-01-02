using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace KaZ.Api.Repositories;

public class AgentRepository(AppDbContext db, CashDataRepository cashData)
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    /// <summary>Null jika tidak ada target aktif yang belum lewat, atau belum ada catatan kas nyata di demo.</summary>
    public async Task<AgentContext?> GetContextAsync(CancellationToken cancellationToken)
    {
        var cash = await cashData.GetForActiveGoalAsync(cancellationToken);
        if (cash?.Today is not { } today || cash.Goal.TargetDate < today) return null;

        var executed = await (
            from action in db.PlanActions.AsNoTracking()
            join plan in db.Plans on action.PlanId equals plan.Id
            where plan.GoalId == cash.Goal.Id && plan.Status == PlanStatus.Executed
            orderby plan.Version descending
            select new
            {
                Action = action, plan.Version,
                SentAt = db.OutboundMessages.Where(m => m.ActionId == action.Id).Select(m => (DateTimeOffset?)m.SentAt).FirstOrDefault()
            }).ToListAsync(cancellationToken);
        var zone = await db.Businesses.Select(b => b.TimeZone).SingleAsync(cancellationToken) ?? BusinessTimeZone.WIB;
        // Yang sudah dijawab supplier tidak dihitung dari aksinya: kesepakatan sudah ada di jadwal PO, dan penolakan berarti tidak jadi.
        var sent = PlanPolicy.StillExpected(cash, executed.Where(e => e.Action.SupplierAnswer is null).DistinctBy(e => e.Action.TargetId)
            .Select(e => new SentAction(e.Action.Id, ActionContent.ToProposed(e.Action),
                e.SentAt is { } at ? BusinessClock.Today(zone, at) : DateOnly.MinValue)));

        return new AgentContext(
            cash,
            await db.Customers.AsNoTracking().ToListAsync(cancellationToken),
            await db.Suppliers.AsNoTracking().ToListAsync(cancellationToken),
            await db.OwnerRules.AsNoTracking().ToListAsync(cancellationToken),
            await db.PlanActions
                .Where(a => (a.Status == PlanActionStatus.Rejected || a.SupplierAnswer == SupplierAnswer.Refused)
                    && db.Plans.Any(p => p.Id == a.PlanId && p.GoalId == cash.Goal.Id))
                .Select(a => new RejectedAction(a.ActionType, a.TargetId))
                .ToHashSetAsync(cancellationToken))
        {
            Sent = [.. sent.Select(s => s.Action)],
            SentIds = sent.Select(s => s.ActionId).ToHashSet(),
            ExecutedVersion = executed.Count == 0 ? 0 : executed[0].Version
        };
    }

    /// <summary>Tagihan yang pesannya sudah dijalankan untuk target ini, dari versi terbaru.</summary>
    public async Task<List<ProposedAction>> GetExecutedCollectionsAsync(Guid goalId, CancellationToken cancellationToken) =>
        [.. (await (
            from action in db.PlanActions.AsNoTracking()
            join plan in db.Plans on action.PlanId equals plan.Id
            where plan.GoalId == goalId && plan.Status == PlanStatus.Executed && action.ActionType == PlanActionType.CollectInvoice
            orderby plan.Version descending
            select action).ToListAsync(cancellationToken)).DistinctBy(a => a.TargetId).Select(ActionContent.ToProposed)];

    /// <summary>Null jika masih ada agen lain yang berjalan untuk target ini.</summary>
    public async Task<AgentRun?> TryStartRunAsync(CashGoal goal, AgentRunTrigger trigger, CancellationToken cancellationToken)
    {
        // Proses yang mati mendadak tidak boleh mengunci target selamanya.
        var staleBefore = DateTimeOffset.UtcNow - StaleAfter;
        await db.AgentRuns.Where(r => r.Status == AgentRunStatus.Running && r.StartedAt < staleBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, AgentRunStatus.Failed)
                .SetProperty(r => r.FinishedAt, DateTimeOffset.UtcNow), cancellationToken);

        var run = new AgentRun
        {
            Id = Guid.NewGuid(),
            BusinessId = goal.BusinessId,
            GoalId = goal.Id,
            Trigger = trigger,
            StartedAt = DateTimeOffset.UtcNow
        };
        db.AgentRuns.Add(run);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return run;
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(run).State = EntityState.Detached;
            return null;
        }
    }

    /// <summary>True selama ada agen yang berjalan di usaha ini, termasuk yang membaca alasan penolakan atau balasan pelanggan.</summary>
    public Task<bool> IsRunningAsync(CancellationToken cancellationToken)
    {
        var staleBefore = DateTimeOffset.UtcNow - StaleAfter;
        return db.AgentRuns.AnyAsync(r => r.Status == AgentRunStatus.Running && r.StartedAt >= staleBefore, cancellationToken);
    }

    public Task<IDbContextTransaction> BeginAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(cancellationToken);

    /// <summary>Usulan aturan tidak dihitung, karena jumlahnya sudah dibatasi oleh jumlah aksi yang bisa ditolak.</summary>
    /// <param name="since">Null menghitung sejak awal, untuk sesi demo.</param>
    /// <param name="exceptRunId">Run yang baru dicatat dan sedang diperiksa jatahnya.</param>
    public Task<int> CountLimitedRunsAsync(DateTimeOffset? since, Guid? exceptRunId, CancellationToken cancellationToken) =>
        db.AgentRuns.CountAsync(r => r.Trigger != AgentRunTrigger.RuleProposal && r.Id != exceptRunId
            && (since == null || r.StartedAt >= since), cancellationToken);

    /// <summary>Menambah hitungan harian dalam satu perintah, supaya permintaan bersamaan tidak melewati batas. False jika habis.</summary>
    /// <param name="businessLimit">Batas bersama semua usaha nyata. Null untuk demo, yang hanya dibatasi limit.</param>
    public async Task<bool> TryUseDailyRunAsync(DateOnly day, int limit, int? businessLimit, CancellationToken cancellationToken)
    {
        var (real, max) = businessLimit is { } value ? (1, value) : (0, int.MaxValue);
        return await db.Database.ExecuteSqlAsync($"""
            INSERT INTO agent_usage (day, run_count, business_run_count) SELECT {day}, 1, {real} WHERE {limit} > 0 AND {max} > 0
            ON CONFLICT (day) DO UPDATE
            SET run_count = agent_usage.run_count + 1, business_run_count = agent_usage.business_run_count + {real}
            WHERE agent_usage.run_count < {limit} AND agent_usage.business_run_count < {max}
            """, cancellationToken) == 1;
    }

    public Task<AgentUsage?> FindDailyUsageAsync(DateOnly day, CancellationToken cancellationToken) =>
        db.AgentUsage.AsNoTracking().SingleOrDefaultAsync(u => u.Day == day, cancellationToken);

    /// <summary>Hanya dipanggil saat aplikasi mulai: run milik proses sebelumnya yang masih Running, di semua usaha.</summary>
    public Task<int> FailInterruptedRunsAsync(DateTimeOffset startedBefore, CancellationToken cancellationToken) =>
        db.AgentRuns.IgnoreQueryFilters().Where(r => r.Status == AgentRunStatus.Running && r.StartedAt < startedBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, AgentRunStatus.Failed)
                .SetProperty(r => r.FinishedAt, DateTimeOffset.UtcNow), cancellationToken);

    public Task<AgentRun?> GetRunningRunAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AgentRuns.FirstOrDefaultAsync(r => r.Id == runId && r.Status == AgentRunStatus.Running, cancellationToken);

    /// <summary>Run terakhir yang menyusun rencana. Usulan aturan dan janji bayar dijawab langsung, jadi tidak termasuk.</summary>
    public Task<AgentRun?> FindLatestPlanRunAsync(Guid goalId, CancellationToken cancellationToken) =>
        db.AgentRuns.AsNoTracking()
            .Where(r => r.GoalId == goalId && r.Trigger != AgentRunTrigger.RuleProposal && r.Trigger != AgentRunTrigger.PromiseProposal)
            .OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(cancellationToken);

    /// <summary>True jika rencana terakhir untuk target ini menyimpulkan bahwa targetnya mustahil.</summary>
    public async Task<bool> IsLatestPlanInfeasibleAsync(Guid goalId, CancellationToken cancellationToken) =>
        await db.Plans.Where(p => p.GoalId == goalId).OrderByDescending(p => p.Version).Select(p => (PlanStatus?)p.Status)
            .FirstOrDefaultAsync(cancellationToken) == PlanStatus.Infeasible;

    /// <summary>Mencatat bahwa pemeriksaan pagi hari ini sudah selesai, supaya tidak diulang walaupun server dimulai ulang.</summary>
    public async Task MarkMorningCheckedAsync(CancellationToken cancellationToken)
    {
        var today = await cashData.GetTodayAsync(cancellationToken);
        await db.Businesses.Where(b => !b.IsDemo).ExecuteUpdateAsync(s => s.SetProperty(b => b.LastMorningCheckOn, today), cancellationToken);
    }

    public Task<Business> GetBusinessAsync(CancellationToken cancellationToken) =>
        db.Businesses.AsNoTracking().SingleAsync(cancellationToken);

    public async Task AddStepAsync(AgentRun run, int stepNo, StepRecord step, CancellationToken cancellationToken)
    {
        db.AgentSteps.Add(new AgentStep
        {
            Id = Guid.NewGuid(),
            BusinessId = run.BusinessId,
            RunId = run.Id,
            StepNo = stepNo,
            ToolName = step.ToolName,
            Input = step.Input,
            Output = step.Output,
            DurationMs = step.DurationMs,
            TokenCount = step.TokenCount,
            Model = step.Model
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Tidak memakai token pembatalan, supaya status akhir tetap tersimpan jika pengguna menutup halaman.</summary>
    public Task FinishRunAsync(AgentRun run, AgentRunStatus status)
    {
        run.Status = status;
        run.FinishedAt = DateTimeOffset.UtcNow;
        return db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>Langsung ke database, karena data lain di context mungkin yang membuat penyimpanan gagal.</summary>
    public Task MarkRunFailedAsync(AgentRun run) =>
        db.AgentRuns.Where(r => r.Id == run.Id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Status, AgentRunStatus.Failed)
            .SetProperty(r => r.FinishedAt, DateTimeOffset.UtcNow), CancellationToken.None);

    /// <summary>
    /// Menyimpan versi baru, menandai versi lama, dan menutup run dalam satu transaksi.
    /// False jika pemilik menjalankan rencana lama selama agen bekerja.
    /// </summary>
    public async Task<bool> TrySavePlanAsync(
        AgentRun run, Plan plan, IReadOnlyList<PlanAction> actions, int executedVersion, AgentRunStatus status,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Pembaruan ini menunggu eksekusi yang sedang berjalan, jadi pemeriksaan sesudahnya selalu melihat hasilnya.
        await db.Plans.Where(p => p.GoalId == plan.GoalId && p.Status != PlanStatus.Executed)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PlanStatus.Superseded), cancellationToken);
        if (await db.Plans.AnyAsync(p => p.GoalId == plan.GoalId && p.Status == PlanStatus.Executed && p.Version > executedVersion, cancellationToken))
            return false;

        plan.Version = (await db.Plans.Where(p => p.GoalId == plan.GoalId).MaxAsync(p => (int?)p.Version, cancellationToken) ?? 0) + 1;
        db.Plans.Add(plan);
        db.PlanActions.AddRange(actions);
        await FinishRunAsync(run, status);
        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    /// <param name="goalId">Target yang aktif. Null mengambil rencana semua target.</param>
    public Task<List<Plan>> GetPlansAsync(Guid? goalId, CancellationToken cancellationToken) =>
        db.Plans.AsNoTracking().Where(p => goalId == null || p.GoalId == goalId).OrderByDescending(p => p.Version).ThenBy(p => p.Id).ToListAsync(cancellationToken);

    public Task<List<PlanAction>> GetActionsAsync(CancellationToken cancellationToken) =>
        db.PlanActions.AsNoTracking().OrderBy(a => a.IdempotencyKey).ToListAsync(cancellationToken);

    /// <summary>Aksi dan rencananya untuk diubah, atau null jika tidak ada di usaha ini.</summary>
    public async Task<(PlanAction Action, Plan Plan)?> FindActionAsync(Guid actionId, CancellationToken cancellationToken)
    {
        var action = await db.PlanActions.AsNoTracking().FirstOrDefaultAsync(a => a.Id == actionId, cancellationToken);
        if (action is null) return null;
        return (action, await db.Plans.AsNoTracking().SingleAsync(p => p.Id == action.PlanId, cancellationToken));
    }

    /// <summary>False jika aksi sudah ditolak atau rencananya sudah dijalankan oleh permintaan lain.</summary>
    public async Task<bool> TryRejectAsync(
        PlanAction action, string reason, string payloadHash, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Rencana dikunci lebih dulu, dengan urutan yang sama seperti persetujuan dan eksekusi.
        var plans = await db.Plans
            .Where(p => p.Id == action.PlanId && (p.Status == PlanStatus.Proposed || p.Status == PlanStatus.Rejected))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PlanStatus.Rejected), cancellationToken);
        if (plans == 0) return false;
        var rejected = await db.PlanActions
            .Where(a => a.Id == action.Id && (a.Status == PlanActionStatus.Pending || a.Status == PlanActionStatus.Approved))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, PlanActionStatus.Rejected), cancellationToken);
        if (rejected == 0) return false;

        db.Approvals.Add(new Approval
        {
            Id = Guid.NewGuid(), BusinessId = action.BusinessId, ActionId = action.Id, Decision = ApprovalDecision.Rejected,
            Reason = reason, PayloadHash = payloadHash, DecidedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Isi pesan yang sudah masuk kotak uji, menurut id aksinya.</summary>
    public Task<Dictionary<Guid, string>> GetMessagesAsync(CancellationToken cancellationToken) =>
        db.OutboundMessages.ToDictionaryAsync(m => m.ActionId, m => m.Body, cancellationToken);

    public async Task AddRuleAsync(OwnerRule rule, CancellationToken cancellationToken)
    {
        db.OwnerRules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Aksi di rencana yang menunggu keputusan pemilik. Kosong jika tidak ada rencana seperti itu.</summary>
    public Task<List<PlanAction>> GetProposedActionsAsync(Guid goalId, CancellationToken cancellationToken) =>
        db.PlanActions.AsNoTracking()
            .Where(a => db.Plans.Any(p => p.Id == a.PlanId && p.GoalId == goalId && p.Status == PlanStatus.Proposed))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// True jika pemilik baru menolak aksi dan belum memilih aturannya. Pilihannya selesai saat run berikutnya dimulai,
    /// walaupun run itu gagal. Run yang masih berjalan adalah milik pemanggil, jadi tidak dihitung.
    /// </summary>
    /// <param name="since">Penolakan sebelum waktu ini dianggap sudah ditinggalkan. Null menghitung semuanya.</param>
    public async Task<bool> IsOwnerDecidingAsync(Guid goalId, DateTimeOffset? since, CancellationToken cancellationToken)
    {
        var rejectedAt = await db.Approvals
            .Where(a => a.Decision == ApprovalDecision.Rejected && db.PlanActions.Any(p => p.Id == a.ActionId
                && db.Plans.Any(q => q.Id == p.PlanId && q.GoalId == goalId && q.Status == PlanStatus.Rejected)))
            .MaxAsync(a => (DateTimeOffset?)a.DecidedAt, cancellationToken);
        return rejectedAt is not null && !(rejectedAt < since) && !await db.AgentRuns.AnyAsync(r => r.GoalId == goalId && r.StartedAt > rejectedAt
            && r.Status != AgentRunStatus.Running
            && r.Trigger != AgentRunTrigger.RuleProposal && r.Trigger != AgentRunTrigger.PromiseProposal, cancellationToken);
    }

    public Task<int> CountStepsAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AgentSteps.CountAsync(s => s.RunId == runId, cancellationToken);

    public Task<AgentRun?> FindRunAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AgentRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);

    public Task<List<AgentStep>> GetStepsAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AgentSteps.AsNoTracking().Where(s => s.RunId == runId).OrderBy(s => s.StepNo).ToListAsync(cancellationToken);
}
