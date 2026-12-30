using KaZ.Api.Contracts;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
public class ApprovalController(ApprovalService service) : ControllerBase
{
    [HttpPost("api/plan-actions/{id:guid}/approve")]
    public async Task<ActionResult<ApprovalResponse>> Approve(
        Guid id, ApproveActionRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.ApproveAsync(id, request.ContentHash, cancellationToken));

    /// <summary>Ditolak selama masih ada aksi yang belum disetujui.</summary>
    [HttpPost("api/plans/{id:guid}/execute")]
    public async Task<ActionResult<ExecutionResponse>> Execute(Guid id, CancellationToken cancellationToken) =>
        ToResult(await service.ExecuteAsync(id, cancellationToken));

    private ActionResult<T> ToResult<T>(ServiceResult<T> result) where T : class =>
        result.Value is { } value ? value : Problem(result.Error, statusCode: result.StatusCode);
}
