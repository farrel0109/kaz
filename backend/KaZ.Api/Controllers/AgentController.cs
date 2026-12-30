using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
public class AgentController(AgentService service) : ControllerBase
{
    [HttpPost("api/agent-runs")]
    public async Task<ActionResult<AgentRunResultResponse>> Run(CancellationToken cancellationToken) =>
        ToResult(await service.RunAsync(AgentRunTrigger.Manual, cancellationToken));

    [HttpGet("api/agent-runs/{id:guid}")]
    public async Task<ActionResult<AgentRunResponse>> GetRun(Guid id, CancellationToken cancellationToken) =>
        await service.GetRunAsync(id, cancellationToken) is { } run ? run : NotFound();

    [HttpGet("api/plans")]
    public Task<List<PlanResponse>> GetPlans(CancellationToken cancellationToken) => service.GetPlansAsync(cancellationToken);

    /// <summary>Menolak satu aksi. Jawabannya usulan aturan yang belum berlaku sampai dikonfirmasi pemilik.</summary>
    [HttpPost("api/plan-actions/{id:guid}/reject")]
    public async Task<ActionResult<RuleProposalResponse>> Reject(
        Guid id, RejectActionRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.RejectAsync(id, request.Reason, cancellationToken));

    /// <summary>Menyimpan aturan yang sudah disetujui pemilik, lalu meminta agen membuat versi baru.</summary>
    [HttpPost("api/plan-actions/{id:guid}/confirm-rule")]
    public async Task<ActionResult<AgentRunResultResponse>> ConfirmRule(
        Guid id, ConfirmRuleRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.ConfirmRuleAsync(id, request, cancellationToken));

    private ActionResult<T> ToResult<T>(ServiceResult<T> result) where T : class =>
        result.Value is { } value ? value : Problem(result.Error, statusCode: result.StatusCode);
}
