using KaZ.Api.Contracts;
using KaZ.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
[Route("api/cash-entries")]
public class CashEntriesController(CashEntryService service) : ControllerBase
{
    [HttpGet]
    public Task<List<CashEntryResponse>> GetAll(CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken);
}
