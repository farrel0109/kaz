using KaZ.Api.Contracts;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
[Route("api/cash-entries")]
public class CashEntriesController(CashEntryService service, DataEntryService entries, GoalService goals) : ControllerBase
{
    [HttpGet]
    public Task<List<CashEntryResponse>> GetAll(CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken);

    [HttpPost]
    public async Task<ActionResult<CreatedResponse>> Add(AddCashForecastRequest request, CancellationToken cancellationToken) =>
        ToResult(await entries.AddCashForecastAsync(request, cancellationToken));

    /// <summary>Perkiraan yang sudah terjadi menjadi kas nyata, dengan nominal dan tanggal sebenarnya.</summary>
    [HttpPost("{id:guid}/happened")]
    public async Task<ActionResult<CreatedResponse>> Happened(Guid id, ForecastHappenedRequest request, CancellationToken cancellationToken) =>
        ToResult(await goals.ConfirmHappenedAsync(id, request, cancellationToken));

    [HttpPut("{id:guid}/date")]
    public async Task<ActionResult<CreatedResponse>> Move(Guid id, MoveForecastRequest request, CancellationToken cancellationToken) =>
        ToResult(await goals.MoveAsync(id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<CreatedResponse>> Remove(Guid id, CancellationToken cancellationToken) =>
        ToResult(await goals.RemoveAsync(id, cancellationToken));

    private ActionResult<T> ToResult<T>(ServiceResult<T> result) where T : class =>
        result.Value is { } value ? value : Problem(result.Error, statusCode: result.StatusCode);
}
