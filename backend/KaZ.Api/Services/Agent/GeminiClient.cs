using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services.Agent;

public sealed class GeminiOptions
{
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "gemini-3.8-flash";
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Waktu tunggu 429 jika Google tidak menyebutkan waktunya.</summary>
    public TimeSpan RateLimitDelay { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Interactions API tanpa penyimpanan di server Google (store: false), sehingga riwayat dikirim utuh setiap kali.</summary>
/// <remarks>https://ai.google.dev/gemini-api/docs/function-calling#stateless-function-calling</remarks>
public sealed partial class GeminiClient(HttpClient http, IOptions<GeminiOptions> options, ILogger<GeminiClient> logger) : ILlmClient
{
    private const int MaxFailures = 3;
    private const int MaxRateLimitWaits = 3;
    private static readonly TimeSpan MaxRateLimitDelay = TimeSpan.FromSeconds(60);
    private readonly GeminiOptions _options = options.Value;

    private enum FailureKind { Permanent, Transient, RateLimit }

    private sealed record Failure(FailureKind Kind, string Message, TimeSpan? RetryAfter = null);

    public async Task<LlmResponse> SendAsync(
        string systemInstruction, IReadOnlyList<LlmMessage> history, IReadOnlyList<LlmTool> tools,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new LlmException("Gemini:ApiKey belum diatur. Simpan lewat dotnet user-secrets.");

        var body = BuildBody(systemInstruction, history, tools).ToJsonString();
        var waited = TimeSpan.Zero;
        int failures = 0, rateLimits = 0;
        while (true)
        {
            var (response, failure) = await TryAsync(body, cancellationToken);
            if (response is not null) return response with { Waited = waited };

            if (failure!.Kind == FailureKind.RateLimit)
            {
                var delay = failure.RetryAfter ?? _options.RateLimitDelay;
                if (++rateLimits > MaxRateLimitWaits || delay > MaxRateLimitDelay) throw new LlmException(failure.Message);
                await Task.Delay(delay, cancellationToken);
                waited += delay;
                continue;
            }

            if (failure.Kind == FailureKind.Permanent || ++failures == MaxFailures) throw new LlmException(failure.Message);
            await Task.Delay(_options.RetryDelay * Math.Pow(2, failures - 1), cancellationToken);
        }
    }

    private async Task<(LlmResponse? Response, Failure? Failure)> TryAsync(string body, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1beta/interactions");
            request.Headers.Add("x-goog-api-key", _options.ApiKey);
            request.Content = new StringContent(body, null, "application/json");

            using var response = await http.SendAsync(request, timeout.Token);
            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Gemini menjawab {StatusCode}: {Body}", (int)response.StatusCode, text[..Math.Min(text.Length, 1000)]);
                return (null, ToFailure(response, text));
            }
            return Parse(text) is { } parsed ? (parsed, null) : Transient("Gemini memberi respons kosong.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Transient("Gemini tidak menjawab tepat waktu.");
        }
        catch (HttpRequestException)
        {
            return Transient("Gemini tidak bisa dihubungi.");
        }
        catch (JsonException)
        {
            return Transient("Respons Gemini tidak bisa dibaca.");
        }
    }

    private static (LlmResponse?, Failure?) Transient(string message) => (null, new Failure(FailureKind.Transient, message));

    private static Failure ToFailure(HttpResponseMessage response, string body)
    {
        var status = (int)response.StatusCode;
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            // Kuota harian tidak pulih dalam hitungan menit, jadi langsung berhenti.
            if (DailyQuotaPattern().IsMatch(body)) return new Failure(FailureKind.Permanent, "Kuota harian Gemini habis (429).");

            var hint = RetryDelayPattern().Match(body);
            var retryAfter = response.Headers.RetryAfter?.Delta
                ?? (hint.Success ? TimeSpan.FromSeconds(Math.Ceiling(double.Parse(hint.Groups[1].Value, CultureInfo.InvariantCulture))) : null);
            return new Failure(FailureKind.RateLimit, "Batas pemakaian Gemini tercapai (429). Coba lagi nanti.", retryAfter);
        }

        var isTransient = response.StatusCode == HttpStatusCode.RequestTimeout || status >= 500;
        return new Failure(isTransient ? FailureKind.Transient : FailureKind.Permanent, $"Gemini menolak permintaan ({status}).");
    }

    [GeneratedRegex(@"per[\s_-]?day", RegexOptions.IgnoreCase)]
    private static partial Regex DailyQuotaPattern();

    [GeneratedRegex(@"(?:retryDelay""\s*:\s*""|retry in )(\d+(?:\.\d+)?)s", RegexOptions.IgnoreCase)]
    private static partial Regex RetryDelayPattern();

    private JsonObject BuildBody(
        string systemInstruction, IReadOnlyList<LlmMessage> history, IReadOnlyList<LlmTool> tools) => new()
    {
        ["model"] = _options.Model,
        ["store"] = false,
        ["system_instruction"] = systemInstruction,
        ["input"] = new JsonArray([.. history.SelectMany(ToSteps)]),
        ["tools"] = new JsonArray([.. tools.Select(t => new JsonObject
        {
            ["type"] = "function",
            ["name"] = t.Name,
            ["description"] = t.Description,
            ["parameters"] = t.Parameters.DeepClone()
        })])
    };

    private static IEnumerable<JsonNode?> ToSteps(LlmMessage message) => message switch
    {
        UserMessage user => [new JsonObject { ["type"] = "user_input", ["content"] = user.Text }],
        ModelMessage model => model.Steps.Select(s => JsonNode.Parse(s.GetRawText())),
        ToolResultMessage tool =>
        [
            new JsonObject
            {
                ["type"] = "function_result",
                ["name"] = tool.ToolName,
                ["call_id"] = tool.CallId,
                ["is_error"] = tool.IsError,
                ["result"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = tool.Result.ToJsonString() })
            }
        ],
        _ => throw new InvalidOperationException($"Pesan {message.GetType().Name} tidak dikenal.")
    };

    private static LlmResponse? Parse(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (!root.TryGetProperty("steps", out var stepArray) || stepArray.ValueKind != JsonValueKind.Array) return null;

        var steps = stepArray.EnumerateArray().Select(s => s.Clone()).ToList();
        var calls = steps.Where(s => TypeOf(s) == "function_call")
            .Select(s => new LlmToolCall(
                s.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                s.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                s.TryGetProperty("arguments", out var arguments) ? arguments : default))
            .ToList();
        var output = string.Concat(steps
            .Where(s => TypeOf(s) == "model_output" && s.TryGetProperty("content", out _))
            .SelectMany(s => s.GetProperty("content").EnumerateArray())
            .Where(c => TypeOf(c) == "text")
            .Select(c => c.GetProperty("text").GetString()));
        if (calls.Count == 0 && string.IsNullOrWhiteSpace(output)) return null;

        var tokens = root.TryGetProperty("usage", out var usage) && usage.TryGetProperty("total_tokens", out var total)
            ? total.GetInt32() : 0;
        return new LlmResponse(calls, output, tokens, steps);
    }

    private static string? TypeOf(JsonElement element) =>
        element.TryGetProperty("type", out var type) ? type.GetString() : null;
}
