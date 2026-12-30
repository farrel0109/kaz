using System.Diagnostics;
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

        var clock = Stopwatch.StartNew();
        var first = (await service.RunAsync(AgentRunTrigger.Manual, default)).Value!;
        var firstDuration = clock.Elapsed;
        await PrintAsync("Kas kurang", service, first);
        var tokoY = first.Plan?.Actions.FirstOrDefault(a => a.TargetName == "Toko Y");
        if (tokoY is null)
        {
            Assert.Fail("Tidak ada rencana yang menagih Toko Y, jadi penolakan tidak bisa diuji pada percobaan ini.");
            return;
        }
        await RejectTokoYAsync(db, service, tokoY.Id);
        AssertFast(firstDuration);
    }

    private async Task RejectTokoYAsync(AppDbContext db, AgentService service, Guid actionId)
    {
        var clock = Stopwatch.StartNew();
        var proposal = (await service.RejectAsync(actionId, "Toko Y pelanggan lama, jangan ditagih dulu sampai akhir bulan", default)).Value!;
        var proposalRun = await db.AgentRuns.SingleAsync(r => r.Trigger == AgentRunTrigger.RuleProposal);
        var proposalStep = (await service.GetRunAsync(proposalRun.Id, default))!.Steps.Single();
        output.WriteLine($"== Usulan aturan: {proposalRun.Status}, {proposalStep.TokenCount} token, {proposalStep.DurationMs} ms, {proposalStep.Model}");
        output.WriteLine($"1. {proposalStep.ToolName} {proposalStep.Input} => {proposalStep.Output}");
        output.WriteLine($"Usulan aturan: {proposal.RuleType} sampai {proposal.ValidUntil:yyyy-MM-dd}, dari LLM: {proposal.FromLlm}");
        var second = (await service.ConfirmRuleAsync(actionId, new ConfirmRuleRequest
        {
            RuleType = proposal.RuleType, ValidUntil = proposal.ValidUntil, Reason = proposal.Reason
        }, default)).Value!;
        var duration = clock.Elapsed;
        await PrintAsync("Toko Y ditolak", service, second);

        Assert.Equal(AgentRunStatus.Completed, second.Status);
        Assert.DoesNotContain(second.Plan!.Actions, a => a.TargetName == "Toko Y");
        Assert.True(proposal.FromLlm);
        AssertFast(duration);
    }

    [GeminiLiveFact]
    public async Task Target_mustahil()
    {
        var business = await TestDatabase.CreateBusinessAsync(rows =>
            rows.OfType<CashEntry>().Single(e => e.Category == "Gaji").Amount = 40_000_000m);
        await using var db = TestDatabase.Create(business);
        var service = TestDatabase.Service(db, CreateGemini());

        var clock = Stopwatch.StartNew();
        var result = (await service.RunAsync(AgentRunTrigger.Manual, default)).Value!;
        var duration = clock.Elapsed;
        await PrintAsync("Target mustahil", service, result);

        Assert.Equal(AgentRunStatus.Infeasible, result.Status);
        AssertFast(duration);
    }

    private void AssertFast(TimeSpan duration)
    {
        output.WriteLine($"Lama proses: {duration.TotalSeconds:0.0} detik");
        Assert.True(duration < TimeSpan.FromSeconds(60), "Kasus harus selesai di bawah 60 detik.");
    }

    private static GeminiClient CreateGemini() => new(
        new HttpClient { BaseAddress = new Uri("https://generativelanguage.googleapis.com/") },
        Options.Create(TestDatabase.Configuration.GetSection("Gemini").Get<GeminiOptions>()!),
        LoggerFactory.Create(b => b.AddConsole()).CreateLogger<GeminiClient>());

    private async Task PrintAsync(string scenario, AgentService service, AgentRunResultResponse result)
    {
        var log = (await service.GetRunAsync(result.RunId, default))!;
        output.WriteLine($"== {scenario}: {result.Status}, {log.TotalTokens} token, {log.Steps.Sum(s => s.DurationMs)} ms");
        foreach (var step in log.Steps)
            output.WriteLine($"{step.StepNo}. [{step.DurationMs} ms, {step.TokenCount} token, {step.Model}] {step.ToolName} {step.Input} => {step.Output}");
        output.WriteLine(result.Message);
        foreach (var action in result.Plan?.Actions ?? [])
            output.WriteLine($"- {action.Type} {action.TargetName} {action.Date:yyyy-MM-dd} {action.CashImpact}");
    }
}
