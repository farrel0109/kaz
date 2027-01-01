using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Pemeriksaan pagi usaha nyata. Datanya fiktif, sama seperti demo: kas tanpa tindakan pada 25 Januari adalah -Rp12.000.000.</summary>
public class MorningCheckTests
{
    private static readonly DateOnly Jan11 = new(2027, 1, 11), Jan12 = new(2027, 1, 12), Jan13 = new(2027, 1, 13);
    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse>[] Plan1 =
        [Call("cari_piutang"), Call("cari_po"), Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("POSTPONE_PO", 6, "2027-02-01"))];

    private sealed class Owner : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly ManualClock _clock = new(new DateTimeOffset(2027, 1, 10, 2, 0, 0, TimeSpan.Zero));

        public Guid Business { get; }

        private Owner(Guid business, FakeLlm llm, BusinessOptions limits)
        {
            Business = business;
            var services = new ServiceCollection().AddLogging().AddAgent().AddSingleton<ILlmClient>(llm).AddSingleton<TimeProvider>(_clock)
                .AddSingleton(Options.Create(TestDatabase.Limits())).AddSingleton(Options.Create(limits))
                .AddScoped<BusinessRepository>().AddScoped<DataEntryRepository>().AddScoped<GoalService>();
            services.AddDbContext<AppDbContext>(o => AppDbContext.Configure(o, TestDatabase.ConnectionString!));
            _provider = services.BuildServiceProvider(validateScopes: true);
        }

        public static async Task<Owner> CreateAsync(FakeLlm llm, BusinessOptions? limits = null, bool isDemo = false, BusinessTimeZone zone = BusinessTimeZone.WIB)
        {
            var owner = new Owner(isDemo ? await TestDatabase.CreateBusinessAsync() : await TestDatabase.CreateRealBusinessAsync(zone), llm, limits ?? TestDatabase.RealLimits());
            await owner.SetAsync(db => db.Businesses.ExecuteUpdateAsync(s => s
                .SetProperty(b => b.LastOpenedAt, owner._clock.GetUtcNow()).SetProperty(b => b.LastMorningCheckOn, new DateOnly(2027, 1, 10))));
            return owner;
        }

        public void GoTo(DateOnly day, double hour) => _clock.Advance(
            (BusinessClock.StartOfDay(BusinessTimeZone.WIB, new DateTimeOffset(day, new TimeOnly(12, 0), TimeSpan.Zero)).AddHours(hour) - _clock.GetUtcNow()).TotalSeconds);

        public async Task<T> UseAsync<TService, T>(Func<TService, Task<T>> work) where TService : notnull
        {
            await using var scope = _provider.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<JobBusiness>().Use(Business);
            return await work(scope.ServiceProvider.GetRequiredService<TService>());
        }

        public Task SetAsync(Func<AppDbContext, Task<int>> work) => UseAsync(work);
        public Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> work) => UseAsync(work);

        /// <summary>
        /// Satu putaran pekerja pada proses yang baru hidup, jadi antreannya selalu kosong. Hasilnya true jika usaha ini masuk antrean.
        /// Hanya usaha ini yang diproses, karena database test dipakai bersama.
        /// </summary>
        public async Task<bool> TickAsync()
        {
            var found = TestDatabase.Rechecks(_clock);
            var scopes = _provider.GetRequiredService<IServiceScopeFactory>();
            await new MorningCheckWorker(scopes, found, _provider.GetRequiredService<IOptions<BusinessOptions>>(), _clock,
                NullLogger<MorningCheckWorker>.Instance).AddDueAsync(default);
            if (!found.IsPending(Business)) return false;
            var own = TestDatabase.Rechecks(_clock);
            own.AddIfIdle(Business, DataChange.MorningCheck);
            _clock.Advance(5);
            await new RecheckWorker(own, scopes, NullLogger<RecheckWorker>.Instance).ProcessDueAsync(default);
            return true;
        }

        public Task<List<AgentRun>> RunsAsync() => QueryAsync(db => db.AgentRuns.AsNoTracking()
            .Where(r => r.Trigger == AgentRunTrigger.DataChanged).OrderBy(r => r.StartedAt).ToListAsync());

        public async Task<AgentRunResponse> FinishAsync()
        {
            var id = (await QueryAsync(db => db.AgentRuns.Where(r => r.Status == AgentRunStatus.Running).Select(r => r.Id).SingleAsync()));
            await UseAsync<AgentService, int>(async s => { await s.ExecuteAsync(id, default); return 0; });
            return await UseAsync<AgentService, AgentRunResponse>(async s => (await s.GetRunAsync(id, default))!);
        }

        public async Task<PlanResponse> PlanAsync() => (await UseAsync<AgentService, List<PlanResponse>>(s => s.GetPlansAsync(default)))[0];

        public async Task<PlanResponse> CreatePlanAsync()
        {
            Assert.Null((await UseAsync<AgentService, ServiceResult<AgentRunStartedResponse>>(s => s.StartAsync(AgentRunTrigger.Manual, default))).Error);
            await FinishAsync();
            return await PlanAsync();
        }

        public async Task ExecuteAsync(PlanResponse plan)
        {
            foreach (var action in plan.Actions)
                Assert.Null((await UseAsync<ApprovalService, ServiceResult<ApprovalResponse>>(s => s.ApproveAsync(action.Id, action.ContentHash!, default))).Error);
            Assert.Null((await UseAsync<ApprovalService, ServiceResult<ExecutionResponse>>(s => s.ExecuteAsync(plan.Id, default))).Error);
            var ids = plan.Actions.Select(a => a.Id).ToList();
            await SetAsync(db => db.OutboundMessages.Where(m => ids.Contains(m.ActionId)).ExecuteUpdateAsync(s => s.SetProperty(m => m.SentAt, _clock.GetUtcNow())));
        }

        public Task PromiseAsync(DateOnly date) => SetAsync(db =>
            db.Invoices.Where(i => i.Amount == 7_000_000m).ExecuteUpdateAsync(s => s.SetProperty(i => i.PromisedDate, date)));

        public Task<BusinessStatusResponse?> OpenAsync() => UseAsync<GoalService, BusinessStatusResponse?>(s => s.GetStatusAsync(default));
        public bool IsPending => _provider.GetRequiredService<RecheckQueue>().IsPending(Business);

        public ValueTask DisposeAsync() => _provider.DisposeAsync();
    }

    [Theory]
    [InlineData(BusinessTimeZone.WIB, "2027-01-10T22:59:59Z", false)]
    [InlineData(BusinessTimeZone.WIB, "2027-01-10T23:00:00Z", true)]
    [InlineData(BusinessTimeZone.WITA, "2027-01-10T21:59:59Z", false)]
    [InlineData(BusinessTimeZone.WITA, "2027-01-10T22:00:00Z", true)]
    [InlineData(BusinessTimeZone.WIT, "2027-01-10T20:59:59Z", false)]
    [InlineData(BusinessTimeZone.WIT, "2027-01-10T21:00:00Z", true)]
    [InlineData(BusinessTimeZone.WIB, "2027-01-11T16:59:59Z", true)]
    [InlineData(null, "2027-01-11T03:00:00Z", false)]
    public void Waktunya_mulai_pukul_enam_di_zona_usaha(BusinessTimeZone? zone, string now, bool isDue)
    {
        var (at, six) = (DateTimeOffset.Parse(now), TimeSpan.FromHours(6));

        Assert.Equal(isDue, MorningCheck.IsDue(zone, new DateOnly(2027, 1, 10), at, six));
        Assert.Equal(isDue, MorningCheck.IsDue(zone, null, at, six));
        Assert.False(MorningCheck.IsDue(zone, Jan11, at, six));
    }

    [DatabaseFact]
    public async Task Janji_yang_lewat_memulai_agen_sekali_dan_menyebut_penyebabnya()
    {
        await using var owner = await Owner.CreateAsync(new FakeLlm([.. Plan1, Call("cari_piutang"), Submit(("COLLECT_INVOICE", 7, "2027-01-20"))]));
        await owner.ExecuteAsync(await owner.CreatePlanAsync());
        await owner.PromiseAsync(Jan12);
        owner.GoTo(Jan12, 9);
        // Hari yang dijanjikan belum lewat, jadi target masih aman.
        Assert.True(await owner.TickAsync());
        Assert.Empty(await owner.RunsAsync());

        owner.GoTo(Jan13, 5.9);
        Assert.False(await owner.TickAsync());
        // Server baru hidup siang hari tetap memeriksa, lalu tidak mengulang walaupun dimulai ulang.
        owner.GoTo(Jan13, 13);
        Assert.True(await owner.TickAsync());
        Assert.Single(await owner.RunsAsync());
        Assert.False(await owner.TickAsync());

        var run = await owner.FinishAsync();
        Assert.Equal("Pemeriksaan pagi: Toko X berjanji bayar kemarin, tetapi belum tercatat dibayar.", run.Steps[0].Summary);
        Assert.DoesNotContain("Toko X", run.Steps[0].Output.ToString());
        Assert.Equal(AgentRunStatus.Completed, run.Status);

        // Tagihan yang dikirim lagi memakai tanggal yang baru, dan tidak lagi dianggap dijanjikan.
        await owner.ExecuteAsync(await owner.PlanAsync());
        var plan = await owner.PlanAsync();
        Assert.Equal(1_000_000m, plan.Cash!.AtTarget);
        var action = Assert.Single(plan.Actions);
        Assert.Equal((true, 7_000_000m, CashCertainty.Uncertain), (action.IsExpected, action.CashImpact, action.Certainty));
        owner.GoTo(new(2027, 1, 14), 7);
        Assert.True(await owner.TickAsync());
        Assert.Single(await owner.RunsAsync());
    }

    [DatabaseFact]
    public async Task Rencana_yang_masih_sah_tidak_disusun_ulang_sampai_tanggalnya_lewat()
    {
        await using var owner = await Owner.CreateAsync(new FakeLlm([.. Plan1, .. Plan1]));
        var plan = await owner.CreatePlanAsync();
        owner.GoTo(Jan11, 7);

        Assert.True(await owner.TickAsync());

        Assert.Empty(await owner.RunsAsync());
        Assert.Equal(plan.Id, (await owner.PlanAsync()).Id);
        Assert.Equal(Jan11, await owner.QueryAsync(db => db.Businesses.Select(b => b.LastMorningCheckOn).SingleAsync()));
        // Tagihannya seharusnya sudah dibayar, tetapi rencananya tidak pernah dijalankan.
        await owner.SetAsync(db => db.PlanActions.Where(a => a.ActionType == PlanActionType.CollectInvoice)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Payload, """{"Date":"2027-01-11"}""")));
        owner.GoTo(Jan12, 7);
        Assert.True(await owner.TickAsync());
        Assert.Single(await owner.RunsAsync());
        Assert.Equal("Pemeriksaan pagi: target belum tercapai dan belum ada rencana yang masih berlaku.", (await owner.FinishAsync()).Steps[0].Summary);
    }

    [DatabaseFact]
    public async Task Target_yang_mustahil_tidak_diperiksa_ulang_setiap_pagi()
    {
        await using var owner = await Owner.CreateAsync(new FakeLlm(
            Call("proyeksi_kas"), Call("ajukan_rencana", new { aksi = Array.Empty<object>(), target_mustahil = true })));
        await owner.SetAsync(db => db.CashGoals.ExecuteUpdateAsync(s => s.SetProperty(g => g.MinimumCash, 900_000_000m)));
        owner.GoTo(Jan11, 7);
        Assert.True(await owner.TickAsync());
        Assert.Equal(AgentRunStatus.Infeasible, (await owner.FinishAsync()).Status);

        owner.GoTo(Jan12, 7);
        Assert.True(await owner.TickAsync());

        Assert.Single(await owner.RunsAsync());
    }

    [DatabaseFact]
    public async Task Usaha_yang_ditinggalkan_dan_demo_tidak_diperiksa()
    {
        await using var owner = await Owner.CreateAsync(new FakeLlm());
        await using var demo = await Owner.CreateAsync(new FakeLlm(), isDemo: true);
        // Terakhir dibuka 10 Januari pukul 09.00 WIB.
        owner.GoTo(new(2027, 1, 17), 8.9);
        demo.GoTo(Jan12, 9);
        Assert.False(await demo.TickAsync());
        Assert.True(await owner.TickAsync());
        owner.GoTo(new(2027, 1, 18), 9);
        Assert.False(await owner.TickAsync());

        // Dibuka lagi: langsung masuk antrean, dan halaman tahu harus menunggu.
        Assert.False(owner.IsPending);
        await owner.OpenAsync();
        Assert.True(owner.IsPending);
        Assert.True(await owner.TickAsync());
        await demo.OpenAsync();
        Assert.False(demo.IsPending);
    }

    [DatabaseFact]
    public async Task Jatah_habis_atau_penolakan_yang_ditinggalkan_tidak_membuat_pemeriksaan_berulang()
    {
        await using var limited = await Owner.CreateAsync(new FakeLlm(), TestDatabase.RealLimits(runsPerDay: 0));
        limited.GoTo(Jan11, 7);
        Assert.True(await limited.TickAsync());
        Assert.Empty(await limited.RunsAsync());
        Assert.False(await limited.TickAsync());

        await using var owner = await Owner.CreateAsync(new FakeLlm(Plan1));
        var plan = await owner.CreatePlanAsync();
        owner.GoTo(Jan11, 6.5);
        await owner.SetAsync(db => db.Plans.ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PlanStatus.Rejected)));
        await owner.SetAsync(async db =>
        {
            db.Approvals.Add(new Approval
            {
                Id = Guid.NewGuid(), BusinessId = owner.Business, ActionId = plan.Actions[0].Id, Decision = ApprovalDecision.Rejected,
                PayloadHash = "", DecidedAt = new DateTimeOffset(2027, 1, 10, 23, 15, 0, TimeSpan.Zero)
            });
            return await db.SaveChangesAsync();
        });
        // Ditolak 15 menit lalu, jadi pemilik mungkin masih memilih aturannya.
        Assert.True(await owner.TickAsync());
        Assert.Empty(await owner.RunsAsync());
        owner.GoTo(Jan12, 7);
        Assert.True(await owner.TickAsync());
        Assert.Single(await owner.RunsAsync());
    }

    [DatabaseFact]
    public async Task Perkiraan_yang_lewat_dan_perubahan_lain_disebut_bersama()
    {
        await using var owner = await Owner.CreateAsync(new FakeLlm());
        await owner.SetAsync(db =>
        {
            db.CashEntries.Add(new CashEntry
            {
                Id = Guid.NewGuid(), BusinessId = owner.Business, EntryDate = Jan11, Amount = 700_000m, Direction = CashDirection.In,
                Category = "Titipan", IsForecast = true, Certainty = CashCertainty.Certain
            });
            return db.SaveChangesAsync();
        });
        owner.GoTo(Jan13, 7);
        var step = await owner.UseAsync<AgentService, RecheckResult>(s => s.RecheckAsync(DataChange.InvoiceAdded | DataChange.MorningCheck, default));
        Assert.Equal(RecheckResult.Started, step);

        var run = await owner.UseAsync<AgentService, AgentRunResponse>(async s => (await s.GetRunAsync((await owner.RunsAsync())[0].Id, default))!);

        Assert.Equal("Agen memeriksa ulang karena ada invoice baru. Pemeriksaan pagi: Perkiraan kas masuk Rp700.000 untuk 2 hari lalu belum Anda jawab, jadi belum dihitung.",
            run.Steps[0].Summary);
    }
}
