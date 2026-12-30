using System.Collections.Concurrent;
using System.Diagnostics;
using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace KaZ.Tests;

/// <summary>Memanggil Gemini asli dan bisa menimbulkan biaya, jadi hanya berjalan jika KAZ_GEMINI_LIVE=1.</summary>
public sealed class GeminiLiveTheoryAttribute : TheoryAttribute
{
    public GeminiLiveTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("KAZ_GEMINI_LIVE") != "1") Skip = "Setel KAZ_GEMINI_LIVE=1 untuk memanggil Gemini asli.";
    }
}

/// <summary>Tiga kasus demo, masing-masing tiga kali. Rangkuman hasilnya disimpan di docs/uji-agen.md.</summary>
public class GeminiLiveTests(ITestOutputHelper output)
{
    private static readonly ConcurrentQueue<DateTime> Requests = new();
    private static bool _isDailyQuotaUsedUp;

    [GeminiLiveTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Kas_kurang_lalu_toko_y_ditolak(int attempt)
    {
        var business = await TestDatabase.CreateBusinessAsync();
        await using var db = TestDatabase.Create(business);
        var service = TestDatabase.Service(db, CreateGemini());

        await WaitForRateLimitAsync();
        var clock = Stopwatch.StartNew();
        var first = (await service.RunAsync(AgentRunTrigger.Manual, default)).Value!;
        var isFirstOk = await ReportAsync($"Kas kurang, percobaan {attempt}", service, first, clock.Elapsed,
            first.Status == AgentRunStatus.Completed && first.Plan!.Actions.All(a => a.CashImpact != 0));

        var tokoY = first.Plan?.Actions.FirstOrDefault(a => a.TargetName == "Toko Y");
        if (tokoY is null)
        {
            Assert.Fail("Tidak ada rencana yang menagih Toko Y, jadi penolakan tidak bisa diuji pada percobaan ini.");
            return;
        }

        var context = await new AgentRepository(db, new CashDataRepository(db)).GetContextAsync(default);
        var tokoYCode = new CodeNames(context!).CodeOf(tokoY.TargetId);
        await WaitForRateLimitAsync();
        clock.Restart();
        var proposal = (await service.RejectAsync(tokoY.Id, "Toko Y pelanggan lama, jangan ditagih dulu sampai akhir bulan", default)).Value!;
        output.WriteLine($"Usulan aturan: {proposal.RuleType} sampai {proposal.ValidUntil:yyyy-MM-dd}, dari LLM: {proposal.FromLlm}, {clock.ElapsedMilliseconds} ms");
        var second = (await service.ConfirmAndRunAsync(tokoY.Id, new ConfirmRuleRequest
        {
            RuleType = proposal.RuleType, ValidUntil = proposal.ValidUntil, Reason = proposal.Reason
        })).Value!;
        var duration = clock.Elapsed;
        var steps = (await service.GetRunAsync(second.RunId, default))!.Steps;
        var isTokoYUsed = steps.Any(s => s.Input.GetRawText().Contains($"\"{tokoYCode}\""));
        output.WriteLine($"Toko Y ({tokoYCode}) muncul lagi: {(isTokoYUsed ? "ya" : "tidak")}");
        var isSecondOk = await ReportAsync($"Toko Y ditolak, percobaan {attempt}", service, second, duration,
            second.Status == AgentRunStatus.Completed && proposal.FromLlm && !isTokoYUsed
                && second.Plan!.Actions.All(a => a.TargetName != "Toko Y" && a.CashImpact != 0));

        Assert.True(isFirstOk && isSecondOk);
    }

    [GeminiLiveTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Target_mustahil(int attempt)
    {
        var business = await TestDatabase.CreateBusinessAsync(rows =>
            rows.OfType<CashEntry>().Single(e => e.Category == "Gaji").Amount = 40_000_000m);
        await using var db = TestDatabase.Create(business);
        var service = TestDatabase.Service(db, CreateGemini());

        await WaitForRateLimitAsync();
        var clock = Stopwatch.StartNew();
        var result = (await service.RunAsync(AgentRunTrigger.Manual, default)).Value!;

        Assert.True(await ReportAsync($"Target mustahil, percobaan {attempt}", service, result, clock.Elapsed,
            result.Status == AgentRunStatus.Infeasible));
    }

    /// <summary>Paket gratis hanya 15 permintaan per menit, dan satu kasus memakai paling banyak 11.</summary>
    private static async Task WaitForRateLimitAsync()
    {
        Assert.False(_isDailyQuotaUsedUp, "Tidak dijalankan karena kuota harian sudah habis.");
        while (Requests.Count(time => time > DateTime.UtcNow.AddSeconds(-62)) > 3) await Task.Delay(1000);
    }

    private static GeminiClient CreateGemini() => new(
        new HttpClient(new CountingHandler()) { BaseAddress = new Uri("https://generativelanguage.googleapis.com/") },
        Options.Create(TestDatabase.Configuration.GetSection("Gemini").Get<GeminiOptions>()!),
        LoggerFactory.Create(b => b.AddConsole()).CreateLogger<GeminiClient>());

    private async Task<bool> ReportAsync(
        string scenario, AgentService service, FinishedRun result, TimeSpan duration, bool isCorrect)
    {
        var isOk = isCorrect && duration < TimeSpan.FromSeconds(60);
        _isDailyQuotaUsedUp |= result.Message.Contains("Kuota harian");
        var log = (await service.GetRunAsync(result.RunId, default))!;
        output.WriteLine($"== {scenario}: {(isOk ? "LOLOS" : "GAGAL")}, {result.Status}, {log.TotalTokens} token, "
            + $"{duration.TotalSeconds:0.0} detik, {Requests.Count} permintaan sejak awal");
        foreach (var step in log.Steps)
            output.WriteLine($"{step.StepNo}. [{step.DurationMs} ms, {step.TokenCount} token, {step.Model}] {step.ToolName} {step.Input} => {step.Output}");
        output.WriteLine(result.Message);
        foreach (var action in result.Plan?.Actions ?? [])
            output.WriteLine($"- {action.Type} {action.TargetName} {action.Date:yyyy-MM-dd} {action.CashImpact} {(action.IsOptional ? "opsional " : "")}{action.Reason}");
        return isOk;
    }

    private sealed class CountingHandler() : DelegatingHandler(new HttpClientHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue(DateTime.UtcNow);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
