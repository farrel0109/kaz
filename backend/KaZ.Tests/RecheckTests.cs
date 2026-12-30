using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Agen memeriksa ulang sendiri setelah data berubah. Kas awal tanpa tindakan pada 25 Januari adalah -Rp12.000.000.</summary>
public class RecheckTests
{
    private static readonly DateOnly Jan20 = new(2027, 1, 20);

    /// <summary>Menagih Toko X dan Toko Y, kas target tepat Rp0.</summary>
    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse>[] TagihXDanY =
        [Call("cari_piutang"), Submit(("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23"))];

    /// <summary>Menagih Toko X dan menunda PO Supplier B. Cukup untuk menutup Rp13.000.000.</summary>
    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse>[] TagihXTundaB =
        [Call("cari_piutang"), Call("cari_po"), Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("POSTPONE_PO", 6, "2027-01-27"))];

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(double seconds) => _now += TimeSpan.FromSeconds(seconds);
    }

    /// <summary>Satu sesi dengan pendaftaran layanan yang sama seperti aplikasi, tetapi waktunya dimajukan oleh test.</summary>
    private sealed class Session(Guid business, ServiceProvider provider, ManualClock clock, FakeLlm llm) : IAsyncDisposable
    {
        public Guid Business => business;
        public int LlmCalls => llm.Sent.Count;
        public string LastPrompt => llm.Sent[^1];

        public static async Task<Session> CreateAsync(FakeLlm? llm = null, DemoOptions? limits = null)
        {
            var clock = new ManualClock();
            llm ??= new FakeLlm(TagihXDanY);
            var services = new ServiceCollection().AddLogging().AddAgent().AddSingleton<ILlmClient>(llm).AddSingleton<TimeProvider>(clock)
                .AddSingleton(Options.Create(limits ?? TestDatabase.Limits()))
                .AddScoped<DashboardService>().AddScoped<DataEntryRepository>().AddScoped<DataEntryService>()
                .AddScoped<PaymentRepository>().AddScoped<PaymentService>();
            services.AddDbContext<AppDbContext>(o => AppDbContext.Configure(o, TestDatabase.ConnectionString!));
            return new Session(await TestDatabase.CreateBusinessAsync(), services.BuildServiceProvider(validateScopes: true), clock, llm);
        }

        public async Task<T> UseAsync<TService, T>(Func<TService, Task<T>> work) where TService : notnull
        {
            await using var scope = provider.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<JobBusiness>().Use(business);
            return await work(scope.ServiceProvider.GetRequiredService<TService>());
        }

        public Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> work) => UseAsync(work);
        public Task<DashboardResponse> DashboardAsync() => UseAsync<DashboardService, DashboardResponse>(async s => (await s.GetAsync(default))!);
        public Task<List<AgentRun>> RunsAsync() => QueryAsync(db => db.AgentRuns.AsNoTracking().OrderBy(r => r.StartedAt).ToListAsync());

        public Task<ServiceResult<CreatedResponse>> AddInvoiceAsync(decimal amount = 1_000_000m, string name = "Toko Z") =>
            UseAsync<DataEntryService, ServiceResult<CreatedResponse>>(s =>
                s.AddInvoiceAsync(new(null, new NewCustomerRequest(name, 0), amount, Jan20), default));

        public Task<ServiceResult<CreatedResponse>> AddPoAsync(decimal amount = 1_000_000m, string name = "Supplier C") =>
            UseAsync<DataEntryService, ServiceResult<CreatedResponse>>(s => s.AddPurchaseOrderAsync(
                new(null, new NewSupplierRequest(name, false), amount, Jan20, 30, IsBestSeller: false, IsShipped: true), default));

        public Task<ServiceResult<CreatedResponse>> AddCashAsync(CashDirection direction, decimal amount) =>
            UseAsync<DataEntryService, ServiceResult<CreatedResponse>>(s =>
                s.AddCashForecastAsync(new(direction, amount, Jan20, "Uji", CashCertainty.Certain), default));

        public async Task<ServiceResult<PaymentResponse>> PayInvoiceAsync(decimal amount)
        {
            var id = await QueryAsync(db => db.Invoices.Where(i => i.Amount == amount).Select(i => i.Id).SingleAsync());
            return await UseAsync<PaymentService, ServiceResult<PaymentResponse>>(s => s.PayInvoiceAsync(id, default));
        }

        public async Task<ServiceResult<PaymentResponse>> PayPoAsync(decimal amount)
        {
            var id = await QueryAsync(db => db.PurchaseOrders.Where(p => p.Amount == amount).Select(p => p.Id).SingleAsync());
            return await UseAsync<PaymentService, ServiceResult<PaymentResponse>>(s => s.PayPurchaseOrderAsync(id, default));
        }

        /// <summary>Memajukan waktu, lalu memeriksa sekali seperti RecheckWorker.</summary>
        public async Task WaitAsync(double seconds)
        {
            clock.Advance(seconds);
            await new RecheckWorker(provider.GetRequiredService<RecheckQueue>(), provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<RecheckWorker>.Instance).ProcessDueAsync(default);
        }

        /// <summary>Menjalankan run yang sedang tercatat sampai selesai, seperti AgentWorker.</summary>
        public async Task<AgentRunResponse> FinishRunAsync()
        {
            var id = (await RunsAsync()).Single(r => r.Status == AgentRunStatus.Running).Id;
            await new AgentWorker(provider.GetRequiredService<AgentJobQueue>(), provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<AgentWorker>.Instance).ProcessAsync(new AgentJob(business, id), default);
            return await UseAsync<AgentService, AgentRunResponse>(async s => (await s.GetRunAsync(id, default))!);
        }

        public async Task<PlanResponse> CreatePlanAsync()
        {
            Assert.Null((await UseAsync<AgentService, ServiceResult<AgentRunStartedResponse>>(s => s.StartAsync(AgentRunTrigger.Manual, default))).Error);
            await FinishRunAsync();
            return (await DashboardAsync()).Plans[0];
        }

        public async Task ApproveAsync(PlanActionResponse action) => Assert.Null((await UseAsync<ApprovalService, ServiceResult<ApprovalResponse>>(
            s => s.ApproveAsync(action.Id, action.ContentHash!, default))).Error);

        public Task<ServiceResult<ExecutionResponse>> ExecuteAsync(PlanResponse plan) =>
            UseAsync<ApprovalService, ServiceResult<ExecutionResponse>>(s => s.ExecuteAsync(plan.Id, default));

        public ValueTask DisposeAsync() => provider.DisposeAsync();
    }

    // ---- Pemicu dan penyebab

    [DatabaseTheory]
    [InlineData("invoice", "invoice baru")]
    [InlineData("po", "PO baru")]
    [InlineData("kas", "perkiraan kas baru")]
    [InlineData("invoice dibayar", "invoice yang sudah dibayar")]
    [InlineData("po dibayar", "PO yang sudah dibayar")]
    public async Task Setiap_perubahan_data_memulai_agen_dan_menyebut_penyebabnya(string change, string cause)
    {
        await using var session = await Session.CreateAsync();
        Assert.Null(change switch
        {
            "invoice" => (await session.AddInvoiceAsync()).Error,
            "po" => (await session.AddPoAsync()).Error,
            "kas" => (await session.AddCashAsync(CashDirection.Out, 1_000_000m)).Error,
            "invoice dibayar" => (await session.PayInvoiceAsync(5_000_000m)).Error,
            _ => (await session.PayPoAsync(6_000_000m)).Error
        });

        Assert.True((await session.DashboardAsync()).IsRecheckPending);
        await session.WaitAsync(5);

        var run = Assert.Single(await session.RunsAsync());
        Assert.Equal((AgentRunTrigger.DataChanged, AgentRunStatus.Running), (run.Trigger, run.Status));
        var dashboard = await session.DashboardAsync();
        Assert.Equal((false, run.Id), (dashboard.IsRecheckPending, dashboard.LatestRun!.Id));
        var log = await session.UseAsync<AgentService, AgentRunResponse>(async s => (await s.GetRunAsync(run.Id, default))!);
        Assert.Equal($"Agen memeriksa ulang karena ada {cause}.", Assert.Single(log.Steps).Summary);
    }

    [DatabaseFact]
    public async Task Data_yang_ditolak_server_tidak_memicu_pemeriksaan()
    {
        await using var session = await Session.CreateAsync();
        Assert.NotNull((await session.AddInvoiceAsync(amount: -1)).Error);
        Assert.NotNull((await session.AddPoAsync(name: "Toko X")).Error);

        Assert.False((await session.DashboardAsync()).IsRecheckPending);
    }

    // ---- Waktu tunggu

    [DatabaseFact]
    public async Task Beberapa_input_hanya_memicu_satu_pemeriksaan_5_detik_setelah_yang_terakhir()
    {
        await using var session = await Session.CreateAsync();
        await session.AddInvoiceAsync();
        await session.WaitAsync(4);
        await session.AddPoAsync();
        await session.WaitAsync(4);
        await session.PayInvoiceAsync(5_000_000m);
        await session.WaitAsync(4.9);
        Assert.Empty(await session.RunsAsync());

        await session.WaitAsync(0.1);
        await session.WaitAsync(60);

        Assert.Single(await session.RunsAsync());
        var steps = await session.QueryAsync(db => db.AgentSteps.CountAsync());
        Assert.Equal(1, steps);
        var run = await session.FinishRunAsync();
        Assert.Equal("Agen memeriksa ulang karena ada invoice baru, PO baru, dan invoice yang sudah dibayar.", run.Steps[0].Summary);
    }

    [Fact]
    public void Waktu_tunggu_di_konfigurasi_5_detik()
    {
        var options = TestDatabase.Configuration.GetSection("Demo").Get<DemoOptions>()!;
        Assert.True(options.IsValid());
        Assert.Equal(TimeSpan.FromSeconds(5), options.RecheckDelay);
        options.RecheckDelay = TimeSpan.Zero;
        Assert.False(options.IsValid());
    }

    [Fact]
    public void Perubahan_selama_pemeriksaan_tidak_hilang()
    {
        var clock = new ManualClock();
        var queue = TestDatabase.Rechecks(clock);
        var business = Guid.NewGuid();
        queue.Add(business, DataChange.InvoiceAdded);
        clock.Advance(5);
        var due = Assert.Single(queue.GetDue());

        queue.Add(business, DataChange.PurchaseOrderAdded);
        queue.Complete(due);
        queue.Postpone(due);

        Assert.True(queue.IsPending(business));
        Assert.Empty(queue.GetDue());
        clock.Advance(5);
        queue.Complete(Assert.Single(queue.GetDue()));
        Assert.False(queue.IsPending(business));
    }

    // ---- Kas dihitung dulu tanpa LLM

    [DatabaseFact]
    public async Task Target_aman_tidak_menjalankan_agen_dan_tidak_memakai_jatah()
    {
        await using var session = await Session.CreateAsync();
        await session.AddCashAsync(CashDirection.In, 12_000_000m);

        await session.WaitAsync(5);

        Assert.Empty(await session.RunsAsync());
        Assert.Equal(0, session.LlmCalls);
        var dashboard = await session.DashboardAsync();
        Assert.Equal((false, null), (dashboard.IsRecheckPending, dashboard.LimitWarning));
    }

    [DatabaseFact]
    public async Task Rencana_yang_masih_sah_dan_persetujuannya_dibiarkan()
    {
        await using var session = await Session.CreateAsync();
        var plan = await session.CreatePlanAsync();
        await session.ApproveAsync(plan.Actions[0]);
        var calls = session.LlmCalls;

        await session.AddInvoiceAsync();
        await session.WaitAsync(5);

        Assert.Single(await session.RunsAsync());
        Assert.Equal(calls, session.LlmCalls);
        var after = Assert.Single((await session.DashboardAsync()).Plans);
        Assert.Equal((plan.Id, PlanStatus.Proposed, PlanActionStatus.Approved), (after.Id, after.Status, after.Actions[0].Status));
    }

    [DatabaseTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rencana_yang_tidak_lagi_sah_diganti_dan_persetujuan_lama_tidak_berlaku(bool isPaid)
    {
        await using var session = await Session.CreateAsync(new FakeLlm([.. TagihXDanY, .. TagihXTundaB]));
        var old = await session.CreatePlanAsync();
        foreach (var action in old.Actions) await session.ApproveAsync(action);

        // Tagihan yang dibayar membuat aksinya tidak bisa jalan. PO baru membuat targetnya kurang.
        if (isPaid) await session.PayInvoiceAsync(5_000_000m);
        else await session.AddPoAsync();
        await session.WaitAsync(5);
        var run = await session.FinishRunAsync();

        Assert.Equal((AgentRunTrigger.DataChanged, AgentRunStatus.Completed), (run.Trigger, run.Status));
        Assert.Contains("Data kas berubah", session.LastPrompt);
        var dashboard = await session.DashboardAsync();
        Assert.Equal([(2, PlanStatus.Proposed), (1, PlanStatus.Superseded)], dashboard.Plans.Select(p => (p.Version, p.Status)));
        Assert.Equal("Rencana versi 2 menggantikan versi 1. Persetujuan Anda untuk 2 aksi di versi 1 tidak berlaku lagi. Periksa dan putuskan lagi aksi di bawah.",
            dashboard.ReplacedNotice);
        Assert.All(dashboard.Plans[0].Actions, a => Assert.Equal(PlanActionStatus.Pending, a.Status));
        Assert.Equal((409, 409), ((await session.ExecuteAsync(old)).StatusCode, (await session.ExecuteAsync(dashboard.Plans[0])).StatusCode));
        Assert.False(await session.QueryAsync(db => db.OutboundMessages.AnyAsync()));
    }

    [DatabaseFact]
    public async Task Penggantian_tanpa_persetujuan_tidak_menampilkan_pemberitahuan()
    {
        await using var session = await Session.CreateAsync(new FakeLlm([.. TagihXDanY, .. TagihXTundaB]));
        await session.CreatePlanAsync();
        await session.AddPoAsync();
        await session.WaitAsync(5);
        await session.FinishRunAsync();

        var dashboard = await session.DashboardAsync();
        Assert.Equal((2, null), (dashboard.Plans.Count, dashboard.ReplacedNotice));
    }

    [DatabaseFact]
    public async Task Setelah_rencana_dijalankan_agen_hanya_jalan_jika_target_menjadi_kurang()
    {
        await using var session = await Session.CreateAsync(new FakeLlm(TagihXTundaB));
        var plan = await session.CreatePlanAsync();
        foreach (var action in plan.Actions) await session.ApproveAsync(action);
        Assert.Null((await session.ExecuteAsync(plan)).Error);

        await session.PayInvoiceAsync(7_000_000m);
        await session.WaitAsync(5);
        Assert.Single(await session.RunsAsync());

        await session.AddPoAsync(2_000_000m);
        await session.WaitAsync(5);
        Assert.Equal(AgentRunTrigger.DataChanged, (await session.RunsAsync())[^1].Trigger);
        Assert.Equal(2, (await session.RunsAsync()).Count);
    }

    // ---- Pemilik sedang memutuskan

    [DatabaseFact]
    public async Task Agen_menunggu_selama_pemilik_memutuskan_aturan_setelah_menolak()
    {
        await using var session = await Session.CreateAsync(new FakeLlm([.. TagihXDanY,
            Call("usulkan_aturan", new { jenis = "NO_COLLECT", berlaku_sampai = "2027-01-31" }), .. TagihXTundaB]));
        var plan = await session.CreatePlanAsync();
        var tokoY = plan.Actions.Single(a => a.TargetName == "Toko Y");
        Assert.Null((await session.UseAsync<AgentService, ServiceResult<RuleProposalResponse>>(s => s.RejectAsync(tokoY.Id, "pelanggan lama", default))).Error);
        var calls = session.LlmCalls;

        await session.AddInvoiceAsync();
        await session.WaitAsync(5);
        await session.WaitAsync(60);

        Assert.DoesNotContain(await session.RunsAsync(), r => r.Trigger == AgentRunTrigger.DataChanged);
        Assert.Equal(calls, session.LlmCalls);
        Assert.False((await session.DashboardAsync()).IsRecheckPending);

        // Setelah pemilik memutuskan dan rencana baru jadi, perubahan berikutnya diperiksa lagi.
        Assert.Null((await session.UseAsync<AgentService, ServiceResult<AgentRunStartedResponse>>(s => s.ConfirmRuleAsync(tokoY.Id,
            new() { RuleType = OwnerRuleType.NoCollect, ValidUntil = new(2027, 1, 31), Reason = "pelanggan lama" }, default))).Error);
        Assert.Equal(AgentRunStatus.Completed, (await session.FinishRunAsync()).Status);
        await session.AddPoAsync(2_000_000m);
        await session.WaitAsync(5);
        Assert.Equal(AgentRunTrigger.DataChanged, (await session.RunsAsync())[^1].Trigger);
    }

    [DatabaseFact]
    public async Task Keputusan_pemilik_dianggap_selesai_walaupun_run_sesudahnya_gagal()
    {
        await using var session = await Session.CreateAsync(new FakeLlm([.. TagihXDanY,
            Call("usulkan_aturan", new { jenis = "NO_COLLECT", berlaku_sampai = "2027-01-31" }), Fail("Gemini menolak permintaan (503).")]));
        var plan = await session.CreatePlanAsync();
        await session.UseAsync<AgentService, ServiceResult<RuleProposalResponse>>(s => s.RejectAsync(plan.Actions[0].Id, "jangan", default));
        await session.UseAsync<AgentService, ServiceResult<AgentRunStartedResponse>>(s => s.StartAsync(AgentRunTrigger.Manual, default));
        Assert.Equal(AgentRunStatus.Failed, (await session.FinishRunAsync()).Status);

        await session.AddInvoiceAsync();
        await session.WaitAsync(5);

        Assert.Equal(AgentRunTrigger.DataChanged, (await session.RunsAsync())[^1].Trigger);
    }

    // ---- Agen sedang berjalan, dan tidak berulang tanpa henti

    [DatabaseTheory]
    [InlineData(1_000_000, 2)]
    [InlineData(null, 1)]
    public async Task Perubahan_saat_agen_berjalan_diperiksa_sekali_setelah_selesai(int? newPo, int expectedRuns)
    {
        await using var session = await Session.CreateAsync(new FakeLlm([.. TagihXDanY, .. TagihXTundaB]));
        await session.UseAsync<AgentService, ServiceResult<AgentRunStartedResponse>>(s => s.StartAsync(AgentRunTrigger.Manual, default));
        if (newPo is not null)
        {
            // Agen menyusun rencana dari data lama, lalu PO baru masuk tepat setelah rencananya tersimpan.
            await session.FinishRunAsync();
            await session.QueryAsync(db => db.AgentRuns.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, AgentRunStatus.Running)));
            await session.AddPoAsync(newPo.Value);
        }
        else await session.AddInvoiceAsync();

        await session.WaitAsync(5);
        await session.WaitAsync(5);
        Assert.Single(await session.RunsAsync());
        Assert.True((await session.DashboardAsync()).IsRecheckPending);

        if (newPo is null) await session.FinishRunAsync();
        else await session.QueryAsync(db => db.AgentRuns.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, AgentRunStatus.Completed)));
        await session.WaitAsync(5);
        if (newPo is not null) Assert.Equal(AgentRunStatus.Completed, (await session.FinishRunAsync()).Status);
        for (var i = 0; i < 5; i++) await session.WaitAsync(60);

        Assert.Equal(expectedRuns, (await session.RunsAsync()).Count);
        Assert.False((await session.DashboardAsync()).IsRecheckPending);
    }

    [DatabaseFact]
    public async Task Run_otomatis_yang_gagal_tidak_diulang_sendiri()
    {
        await using var session = await Session.CreateAsync(new FakeLlm(Fail("Gemini menolak permintaan (503).")));
        await session.AddPoAsync();
        await session.WaitAsync(5);
        Assert.Equal(AgentRunStatus.Failed, (await session.FinishRunAsync()).Status);

        for (var i = 0; i < 5; i++) await session.WaitAsync(60);

        Assert.Single(await session.RunsAsync());
        Assert.Equal(1, session.LlmCalls);
    }

    // ---- Batas pemakaian

    [DatabaseTheory]
    [InlineData(1, int.MaxValue, "1 kali jalan agen")]
    [InlineData(int.MaxValue, 0, "hari ini sudah habis")]
    public async Task Batas_yang_habis_menampilkan_peringatan_kas_tanpa_memanggil_llm(int perSession, int perDay, string reason)
    {
        await using var session = await Session.CreateAsync(limits: TestDatabase.Limits(perSession, perDay));
        if (perDay > 0) await session.CreatePlanAsync();
        var (runs, calls) = ((await session.RunsAsync()).Count, session.LlmCalls);

        await session.AddPoAsync(2_000_000m);
        await session.WaitAsync(5);
        await session.WaitAsync(60);

        Assert.Equal((runs, calls), ((await session.RunsAsync()).Count, session.LlmCalls));
        var dashboard = await session.DashboardAsync();
        Assert.False(dashboard.IsRecheckPending);
        // Rencana yang diajukan masih dihitung, jadi kekurangannya hanya sebesar PO baru.
        Assert.StartsWith($"Kas pada 25 Jan 2027 kurang Rp{(perDay > 0 ? 2 : 14)}.000.000. Agen tidak bisa memeriksa ulang.", dashboard.LimitWarning);
        Assert.Contains(reason, dashboard.LimitWarning);
    }

    [DatabaseFact]
    public async Task Peringatan_batas_tidak_muncul_jika_rencananya_masih_cukup()
    {
        await using var session = await Session.CreateAsync(limits: TestDatabase.Limits(runsPerSession: 1));
        await session.CreatePlanAsync();

        Assert.Null((await session.DashboardAsync()).LimitWarning);
    }

    // ---- Kendali pemilik dan pemisahan usaha

    [DatabaseFact]
    public async Task Agen_otomatis_hanya_mengusulkan_dan_tidak_mengubah_data()
    {
        await using var session = await Session.CreateAsync();
        await session.AddInvoiceAsync();
        var before = await SnapshotAsync();
        await session.WaitAsync(5);
        Assert.Equal(AgentRunStatus.Completed, (await session.FinishRunAsync()).Status);

        Assert.Equal(before, await SnapshotAsync());
        var plan = Assert.Single((await session.DashboardAsync()).Plans);
        Assert.Equal(PlanStatus.Proposed, plan.Status);
        Assert.All(plan.Actions, a => Assert.Equal(PlanActionStatus.Pending, a.Status));
        Assert.Contains("belum Anda setujui", (await session.ExecuteAsync(plan)).Error);
        Assert.False(await session.QueryAsync(async db => await db.Approvals.AnyAsync() || await db.OutboundMessages.AnyAsync()));

        Task<string> SnapshotAsync() => session.QueryAsync(async db => string.Join('|',
            (await db.Invoices.OrderBy(i => i.Id).ToListAsync()).Select(i => $"{i.PaidAmount} {i.Status} {i.PromisedDate}")
                .Concat((await db.PurchaseOrders.OrderBy(p => p.Id).ToListAsync()).Select(p => $"{p.PayDate} {p.Status}"))
                .Append($"{await db.CashEntries.CountAsync()}")));
    }

    [DatabaseFact]
    public async Task Perubahan_di_satu_usaha_tidak_menjalankan_agen_usaha_lain()
    {
        await using var session = await Session.CreateAsync();
        var other = await TestDatabase.CreateBusinessAsync();
        await session.AddPoAsync();
        await session.WaitAsync(5);

        Assert.Equal(session.Business, Assert.Single(await session.RunsAsync()).BusinessId);
        await using var db = TestDatabase.Create(other);
        Assert.False(await db.AgentRuns.AnyAsync());
    }
}
