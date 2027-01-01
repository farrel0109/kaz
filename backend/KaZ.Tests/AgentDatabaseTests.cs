using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Dilewati jika PostgreSQL belum diatur lewat user-secrets. Memakai database kaz_test, bukan kaz.</summary>
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (TestDatabase.ConnectionString is null) Skip = "ConnectionStrings:Default belum diatur di user-secrets.";
    }
}

public sealed class DatabaseTheoryAttribute : TheoryAttribute
{
    public DatabaseTheoryAttribute() => Skip = new DatabaseFactAttribute().Skip;
}

internal static class TestDatabase
{
    public static readonly IConfiguration Configuration =
        new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json")).AddUserSecrets<AppDbContext>(optional: true).AddEnvironmentVariables().Build();

    public static readonly string? ConnectionString = Configuration.GetConnectionString("Default") is { } value
        ? new NpgsqlConnectionStringBuilder(value) { Database = "kaz_test" }.ConnectionString
        : null;

    private static readonly Lazy<Task> Migrated = new(async () =>
    {
        await using var db = Create(null);
        await db.Database.MigrateAsync();
    });

    private sealed record FixedBusiness(Guid? BusinessId) : ICurrentBusiness;

    public static AppDbContext Create(Guid? businessId)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        AppDbContext.Configure(options, ConnectionString!);
        return new AppDbContext(options.Options, new FixedBusiness(businessId));
    }

    /// <summary>Setiap test memakai usaha baru, jadi tidak perlu menghapus data test lain.</summary>
    public static async Task<Guid> CreateBusinessAsync(Action<IReadOnlyList<object>>? change = null)
    {
        await Migrated.Value;
        var businessId = Guid.NewGuid();
        var rows = DemoData.Create(businessId);
        change?.Invoke(rows);
        await using var db = Create(businessId);
        db.AddRange(rows);
        await db.SaveChangesAsync();
        return businessId;
    }

    /// <summary>Usaha nyata dengan data fiktif yang sama seperti demo.</summary>
    public static Task<Guid> CreateRealBusinessAsync(
        BusinessTimeZone zone = BusinessTimeZone.WIB, Action<IReadOnlyList<object>>? change = null) => CreateBusinessAsync(rows =>
    {
        var business = rows.OfType<Business>().Single();
        (business.IsDemo, business.TimeZone, business.AccessCodeHash) = (false, zone, business.Id.ToString("N"));
        change?.Invoke(rows);
    });

    /// <summary>Batas dibuat longgar, karena hitungan harian dipakai bersama oleh semua test.</summary>
    public static DemoOptions Limits(int runsPerSession = int.MaxValue, int runsPerDay = int.MaxValue, int rowsPerSession = int.MaxValue) =>
        new() { RunsPerSession = runsPerSession, RunsPerDay = runsPerDay, RowsPerSession = rowsPerSession, RecheckDelay = TimeSpan.FromSeconds(5) };

    public static BusinessOptions RealLimits(
        int runsPerDay = int.MaxValue, int sharedRunsPerDay = int.MaxValue, int rows = int.MaxValue, bool isCreationOpen = true) => new()
    {
        RunsPerDay = runsPerDay, SharedRunsPerDay = sharedRunsPerDay, RowsPerBusiness = rows, IsCreationOpen = isCreationOpen,
        FailedLoginsPerIp = 30, FailedLoginsWindow = TimeSpan.FromMinutes(15),
        MorningCheckAt = TimeSpan.FromHours(6), MorningCheckInterval = TimeSpan.FromMinutes(1), MorningCheckOpenedWithin = TimeSpan.FromDays(7)
    };

    public static AgentService Service(
        AppDbContext db, ILlmClient llm, DemoOptions? limits = null, BusinessOptions? real = null, TimeProvider? clock = null) => new(
        new AgentRepository(db, new CashDataRepository(db, clock ?? TimeProvider.System)), new AgentRunner(llm), new RuleProposer(llm), new AgentJobQueue(),
        Options.Create(limits ?? Limits()), Options.Create(real ?? RealLimits()), clock ?? TimeProvider.System);

    public static RecheckQueue Rechecks(TimeProvider? clock = null, DemoOptions? limits = null) =>
        new(clock ?? TimeProvider.System, Options.Create(limits ?? Limits()));

    public static PaymentService Payments(AppDbContext db, Guid businessId, RecheckQueue? rechecks = null)
    {
        var business = new JobBusiness();
        business.Use(businessId);
        return new PaymentService(new PaymentRepository(db), new CashDataRepository(db, TimeProvider.System), business, rechecks ?? Rechecks());
    }

    /// <summary>Menjalankan run sampai selesai di test, tanpa antrean latar belakang.</summary>
    public static async Task<ServiceResult<FinishedRun>> RunAsync(this AgentService service, AgentRunTrigger trigger, CancellationToken token) =>
        await FinishAsync(service, await service.StartAsync(trigger, token));

    public static async Task<ServiceResult<FinishedRun>> ConfirmAndRunAsync(this AgentService service, Guid actionId, ConfirmRuleRequest request) =>
        await FinishAsync(service, await service.ConfirmRuleAsync(actionId, request, default));

    private static async Task<ServiceResult<FinishedRun>> FinishAsync(AgentService service, ServiceResult<AgentRunStartedResponse> started)
    {
        if (started.Value is not { RunId: var runId }) return new(null, started.Error, started.StatusCode);
        await service.ExecuteAsync(runId, default);
        var run = (await service.GetRunAsync(runId, default))!;
        var plan = run.Status is AgentRunStatus.Completed or AgentRunStatus.Infeasible ? (await service.GetPlansAsync(default))[0] : null;
        return new(new FinishedRun(runId, run.Status, run.Message ?? plan?.Explanation ?? "", run.CanRetry, plan));
    }
}

