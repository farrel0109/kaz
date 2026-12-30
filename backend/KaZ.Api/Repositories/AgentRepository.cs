using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KaZ.Api.Repositories;

public class AgentRepository(AppDbContext db, CashDataRepository cashData)
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    /// <summary>Null jika belum ada target aktif atau catatan kas nyata.</summary>
    public async Task<AgentContext?> GetContextAsync(CancellationToken cancellationToken)
    {
        var cash = await cashData.GetForActiveGoalAsync(cancellationToken);
        if (cash is null || CashEngine.StartDate(cash) is null) return null;

        return new AgentContext(
            cash,
            await db.Customers.AsNoTracking().ToListAsync(cancellationToken),
            await db.Suppliers.AsNoTracking().ToListAsync(cancellationToken),
            await db.OwnerRules.AsNoTracking().ToListAsync(cancellationToken),
            await db.PlanActions
                .Where(a => a.Status == PlanActionStatus.Rejected
                    && db.Plans.Any(p => p.Id == a.PlanId && p.GoalId == cash.Goal.Id))
                .Select(a => new RejectedAction(a.ActionType, a.TargetId))
                .ToHashSetAsync(cancellationToken));
    }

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

    /// <summary>Hanya dipanggil saat aplikasi mulai: run yang masih Running milik proses sebelumnya, di semua usaha.</summary>
    public Task FailInterruptedRunsAsync(CancellationToken cancellationToken) =>
        db.AgentRuns.IgnoreQueryFilters().Where(r => r.Status == AgentRunStatus.Running)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, AgentRunStatus.Failed)
                .SetProperty(r => r.FinishedAt, DateTimeOffset.UtcNow), cancellationToken);

    public Task<AgentRun?> GetRunningRunAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AgentRuns.FirstOrDefaultAsync(r => r.Id == runId && r.Status == AgentRunStatus.Running, cancellationToken);

    /// <summary>Run yang sedang menyusun rencana. Usulan aturan dijawab langsung, jadi tidak termasuk.</summary>
    public Task<Guid?> FindActiveRunIdAsync(CancellationToken cancellationToken) =>
        db.AgentRuns.Where(r => r.Status == AgentRunStatus.Running && r.Trigger != AgentRunTrigger.RuleProposal)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);

    public Task<string> GetBusinessNameAsync(CancellationToken cancellationToken) =>
        db.Businesses.Select(b => b.Name).SingleAsync(cancellationToken);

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

    /// <summary>Menyimpan versi baru, menandai versi lama, dan menutup run dalam satu transaksi.</summary>
    public async Task<Plan> SavePlanAsync(
        AgentRun run, Plan plan, IReadOnlyList<PlanAction> actions, AgentRunStatus status, CancellationToken cancellationToken)
    {
        var previous = await db.Plans.Where(p => p.GoalId == plan.GoalId).ToListAsync(cancellationToken);
        plan.Version = previous.Select(p => p.Version).DefaultIfEmpty().Max() + 1;
        previous.ForEach(p => p.Status = PlanStatus.Superseded);
        db.Plans.Add(plan);
        db.PlanActions.AddRange(actions);
        await FinishRunAsync(run, status);
        return plan;
    }

    public Task<List<Plan>> GetPlansAsync(CancellationToken cancellationToken) =>
        db.Plans.AsNoTracking().OrderByDescending(p => p.Version).ThenBy(p => p.Id).ToListAsync(cancellationToken);

    public Task<List<PlanAction>> GetActionsAsync(CancellationToken cancellationToken) =>
        db.PlanActions.AsNoTracking().OrderBy(a => a.IdempotencyKey).ToListAsync(cancellationToken);

    /// <summary>Aksi dan rencananya untuk diubah, atau null jika tidak ada di usaha ini.</summary>
    public async Task<(PlanAction Action, Plan Plan)?> FindActionAsync(Guid actionId, CancellationToken cancellationToken)
    {
        var action = await db.PlanActions.AsNoTracking().FirstOrDefaultAsync(a => a.Id == actionId, cancellationToken);
        if (action is null) return null;
        return (action, await db.Plans.AsNoTracking().SingleAsync(p => p.Id == action.PlanId, cancellationToken));
    }

    /// <summary>False jika aksi sudah diputuskan oleh permintaan lain.</summary>
    public async Task<bool> TryRejectAsync(PlanAction action, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rejected = await db.PlanActions
            .Where(a => a.Id == action.Id && a.Status == PlanActionStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, PlanActionStatus.Rejected), cancellationToken);
        if (rejected == 0) return false;

        await db.Plans.Where(p => p.Id == action.PlanId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PlanStatus.Rejected), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task AddRuleAsync(OwnerRule rule, CancellationToken cancellationToken)
    {
        db.OwnerRules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<AgentRun?> FindRunAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AgentRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);

    public Task<List<AgentStep>> GetStepsAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AgentSteps.AsNoTracking().Where(s => s.RunId == runId).OrderBy(s => s.StepNo).ToListAsync(cancellationToken);
}
