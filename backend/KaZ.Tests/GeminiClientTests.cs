using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using KaZ.Api.Services.Agent;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KaZ.Tests;

public class GeminiClientTests
{
    private const string ToolCall = """
        {"status":"requires_action","steps":[
          {"type":"thought","signature":"SIG-1"},
          {"type":"function_call","id":"c1","name":"cari_po","arguments":{"a":1},"signature":"SIG-2"}],
         "usage":{"total_tokens":42}}
        """;

    private sealed class FakeHandler(params Func<HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        public List<JsonNode> Bodies { get; } = [];
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!);
            return responses[Math.Min(Bodies.Count, responses.Length) - 1]();
        }
    }

    private static Func<HttpResponseMessage> Reply(HttpStatusCode status, string body = "{}") =>
        () => new HttpResponseMessage(status) { Content = new StringContent(body) };

    private static readonly GeminiModel Primary = new() { Name = "utama", ThinkingLevel = "minimal" };
    private static readonly GeminiModel Fallback = new() { Name = "cadangan", ThinkingLevel = "low" };

    private static GeminiClient CreateClient(FakeHandler handler, string? apiKey = "kunci-uji", params GeminiModel[] models) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") },
            Options.Create(new GeminiOptions { ApiKey = apiKey, Models = models.Length == 0 ? [Primary] : [.. models], RetryDelay = TimeSpan.Zero, RateLimitDelay = TimeSpan.Zero }),
            NullLogger<GeminiClient>.Instance);

    private static async Task<LlmResponse> SendAsync(GeminiClient client, params LlmMessage[] history)
    {
        using var budget = new TimeBudget(TimeSpan.FromMinutes(1), default);
        return await client.SendAsync(
            "sistem", history, [new LlmTool("cari_po", "Cari PO", new JsonObject { ["type"] = "object" })], budget);
    }

    [Fact]
    public async Task Membaca_pemanggilan_tool_dan_jumlah_token()
    {
        var handler = new FakeHandler(Reply(HttpStatusCode.OK, ToolCall));

        var response = await SendAsync(CreateClient(handler), new UserMessage("halo"));

        var call = Assert.Single(response.ToolCalls);
        Assert.Equal(("c1", "cari_po"), (call.Id, call.Name));
        Assert.Equal(42, response.TokenCount);
        Assert.Equal("utama", (string?)handler.Bodies[0]["model"]);
        Assert.Equal("minimal", (string?)handler.Bodies[0]["generation_config"]!["thinking_level"]);
        Assert.Equal("utama", response.Model);
        Assert.False((bool)handler.Bodies[0]["store"]!);
        Assert.Equal("kunci-uji", handler.Requests[0].Headers.GetValues("x-goog-api-key").Single());
    }

    [Fact]
    public async Task Thought_signature_dikirim_balik_tanpa_diubah()
    {
        var handler = new FakeHandler(Reply(HttpStatusCode.OK, ToolCall));
        var client = CreateClient(handler);
        var first = await SendAsync(client, new UserMessage("halo"));

        await SendAsync(client, new UserMessage("halo"), new ModelMessage(first.Steps),
            new ToolResultMessage("c1", "cari_po", new JsonObject { ["status"] = "success" }, false));

        var input = handler.Bodies[1]["input"]!.AsArray();
        Assert.Equal(["user_input", "thought", "function_call", "function_result"], input.Select(s => (string?)s!["type"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(ToolCall)!["steps"]![0], input[1]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(ToolCall)!["steps"]![1], input[2]));
        Assert.Equal("c1", (string?)input[3]!["call_id"]);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Kesalahan_sementara_dicoba_ulang(HttpStatusCode status)
    {
        var handler = new FakeHandler(Reply(status), Reply(HttpStatusCode.OK, ToolCall));

        var response = await SendAsync(CreateClient(handler), new UserMessage("halo"));

        Assert.Single(response.ToolCalls);
        Assert.Equal(2, handler.Bodies.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", 4, "Coba lagi")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"quotaId":"GenerateRequestsPerDayPerProject","retryDelay":"10s"}""", 1, "Kuota harian")]
    [InlineData(HttpStatusCode.TooManyRequests, "limit: 20 requests per day on Free Tier. Please retry in 3h49m50s", 1, "Kuota harian")]
    [InlineData(HttpStatusCode.TooManyRequests, "Please retry in 3600.5s.", 1, "Coba lagi")]
    [InlineData(HttpStatusCode.OK, """{"steps":[]}""", 3, "kosong")]
    [InlineData(HttpStatusCode.OK, "bukan json", 3, "tidak bisa dibaca")]
    [InlineData(HttpStatusCode.BadRequest, "{}", 1, "400")]
    public async Task Kesalahan_yang_menetap_dilaporkan(HttpStatusCode status, string body, int attempts, string message)
    {
        var handler = new FakeHandler(Reply(status, body));

        var error = await Assert.ThrowsAsync<LlmException>(() => SendAsync(CreateClient(handler), new UserMessage("halo")));

        Assert.Contains(message, error.Message);
        Assert.Equal(attempts, handler.Bodies.Count);
    }

    [Fact]
    public async Task Setelah_dua_kali_ulang_pindah_ke_model_cadangan_dan_tetap_di_sana()
    {
        var busy = Reply(HttpStatusCode.ServiceUnavailable);
        var handler = new FakeHandler(busy, busy, busy, Reply(HttpStatusCode.OK, ToolCall));
        var client = CreateClient(handler, models: [Primary, Fallback]);

        var first = await SendAsync(client, new UserMessage("halo"));
        await SendAsync(client, new UserMessage("halo"));

        Assert.Equal("cadangan", first.Model);
        Assert.Equal(["utama", "utama", "utama", "cadangan", "cadangan"], handler.Bodies.Select(b => (string?)b["model"]));
        Assert.Equal("low", (string?)handler.Bodies[3]["generation_config"]!["thinking_level"]);
    }

    [Fact]
    public async Task Jika_semua_model_gagal_kesalahan_bisa_dicoba_lagi()
    {
        var handler = new FakeHandler(Reply(HttpStatusCode.ServiceUnavailable));

        var error = await Assert.ThrowsAsync<LlmException>(
            () => SendAsync(CreateClient(handler, models: [Primary, Fallback]), new UserMessage("halo")));

        Assert.Equal(6, handler.Bodies.Count);
        Assert.Equal(("cadangan", true), (error.Model, error.CanRetry));
    }

    [Fact]
    public async Task Waktu_tunggu_batas_per_menit_mengikuti_google()
    {
        var handler = new FakeHandler(
            Reply(HttpStatusCode.TooManyRequests, """{"error":{"details":[{"retryDelay": "0.4s"}]}}"""), Reply(HttpStatusCode.OK, ToolCall));

        var clock = Stopwatch.StartNew();
        await SendAsync(CreateClient(handler), new UserMessage("halo"));

        Assert.InRange(clock.Elapsed.TotalSeconds, 0.9, 5);
    }

    [Fact]
    public async Task Timeout_dilaporkan_sebagai_kesalahan_llm()
    {
        var handler = new FakeHandler(() => throw new TaskCanceledException());

        var error = await Assert.ThrowsAsync<LlmException>(() => SendAsync(CreateClient(handler), new UserMessage("halo")));

        Assert.Contains("tepat waktu", error.Message);
    }

    [Fact]
    public async Task Tanpa_api_key_tidak_ada_permintaan_yang_dikirim()
    {
        var handler = new FakeHandler(Reply(HttpStatusCode.OK, ToolCall));

        await Assert.ThrowsAsync<LlmException>(() => SendAsync(CreateClient(handler, apiKey: null), new UserMessage("halo")));

        Assert.Empty(handler.Bodies);
    }
}
