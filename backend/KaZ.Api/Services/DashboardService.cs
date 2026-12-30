using KaZ.Api.Contracts;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

public class DashboardService(AgentRepository repository, AgentService agent)
{
    /// <summary>Null jika belum ada target aktif atau catatan kas nyata.</summary>
    public async Task<DashboardResponse?> GetAsync(CancellationToken cancellationToken)
    {
        if (await repository.GetContextAsync(cancellationToken) is not { } context) return null;

        var goal = context.Cash.Goal;
        if (CashEngine.Simulate(context.Cash, []).Projection is not { } projection) return null;
        var latestRun = await repository.FindLatestPlanRunAsync(cancellationToken);
        return new DashboardResponse(
            await repository.GetBusinessNameAsync(cancellationToken),
            new GoalResponse(goal.Description, goal.TargetDate, goal.MinimumCash),
            context.Today,
            projection.Days[0].Cash,
            CashSummary.Of(projection),
            await agent.GetPlansAsync(cancellationToken),
            latestRun is null ? null : new AgentRunRefResponse(latestRun.Id, latestRun.Status));
    }
}
