using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

public class DashboardService(AgentRepository repository, AgentService agent, RecheckQueue rechecks)
{
    /// <summary>Null jika belum ada target aktif atau catatan kas nyata.</summary>
    public async Task<DashboardResponse?> GetAsync(CancellationToken cancellationToken)
    {
        if (await repository.GetContextAsync(cancellationToken) is not { } context) return null;
        // Dibaca sebelum run dan rencana. Dengan urutan terbalik, run yang baru dimulai bisa terlewat oleh halaman.
        var isPending = rechecks.IsPending(context.Cash.Goal.BusinessId);

        var goal = context.Cash.Goal;
        if (CashEngine.Simulate(context.Cash, []).Projection is not { } projection) return null;
        var plans = await agent.GetPlansAsync(cancellationToken);
        var latestRun = await repository.FindLatestPlanRunAsync(goal.Id, cancellationToken);
        return new DashboardResponse(
            (await repository.GetBusinessAsync(cancellationToken)).Name,
            new GoalResponse(goal.Description, goal.TargetDate, goal.MinimumCash),
            context.Today,
            projection.Days[0].Cash,
            CashSummary.Of(projection),
            plans,
            latestRun is null ? null : new AgentRunRefResponse(latestRun.Id, latestRun.Status),
            isPending,
            latestRun?.Status == AgentRunStatus.Running ? null : await FindLimitWarningAsync(context, cancellationToken),
            ReplacedNotice(plans));
    }

    private async Task<string?> FindLimitWarningAsync(AgentContext context, CancellationToken cancellationToken) =>
        await agent.ProjectAsync(context, cancellationToken) is { TargetMet: false } projection
        && await agent.FindLimitErrorAsync(cancellationToken) is { } limit
            ? $"{PlanExplanation.StatusText(projection)} Agen tidak bisa memeriksa ulang. {limit}" : null;

    private static string? ReplacedNotice(List<PlanResponse> plans)
    {
        if (plans is not [{ Status: PlanStatus.Proposed or PlanStatus.Infeasible } latest, { Status: PlanStatus.Superseded } old, ..]) return null;
        var approved = old.Actions.Count(a => a.Status == PlanActionStatus.Approved);
        if (approved == 0) return null;
        return $"Rencana versi {latest.Version} menggantikan versi {old.Version}. Persetujuan Anda untuk {approved} aksi di versi {old.Version} tidak berlaku lagi."
            + (latest.Actions.Count > 0 ? " Periksa dan putuskan lagi aksi di bawah." : "");
    }
}
