using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace KaZ.Tests;

/// <summary>Memanggil Gemini asli dan bisa menimbulkan biaya, jadi hanya berjalan jika KAZ_GEMINI_LIVE=1.</summary>
public sealed class GeminiLiveFactAttribute : FactAttribute
{
    public GeminiLiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("KAZ_GEMINI_LIVE") != "1") Skip = "Setel KAZ_GEMINI_LIVE=1 untuk memanggil Gemini asli.";
    }
}

public class GeminiLiveTests(ITestOutputHelper output)
{
    [GeminiLiveFact]
    public async Task Kas_kurang_lalu_toko_y_ditolak()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        await using var db = TestDatabase.Create(business);
        var service = TestDatabase.Service(db, CreateGemini());

        var first = (await service.RunAsync(AgentRunTrigger.Manual, default)).Value!;
        await PrintAsync("Kas kurang", service, first);
        var tokoY = first.Plan?.Actions.FirstOrDefault(a => a.TargetName == "Toko Y");
        if (tokoY is null)
        {
            Assert.Fail("Tidak ada rencana yang menagih Toko Y, jadi penolakan tidak bisa diuji pada percobaan ini.");
            return;
        }
        await RejectTokoYAsync(db, service, tokoY.Id);
    }

    /// <summary>Versi 1 dibuat LLM palsu, supaya penolakan bisa diuji dengan satu kali jalan Gemini asli.</summary>
    [GeminiLiveFact]
    public async Task Toko_y_ditolak_dengan_versi_1_dari_llm_palsu()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        await using var db = TestDatabase.Create(business);
        var first = (await TestDatabase.Service(db, new FakeLlm(
            FakeLlm.Call("cari_piutang"),
            FakeLlm.Submit("Tagih keduanya.", ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23"))))
            .RunAsync(AgentRunTrigger.Manual, default)).Value!;

        await RejectTokoYAsync(
            db, TestDatabase.Service(db, CreateGemini()), first.Plan!.Actions.Single(a => a.TargetName == "Toko Y").Id);
    }

    private async Task RejectTokoYAsync(AppDbContext db, AgentService service, Guid actionId)
    {
        var proposal = (await service.RejectAsync(actionId, "Toko Y pelanggan lama, jangan ditagih dulu sampai akhir bulan", default)).Value!;
        var proposalRun = await db.AgentRuns.SingleAsync(r => r.Trigger == AgentRunTrigger.RuleProposal);
        var proposalStep = (await service.GetRunAsync(proposalRun.Id, default))!.Steps.Single();
        output.WriteLine($"== Usulan aturan: {proposalRun.Status}, {proposalStep.TokenCount} token, {proposalStep.DurationMs} ms");
        output.WriteLine($"1. {proposalStep.ToolName} {proposalStep.Input} => {proposalStep.Output}");
        output.WriteLine($"Sesudah usulan aturan: {_gemini!.Calls} panggilan LLM");
        output.WriteLine($"Usulan aturan: {proposal.RuleType} sampai {proposal.ValidUntil:yyyy-MM-dd}, dari LLM: {proposal.FromLlm}");
        var second = (await service.ConfirmRuleAsync(actionId, new ConfirmRuleRequest
        {
            RuleType = proposal.RuleType, ValidUntil = proposal.ValidUntil, Reason = proposal.Reason
        }, default)).Value!;
        await PrintAsync("Toko Y ditolak", service, second);

        Assert.Equal(AgentRunStatus.Completed, second.Status);
        Assert.DoesNotContain(second.Plan!.Actions, a => a.TargetName == "Toko Y");
    }

    [GeminiLiveFact]
    public async Task Target_mustahil()
    {
        var business = await TestDatabase.CreateBusinessAsync(rows =>
            rows.OfType<CashEntry>().Single(e => e.Category == "Gaji").Amount = 40_000_000m);
        await using var db = TestDatabase.Create(business);
        var service = TestDatabase.Service(db, CreateGemini());

        var result = (await service.RunAsync(AgentRunTrigger.Manual, default)).Value!;
        await PrintAsync("Target mustahil", service, result);

        Assert.Equal(AgentRunStatus.Infeasible, result.Status);
    }

    private WaitCounter CreateGemini()
    {
        var options = TestDatabase.Configuration.GetSection("Gemini").Get<GeminiOptions>() ?? new GeminiOptions();
        var logger = LoggerFactory.Create(b => b.AddConsole()).CreateLogger<GeminiClient>();
        return _gemini = new WaitCounter(new GeminiClient(
            new HttpClient { BaseAddress = new Uri("https://generativelanguage.googleapis.com/") }, Options.Create(options), logger));
    }

    private WaitCounter? _gemini;

    /// <summary>Menghitung waktu menunggu batas per menit, supaya lama proses agen bisa dilaporkan terpisah.</summary>
    private sealed class WaitCounter(ILlmClient inner) : ILlmClient
    {
        public TimeSpan Waited { get; private set; }
        public int Calls { get; private set; }

        public async Task<LlmResponse> SendAsync(
            string systemInstruction, IReadOnlyList<LlmMessage> history, IReadOnlyList<LlmTool> tools, CancellationToken cancellationToken)
        {
            Calls++;
            var response = await inner.SendAsync(systemInstruction, history, tools, cancellationToken);
            Waited += response.Waited;
            return response;
        }
    }

    private async Task PrintAsync(string scenario, AgentService service, AgentRunResultResponse result)
    {
        var log = (await service.GetRunAsync(result.RunId, default))!;
        output.WriteLine($"== {scenario}: {result.Status}, {log.TotalTokens} token, {log.Steps.Sum(s => s.DurationMs)} ms; "
            + $"sejauh ini {_gemini!.Calls} panggilan LLM, menunggu 429 {_gemini.Waited.TotalSeconds} detik");
        foreach (var step in log.Steps)
            output.WriteLine($"{step.StepNo}. [{step.DurationMs} ms, {step.TokenCount} token] {step.ToolName} {step.Input} => {step.Output}");
        output.WriteLine(result.Message);
        foreach (var action in result.Plan?.Actions ?? [])
            output.WriteLine($"- {action.Type} {action.TargetName} {action.Date:yyyy-MM-dd} {action.CashImpact}");
    }
}
