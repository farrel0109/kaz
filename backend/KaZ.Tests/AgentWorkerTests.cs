using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Memakai pendaftaran layanan yang sama dengan Program.cs, tanpa permintaan HTTP dan tanpa token.</summary>
public class AgentWorkerTests
{
    private static ServiceProvider CreateProvider(ILlmClient llm)
    {
        var services = new ServiceCollection().AddLogging().AddAgent().AddSingleton(llm).AddScoped<DashboardService>();
        services.AddDbContext<AppDbContext>(o => AppDbContext.Configure(o, TestDatabase.ConnectionString!));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static AgentWorker Worker(ServiceProvider provider) => new(
        provider.GetRequiredService<AgentJobQueue>(), provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AgentWorker>.Instance);

    private static FakeLlm CollectBoth() => new(Call("cari_piutang"),
        Submit(("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")));

    private static async Task<Guid> StartAsync(Guid businessId)
    {
        await using var db = TestDatabase.Create(businessId);
        return (await TestDatabase.Service(db, new FakeLlm()).StartAsync(AgentRunTrigger.Manual, default)).Value!.RunId;
    }

    [DatabaseFact]
    public async Task Dua_usaha_di_latar_belakang_hanya_mengubah_datanya_sendiri()
    {
        Guid[] businesses = [await TestDatabase.CreateBusinessAsync(), await TestDatabase.CreateBusinessAsync()];
        var bystander = await TestDatabase.CreateBusinessAsync();
        var runs = await Task.WhenAll(businesses.Select(StartAsync));

        await Task.WhenAll(businesses.Select(async (business, i) =>
        {
            await using var provider = CreateProvider(CollectBoth());
            await Worker(provider).ProcessAsync(new AgentJob(business, runs[i]), default);
        }));

        foreach (var (business, run) in businesses.Zip(runs))
        {
            await using var db = TestDatabase.Create(business);
            var saved = await db.AgentRuns.SingleAsync();
            Assert.Equal((run, AgentRunStatus.Completed), (saved.Id, saved.Status));
            var plan = await db.Plans.SingleAsync();
            var invoices = await db.Invoices.Select(i => i.Id).ToListAsync();
            var actions = await db.PlanActions.ToListAsync();
            Assert.Equal(business, plan.BusinessId);
            Assert.Equal(invoices.Order(), actions.Select(a => a.TargetId).Order());
            Assert.All(await db.AgentSteps.ToListAsync(), s => Assert.Equal(run, s.RunId));
        }
        await using var other = TestDatabase.Create(bystander);
        Assert.False(await other.AgentRuns.AnyAsync() || await other.Plans.AnyAsync() || await other.AgentSteps.AnyAsync());
    }

    [DatabaseFact]
    public async Task Pekerjaan_dengan_usaha_yang_salah_tidak_menyentuh_run_usaha_lain()
    {
        var owner = await TestDatabase.CreateBusinessAsync();
        var other = await TestDatabase.CreateBusinessAsync();
        var run = await StartAsync(owner);
        await using var provider = CreateProvider(CollectBoth());

        await Worker(provider).ProcessAsync(new AgentJob(other, run), default);

        await using var db = TestDatabase.Create(owner);
        Assert.Equal(AgentRunStatus.Running, (await db.AgentRuns.SingleAsync()).Status);
        Assert.False(await db.AgentSteps.AnyAsync());
    }

    [DatabaseFact]
    public async Task Usaha_pekerjaan_menang_atas_token_permintaan_yang_masih_terbawa()
    {
        var owner = await TestDatabase.CreateBusinessAsync();
        var run = await StartAsync(owner);
        await using var provider = CreateProvider(CollectBoth());
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            User = new(new System.Security.Claims.ClaimsIdentity(
                [new(TokenCurrentBusiness.ClaimType, Guid.NewGuid().ToString())], "uji"))
        };

        await Worker(provider).ProcessAsync(new AgentJob(owner, run), default);

        await using var db = TestDatabase.Create(owner);
        Assert.Equal(owner, (await db.Plans.SingleAsync()).BusinessId);
    }

    [Fact]
    public async Task Tanpa_token_dan_tanpa_pekerjaan_usahanya_kosong()
    {
        await using var provider = new ServiceCollection().AddLogging().AddAgent().BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        Assert.Null(scope.ServiceProvider.GetRequiredService<ICurrentBusiness>().BusinessId);
    }

    [DatabaseFact]
    public async Task Langkah_terbaru_terlihat_selama_agen_masih_berjalan()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        await using var provider = CreateProvider(new HangingLlm(new FakeLlm(Call("cari_piutang"))));
        var run = await StartAsync(business);
        using var stop = new CancellationTokenSource();
        var work = Worker(provider).ProcessAsync(new AgentJob(business, run), stop.Token);

        await using var db = TestDatabase.Create(business);
        var service = TestDatabase.Service(db, new FakeLlm());
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var seen = await service.GetRunAsync(run, default);
        while (seen!.Steps.Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            seen = await service.GetRunAsync(run, default);
        }
        var dashboard = await new DashboardService(new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)), service, TestDatabase.Rechecks()).GetAsync(default);

        Assert.Equal(AgentRunStatus.Running, seen.Status);
        Assert.Equal("Memeriksa piutang. 2 tagihan belum dibayar.", Assert.Single(seen.Steps).Summary);
        Assert.Equal((new AgentRunRefResponse(run, AgentRunStatus.Running), 20_000_000m, -12_000_000m),
            (dashboard!.LatestRun, dashboard.CurrentCash, dashboard.WithoutAction.AtTarget));

        // Aplikasi berhenti di tengah jalan: run ditandai gagal dan bisa dicoba lagi.
        await stop.CancelAsync();
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        var stopped = await service.GetRunAsync(run, default);
        Assert.Equal((AgentRunStatus.Failed, true), (stopped!.Status, stopped.CanRetry));
        Assert.Contains("coba lagi", stopped.Message);
    }

    [DatabaseFact]
    public async Task Pesan_kegagalan_llm_tersimpan_untuk_halaman()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var run = await StartAsync(business);
        await using var provider = CreateProvider(new FakeLlm(Fail("Gemini menolak permintaan (503).")));

        await Worker(provider).ProcessAsync(new AgentJob(business, run), default);

        await using var db = TestDatabase.Create(business);
        var result = await TestDatabase.Service(db, new FakeLlm()).GetRunAsync(run, default);
        Assert.Equal((AgentRunStatus.Failed, true), (result!.Status, result.CanRetry));
        Assert.Contains("503", result.Message);
    }

    [DatabaseFact]
    public async Task Setiap_sesi_demo_punya_usaha_sendiri_yang_punya_masa_berlaku()
    {
        await TestDatabase.CreateBusinessAsync();
        await using var db = TestDatabase.Create(null);
        var first = await DemoData.CreateSessionAsync(db, TimeSpan.FromHours(12), default);
        var second = await DemoData.CreateSessionAsync(db, TimeSpan.FromHours(12), default);

        Assert.NotEqual(first, second);
        await using var owner = TestDatabase.Create(first);
        Assert.True((await owner.Businesses.SingleAsync()).ExpiresAt > DateTimeOffset.UtcNow.AddHours(11));
        Assert.Equal(2, await owner.Invoices.CountAsync());
    }
}
