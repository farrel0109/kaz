using KaZ.Api.Contracts;
using KaZ.Api.Services.Agent;
using KaZ.Api.Services.Chat;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
public class ChatController(ChatService service, AgentService agent) : ResultController
{
    private const int MaxBody = 8 * 1024;

    [HttpGet("api/chat")]
    public Task<ChatStatusResponse> GetStatus(CancellationToken cancellationToken) => service.GetStatusAsync(cancellationToken);

    /// <summary>Menjawab satu pertanyaan. Tidak pernah mengubah data usaha.</summary>
    [HttpPost("api/chat"), RequestSizeLimit(MaxBody)]
    public async Task<ActionResult<ChatResponse>> Ask(ChatRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.AskAsync(request.Text, cancellationToken));

    /// <summary>Menyimpan aturan setelah pemilik menekan tombolnya. LLM tidak punya jalan ke sini.</summary>
    [HttpPost("api/owner-rules"), RequestSizeLimit(MaxBody)]
    public async Task<ActionResult<SaveRuleResponse>> SaveRule(SaveRuleRequest request, CancellationToken cancellationToken) =>
        ToResult(await agent.SaveRuleAsync(request, cancellationToken));
}
