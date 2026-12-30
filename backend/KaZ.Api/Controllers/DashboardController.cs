using KaZ.Api.Contracts;
using KaZ.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public class DashboardController(DashboardService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DashboardResponse>> Get(CancellationToken cancellationToken) =>
        await service.GetAsync(cancellationToken) is { } dashboard ? dashboard : NotFound();
}
