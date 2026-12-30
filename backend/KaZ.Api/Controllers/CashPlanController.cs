using KaZ.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

public sealed record SimulationRequest(IReadOnlyList<ProposedAction> Actions);

[ApiController]
public class CashPlanController(CashPlanService service) : ControllerBase
{
    [HttpGet("api/cash-projection")]
    public Task<ActionResult<CashProjection>> GetProjection(CancellationToken cancellationToken) =>
        RunAsync([], cancellationToken);

    [HttpPost("api/cash-simulation")]
    public Task<ActionResult<CashProjection>> Simulate(SimulationRequest request, CancellationToken cancellationToken) =>
        RunAsync(request.Actions, cancellationToken);

    private async Task<ActionResult<CashProjection>> RunAsync(
        IReadOnlyList<ProposedAction> actions, CancellationToken cancellationToken)
    {
        var result = await service.SimulateAsync(actions, cancellationToken);
        return result.Projection is null
            ? Problem(result.Error, statusCode: StatusCodes.Status400BadRequest)
            : result.Projection;
    }
}
