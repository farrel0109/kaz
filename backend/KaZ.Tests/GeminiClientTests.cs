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

    private static GeminiClient CreateClient(FakeHandler handler, string? apiKey = "kunci-uji") =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") },
            Options.Create(new GeminiOptions { ApiKey = apiKey, RetryDelay = TimeSpan.Zero, RateLimitDelay = TimeSpan.Zero }),
            NullLogger<GeminiClient>.Instance);

    private static Task<LlmResponse> SendAsync(GeminiClient client, params LlmMessage[] history) =>
        client.SendAsync("sistem", history, [new LlmTool("cari_po", "Cari PO", new JsonObject { ["type"] = "object" })], default);

    [Fact]
    public async Task Membaca_pemanggilan_tool_dan_jumlah_token()
    {
        var handler = new FakeHandler(Reply(HttpStatusCode.OK, ToolCall));

        var response = await SendAsync(CreateClient(handler), new UserMessage("halo"));

        var call = Assert.Single(response.ToolCalls);
        Assert.Equal(("c1", "cari_po"), (call.Id, call.Name));
        Assert.Equal(42, response.TokenCount);
        Assert.Equal("gemini-3.8-flash", (string?)handler.Bodies[0]["model"]);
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
    public async Task Waktu_tunggu_batas_per_menit_mengikuti_google_dan_dilaporkan()
    {
        var handler = new FakeHandler(
            Reply(HttpStatusCode.TooManyRequests, """{"error":{"details":[{"retryDelay": "0.4s"}]}}"""), Reply(HttpStatusCode.OK, ToolCall));

        var response = await SendAsync(CreateClient(handler), new UserMessage("halo"));

        Assert.Equal(TimeSpan.FromSeconds(1), response.Waited);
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