internal sealed record FinishedRun(Guid RunId, AgentRunStatus Status, string Message, bool CanRetry, PlanResponse? Plan);

public class AgentDatabaseTests
{
    private static readonly DateOnly Jan31 = new(2027, 1, 31);

    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse>[] PlanWithBothShops =
    [
        Call("cari_piutang"),
        Submit(("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23"))
    ];

    private static async Task<T> WithServiceAsync<T>(Guid businessId, FakeLlm llm, Func<AgentService, Task<T>> action)
    {
        await using var db = TestDatabase.Create(businessId);
        return await action(TestDatabase.Service(db, llm));
    }

    [DatabaseFact]
    public async Task Menolak_toko_y_menghasilkan_versi_baru_tanpa_toko_y_yang_lolos()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var first = await WithServiceAsync(business, new FakeLlm(PlanWithBothShops), s => s.RunAsync(AgentRunTrigger.Manual, default));
        var tokoY = first.Value!.Plan!.Actions.Single(a => a.TargetName == "Toko Y");

        var proposal = await WithServiceAsync(business,
            new FakeLlm(Call("usulkan_aturan", new { jenis = "NO_COLLECT", berlaku_sampai = "2027-01-31" })),
            s => s.RejectAsync(tokoY.Id, "pelanggan lama, jangan ditagih dulu", default));
        Assert.Equal(new RuleProposalResponse(OwnerRuleType.NoCollect, Jan31, "pelanggan lama, jangan ditagih dulu", true), proposal.Value);

        // LLM palsu sengaja mencoba Toko Y lagi, dan backend harus menolaknya sebelum menerima rencana baru.
        var second = await WithServiceAsync(business, new FakeLlm(
                [.. PlanWithBothShops, Call("cari_po"),
                 Submit(("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-02-01"))]),
            s => s.ConfirmAndRunAsync(tokoY.Id, new ConfirmRuleRequest
            {
                RuleType = proposal.Value!.RuleType, ValidUntil = proposal.Value.ValidUntil, Reason = proposal.Value.Reason
            }));

        var plan = second.Value!.Plan!;
        Assert.Equal(AgentRunStatus.Completed, second.Value.Status);
        Assert.Equal((2, PlanStatus.Proposed, 1_000_000m), (plan.Version, plan.Status, plan.ProjectedCash));
        Assert.Equal(["Supplier B", "Toko X"], plan.Actions.Select(a => a.TargetName).Order());
        Assert.DoesNotContain("Kas turun", plan.Explanation);
        Assert.Equal((CashStatus.Enough, 1_000_000m, false),
            (plan.Cash!.Status, plan.Cash.LowestAfterTarget, plan.Cash.IsLowestAfterTargetBelowMinimum));
        Assert.Equal(["Bukan barang terlaris.", "Sudah lewat jatuh tempo 5 hari."], plan.Actions.Select(a => a.Reason).Order());
        Assert.All(plan.Actions, a => Assert.Equal((false, null), (a.IsOptional, a.StockWarning)));
        Assert.Equal([null, 45], plan.Actions.Select(a => a.StockDaysLeft).Order());

