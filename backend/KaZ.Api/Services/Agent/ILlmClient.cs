using System.Text.Json;
using System.Text.Json.Nodes;

namespace KaZ.Api.Services.Agent;

public sealed record LlmTool(string Name, string Description, JsonObject Parameters);

public sealed record LlmToolCall(string Id, string Name, JsonElement Arguments);

/// <summary>Steps adalah jawaban mentah penyedia LLM. Harus dikirim balik tanpa diubah, karena berisi thought signature.</summary>
public sealed record LlmResponse(
    IReadOnlyList<LlmToolCall> ToolCalls, string Text, int TokenCount, IReadOnlyList<JsonElement> Steps,
    string? Model = null);

public abstract record LlmMessage;
public sealed record UserMessage(string Text) : LlmMessage;
public sealed record ModelMessage(IReadOnlyList<JsonElement> Steps) : LlmMessage;
public sealed record ToolResultMessage(string CallId, string ToolName, JsonObject Result, bool IsError) : LlmMessage;

public interface ILlmClient
{
    /// <exception cref="LlmException">LLM tidak bisa menjawab setelah dicoba ulang.</exception>
    /// <exception cref="OperationCanceledException">Batas waktu total habis atau pengguna membatalkan.</exception>
    Task<LlmResponse> SendAsync(
        string systemInstruction, IReadOnlyList<LlmMessage> history, IReadOnlyList<LlmTool> tools,
        TimeBudget budget);
}

/// <param name="canRetry">False jika mencoba lagi tidak akan membantu, misalnya kuota harian habis.</param>
public sealed class LlmException(string message, string? model = null, bool canRetry = true) : Exception(message)
{
    public string? Model { get; } = model;
    public bool CanRetry { get; } = canRetry;
}
