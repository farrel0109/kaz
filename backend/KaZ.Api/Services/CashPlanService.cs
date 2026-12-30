using KaZ.Api.Repositories;

namespace KaZ.Api.Services;

public class CashPlanService(CashDataRepository repository)
{
    public async Task<CashResult> SimulateAsync(IReadOnlyList<ProposedAction> actions, CancellationToken cancellationToken)
    {
        var data = await repository.GetForActiveGoalAsync(cancellationToken);
        return data is null
            ? new CashResult(null, "Belum ada target kas yang aktif.")
            : CashEngine.Simulate(data, actions);
    }
}