        var plans = await WithServiceAsync(business, new FakeLlm(), s => s.GetPlansAsync(default));
        Assert.Equal([PlanStatus.Proposed, PlanStatus.Superseded], plans.Select(p => p.Status));
        Assert.Equal(PlanActionStatus.Rejected, plans[1].Actions.Single(a => a.TargetName == "Toko Y").Status);

        var log = await WithServiceAsync(business, new FakeLlm(), s => s.GetRunAsync(second.Value.RunId, default));
        Assert.Equal(["cari_piutang", "ajukan_rencana", "cari_po", "ajukan_rencana"], log!.Steps.Select(s => s.ToolName));
        Assert.Equal(400, log.TotalTokens);
        Assert.All(log.Steps, s => Assert.Equal("llm-palsu", s.Model));
    }

    [DatabaseFact]
    public async Task Po_terlaris_yang_terpaksa_disentuh_membawa_peringatan_stok()
    {
        // Gaji 30 juta: 18 juta dari dua tagihan dan PO B masih kurang, jadi PO A terpaksa ikut.
        var business = await TestDatabase.CreateBusinessAsync(rows =>
            rows.OfType<CashEntry>().Single(e => e.Category == "Gaji").Amount = 30_000_000m);
        var result = await WithServiceAsync(business, new FakeLlm(Call("cari_piutang"), Call("cari_po"), Submit(
                ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23"),
                ("POSTPONE_PO", 6, "2027-02-01"), ("PARTIAL_PAY_PO", 12, "2027-02-01"))),
            s => s.RunAsync(AgentRunTrigger.Manual, default));

        var warnings = result.Value!.Plan!.Actions.ToDictionary(a => (a.TargetName, a.Type), a => a.StockWarning);
        Assert.Equal("Barang terlaris. Sisa stok 5 hari, habis sekitar 15 Jan 2027. PO baru lunas 1 Feb 2027.",
            warnings[("Supplier A", PlanActionType.PartialPayPo)]);
        Assert.Equal(1, warnings.Values.Count(w => w is not null));
    }

    [DatabaseFact]
    public async Task Aksi_yang_ditolak_tidak_diusulkan_lagi_walaupun_aturan_tidak_dikonfirmasi()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var first = await WithServiceAsync(business, new FakeLlm(PlanWithBothShops), s => s.RunAsync(AgentRunTrigger.Manual, default));
        var tokoY = first.Value!.Plan!.Actions.Single(a => a.TargetName == "Toko Y");
        await WithServiceAsync(business, new FakeLlm(Fail("429")), s => s.RejectAsync(tokoY.Id, "jangan", default));

        var second = await WithServiceAsync(business,
            new FakeLlm([.. PlanWithBothShops, Text("selesai")]), s => s.RunAsync(AgentRunTrigger.Manual, default));

        Assert.Null(second.Value!.Plan);
        var log = await WithServiceAsync(business, new FakeLlm(), s => s.GetRunAsync(second.Value.RunId, default));
        Assert.Contains("sudah ditolak pemilik", log!.Steps[1].Output.GetProperty("masalah").GetString());
    }

    [DatabaseTheory]
    [InlineData("2027-02-28", true)]
    [InlineData("2027-01-31", false)]
    public async Task Aturan_berlaku_untuk_target_berikutnya_sampai_habis_sedangkan_penolakan_tidak(string validUntil, bool isForbidden)
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var first = await WithServiceAsync(business, new FakeLlm(PlanWithBothShops), s => s.RunAsync(AgentRunTrigger.Manual, default));
        var tokoY = first.Value!.Plan!.Actions.Single(a => a.TargetName == "Toko Y");
        await WithServiceAsync(business, new FakeLlm(Fail("429")), s => s.RejectAsync(tokoY.Id, "jangan", default));
        await WithServiceAsync(business, new FakeLlm(Text("selesai")), s => s.ConfirmAndRunAsync(tokoY.Id,
            new ConfirmRuleRequest { RuleType = OwnerRuleType.NoCollect, ValidUntil = DateOnly.Parse(validUntil), Reason = "jangan" }));

        await using var db = TestDatabase.Create(business);
        (await db.CashGoals.SingleAsync()).Status = CashGoalStatus.Achieved;
        db.CashGoals.Add(new CashGoal
        {
            Id = Guid.NewGuid(), BusinessId = business, Description = "Target berikutnya", TargetDate = new DateOnly(2027, 2, 25)
        });
        await db.SaveChangesAsync();

        var context = await new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)).GetContextAsync(default);
        var result = PlanPolicy.Evaluate(context!,
            [new() { Type = PlanActionType.CollectInvoice, TargetId = tokoY.TargetId, Date = new DateOnly(2027, 2, 15) }]);

        Assert.Empty(context!.Rejected);
        Assert.Equal(isForbidden, result.Error is not null);
    }

    [DatabaseFact]
    public async Task Usaha_lain_tidak_bisa_melihat_atau_menolak_rencana()
    {
        var owner = await TestDatabase.CreateBusinessAsync();
        var other = await TestDatabase.CreateBusinessAsync();
        var run = await WithServiceAsync(owner, new FakeLlm(PlanWithBothShops), s => s.RunAsync(AgentRunTrigger.Manual, default));
        var action = run.Value!.Plan!.Actions[0];

        Assert.Empty(await WithServiceAsync(other, new FakeLlm(), s => s.GetPlansAsync(default)));
        Assert.Null(await WithServiceAsync(other, new FakeLlm(), s => s.GetRunAsync(run.Value.RunId, default)));
        Assert.Equal(404, (await WithServiceAsync(other, new FakeLlm(), s => s.RejectAsync(action.Id, "x", default))).StatusCode);

        await using var db = TestDatabase.Create(other);
        Assert.Equal(2, await db.Invoices.CountAsync());
        Assert.All(await db.Invoices.ToListAsync(), i => Assert.Equal(other, i.BusinessId));
    }

    [DatabaseFact]
    public async Task Penolakan_tetap_tersimpan_jika_llm_gagal_dan_tidak_bisa_diulang()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var run = await WithServiceAsync(business, new FakeLlm(PlanWithBothShops), s => s.RunAsync(AgentRunTrigger.Manual, default));
        var action = run.Value!.Plan!.Actions[0];

        var first = await WithServiceAsync(business, new FakeLlm(Fail("429")), s => s.RejectAsync(action.Id, "jangan", default));
        var second = await WithServiceAsync(business, new FakeLlm(Fail("429")), s => s.RejectAsync(action.Id, "jangan", default));

        Assert.False(first.Value!.FromLlm);
        Assert.Equal(409, second.StatusCode);
    }

    [DatabaseFact]
    public async Task Aturan_tidak_bisa_dikonfirmasi_untuk_aksi_yang_belum_ditolak()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var run = await WithServiceAsync(business, new FakeLlm(PlanWithBothShops), s => s.RunAsync(AgentRunTrigger.Manual, default));

        var result = await WithServiceAsync(business, new FakeLlm(), s => s.ConfirmRuleAsync(
            run.Value!.Plan!.Actions[0].Id,
            new ConfirmRuleRequest { RuleType = OwnerRuleType.NoCollect, ValidUntil = Jan31, Reason = "x" }, default));

        Assert.Equal(409, result.StatusCode);
    }

    [DatabaseFact]
    public async Task Dua_agen_tidak_bisa_berjalan_bersamaan_untuk_satu_target()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        int? innerStatus = null;
        var llm = new FakeLlm(history =>
        {
            innerStatus = WithServiceAsync(business, new FakeLlm(PlanWithBothShops),
                s => s.RunAsync(AgentRunTrigger.Manual, default)).GetAwaiter().GetResult().StatusCode;
            return Fail("berhenti")(history);
        });

        await WithServiceAsync(business, llm, s => s.RunAsync(AgentRunTrigger.Manual, default));
        var after = await WithServiceAsync(business, new FakeLlm(PlanWithBothShops), s => s.RunAsync(AgentRunTrigger.Manual, default));

        Assert.Equal(409, innerStatus);
        Assert.Equal(AgentRunStatus.Completed, after.Value!.Status);
    }
}
