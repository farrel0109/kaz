using System.Text.Json;
using System.Text.Json.Nodes;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;

namespace KaZ.Tests;

/// <summary>LLM palsu yang menjalankan naskah. Setiap langkah bisa membaca riwayat, seperti LLM asli.</summary>
internal sealed class FakeLlm(params Func<IReadOnlyList<LlmMessage>, LlmResponse>[] script) : ILlmClient
{
    private int _next;
    public List<string> Sent { get; } = [];
    public List<int> ToolCounts { get; } = [];

    public Task<LlmResponse> SendAsync(
        string systemInstruction, IReadOnlyList<LlmMessage> history, IReadOnlyList<LlmTool> tools, TimeBudget budget)
    {
        ToolCounts.Add(tools.Count);
        Sent.Add(systemInstruction + string.Concat(history.Select(m => m switch
        {
            UserMessage user => user.Text,
            ToolResultMessage tool => tool.Result.ToJsonString(),
            _ => ""
        })));
        return Task.FromResult(script[Math.Min(_next++, script.Length - 1)](history) with { Model = "llm-palsu" });
    }

    public static Func<IReadOnlyList<LlmMessage>, LlmResponse> Call(string tool, object? arguments = null) =>
        _ => ToolCall(tool, arguments ?? new { });

    public static Func<IReadOnlyList<LlmMessage>, LlmResponse> Text(string text) => _ => new LlmResponse([], text, 10, []);

    public static Func<IReadOnlyList<LlmMessage>, LlmResponse> Fail(string message) => _ => throw new LlmException(message);

    public static Func<IReadOnlyList<LlmMessage>, LlmResponse> Simulate(params (string Type, int Million, string Date)[] actions) =>
        history => ToolCall("simulasi_rencana", new { aksi = Actions(history, actions) });

    public static Func<IReadOnlyList<LlmMessage>, LlmResponse> Submit(params (string Type, int Million, string Date)[] actions) =>
        history => ToolCall("ajukan_rencana", new { aksi = Actions(history, actions), target_mustahil = false });

    /// <summary>Semua aksi memakai kode alasan yang sama, termasuk yang sengaja salah.</summary>
    public static Func<IReadOnlyList<LlmMessage>, LlmResponse> SubmitWithReasons(
        string[] reasons, params (string Type, int Million, string Date)[] actions) =>
        history => ToolCall("ajukan_rencana", new { aksi = Actions(history, actions, reasons), target_mustahil = false });

    /// <summary>Mencari kode invoice atau PO dari hasil tool berdasarkan nominalnya, seperti yang dilakukan LLM.</summary>
    private static object[] Actions(
        IReadOnlyList<LlmMessage> history, (string Type, int Million, string Date)[] actions, string[]? reasons = null) =>
        [.. actions.Select(a => new { jenis = a.Type, id = CodeFor(history, a.Million), tanggal = a.Date, alasan = reasons ?? [DefaultReason(a.Type, a.Million)] })];

    private static string DefaultReason(string type, int million) =>
        type == "COLLECT_INVOICE" ? "LEWAT_JATUH_TEMPO" : million == 12 ? "NOMINAL_TERBESAR" : "BUKAN_TERLARIS";

    private static string CodeFor(IReadOnlyList<LlmMessage> history, int million) =>
        history.OfType<ToolResultMessage>()
            .SelectMany(m => (m.Result["invoice"] ?? m.Result["po"])?.AsArray() ?? [])
            .Where(row => ((decimal?)(row!["sisa_tagihan"] ?? row["nominal"])) == million * 1_000_000m)
            .Select(row => (string)row!["id"]!)
            .First();

    private static LlmResponse ToolCall(string tool, object arguments) =>
        new([new LlmToolCall(Guid.NewGuid().ToString(), tool, JsonSerializer.SerializeToElement(arguments))], "", 100, []);
}

/// <summary>Jam yang hanya maju jika diminta test.</summary>
internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(double seconds) => _now += TimeSpan.FromSeconds(seconds);
}

/// <summary>LLM yang tidak pernah menjawab, sampai dibatalkan.</summary>
internal sealed class HangingLlm(ILlmClient? first = null) : ILlmClient
{
    private ILlmClient? _first = first;

    public async Task<LlmResponse> SendAsync(
        string systemInstruction, IReadOnlyList<LlmMessage> history, IReadOnlyList<LlmTool> tools, TimeBudget budget)
    {
        if (Interlocked.Exchange(ref _first, null) is { } llm) return await llm.SendAsync(systemInstruction, history, tools, budget);
        await Task.Delay(Timeout.InfiniteTimeSpan, budget.Token);
        throw new InvalidOperationException();
    }
}

internal static class AgentTestData
{
    public static AgentContext Context(params OwnerRule[] rules)
    {
        var rows = DemoData.Create(Guid.NewGuid());
        var suppliers = rows.OfType<Supplier>().ToList();
        return new AgentContext(
            new CashData(
                rows.OfType<CashGoal>().Single(), rows.OfType<CashEntry>().ToList(), rows.OfType<Invoice>().ToList(),
                rows.OfType<PurchaseOrder>().ToList(), suppliers.Where(s => s.AllowsPartialPayment).Select(s => s.Id).ToHashSet()),
            rows.OfType<Customer>().ToList(), suppliers, rules, new HashSet<RejectedAction>());
    }

    public static AgentContext ForbidCollecting(this AgentContext context, string customerName, DateOnly validUntil) => context with
    {
        Rules =
        [
            .. context.Rules,
            new OwnerRule
            {
                CustomerId = context.Customers.Single(c => c.Name == customerName).Id,
                RuleType = OwnerRuleType.NoCollect,
                Reason = $"{customerName} pelanggan lama, jangan ditagih dulu",
                ValidUntil = validUntil
            }
        ]
    };
}
