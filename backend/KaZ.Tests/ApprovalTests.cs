using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Aturan produk 4, 5, dan 6: tidak ada aksi yang berjalan tanpa persetujuan yang masih cocok, dan hanya sekali.</summary>
public class ApprovalTests
{
    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse>[] TagihXTundaB =
    [
        Call("cari_piutang"), Call("cari_po"),
        Submit(("COLLECT_INVOICE", 7, "2027-01-13"), ("POSTPONE_PO", 6, "2027-01-26"))
    ];

    private Guid _business;

    private async Task<PlanResponse> CreatePlanAsync()
    {
        _business = await TestDatabase.CreateBusinessAsync();
        await using var db = TestDatabase.Create(_business);
        return (await TestDatabase.Service(db, new FakeLlm(TagihXTundaB)).RunAsync(AgentRunTrigger.Manual, default)).Value!.Plan!;
    }

    private static ApprovalService Service(AppDbContext db) =>
        new(new ApprovalRepository(db), new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)));

    private async Task<ServiceResult<ApprovalResponse>> ApproveAsync(PlanActionResponse action, string? hash = null, Guid? business = null)
    {
        await using var db = TestDatabase.Create(business ?? _business);
        return await Service(db).ApproveAsync(action.Id, hash ?? action.ContentHash!, default);
    }

    private async Task<ServiceResult<ExecutionResponse>> ExecuteAsync(PlanResponse plan, Guid? business = null)
    {
        await using var db = TestDatabase.Create(business ?? _business);
        return await Service(db).ExecuteAsync(plan.Id, default);
    }

    private async Task ApproveAllAsync(PlanResponse plan)
    {
        foreach (var action in plan.Actions) Assert.Null((await ApproveAsync(action)).Error);
    }

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var db = TestDatabase.Create(_business);
        return await query(db);
    }

    private Task<int> CountMessagesAsync() => QueryAsync(db => db.OutboundMessages.CountAsync());

    private async Task<PlanResponse> ReloadAsync() =>
        (await QueryAsync(db => TestDatabase.Service(db, new FakeLlm()).GetPlansAsync(default)))[0];

    [DatabaseFact]
    public async Task Rencana_tanpa_persetujuan_lengkap_tidak_bisa_dijalankan()
    {
        var plan = await CreatePlanAsync();

        var none = await ExecuteAsync(plan);
        await ApproveAsync(plan.Actions[0]);
        var partial = await ExecuteAsync(plan);

        Assert.Equal((409, 409), (none.StatusCode, partial.StatusCode));
        Assert.Contains("Masih ada 2 aksi", none.Error);
        Assert.Contains("Masih ada 1 aksi", partial.Error);
        Assert.Equal(0, await CountMessagesAsync());
    }

    [DatabaseFact]
    public async Task Status_disetujui_tanpa_catatan_persetujuan_ditolak_eksekutor()
    {
        var plan = await CreatePlanAsync();
        await QueryAsync(db => db.PlanActions.ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, PlanActionStatus.Approved)));

        var result = await ExecuteAsync(plan);

        Assert.Equal(409, result.StatusCode);
        Assert.Equal(0, await CountMessagesAsync());
        Assert.All((await ReloadAsync()).Actions, a => Assert.Equal(PlanActionStatus.Pending, a.Status));
    }

    [DatabaseFact]
    public async Task Rencana_yang_disetujui_berjalan_sekali_walaupun_diminta_bersamaan()
    {
        var plan = await CreatePlanAsync();
        await ApproveAllAsync(plan);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ExecuteAsync(plan)));

        Assert.All(results, r => Assert.Equal(2, r.Value!.MessageCount));
        Assert.Equal(2, await CountMessagesAsync());
        var after = await ReloadAsync();
        Assert.Equal(PlanStatus.Executed, after.Status);
        Assert.All(after.Actions, a => Assert.Equal((PlanActionStatus.Executed, null), (a.Status, a.ContentHash)));
        Assert.Equal(plan.Actions.Select(a => a.Message), after.Actions.Select(a => a.Message));
    }

    [DatabaseFact]
    public async Task Eksekusi_tidak_mengubah_tagihan_po_kas_atau_kepastian_kas()
    {
        var plan = await CreatePlanAsync();
        var before = await SnapshotAsync();
        await ApproveAllAsync(plan);
        await ExecuteAsync(plan);

        Assert.Equal(before, await SnapshotAsync());
        // Supplier belum setuju dan pelanggan belum membayar, jadi hasilnya tetap bergantung pada kas yang belum pasti.
        Assert.Contains((await ReloadAsync()).Cash!.Warnings, w => w.Contains("belum pasti"));

        Task<string> SnapshotAsync() => QueryAsync(async db => string.Join('|',
            (await db.Invoices.OrderBy(i => i.Id).ToListAsync()).Select(i => $"{i.PaidAmount} {i.Status} {i.PromisedDate}")
                .Concat((await db.PurchaseOrders.OrderBy(p => p.Id).ToListAsync()).Select(p => $"{p.PayDate} {p.Status}"))
                .Append($"{await db.CashEntries.CountAsync()}")));
    }

    [DatabaseFact]
    public async Task Pesan_yang_disetujui_menyebut_nominal_dan_tanggal_dari_data()
    {
        var plan = await CreatePlanAsync();

        Assert.Equal(
            ["Halo Supplier B, untuk PO Rp6.000.000 dengan jadwal bayar 22 Jan 2027, apakah pembayarannya bisa diundur ke 26 Jan 2027? Mohon kabari kami. Terima kasih.",
             "Halo Toko X, kami mengingatkan tagihan Rp7.000.000 dengan jatuh tempo 5 Jan 2027. Apakah pembayarannya bisa kami terima paling lambat 13 Jan 2027? Terima kasih."],
            plan.Actions.Select(a => a.Message).Order());
    }

    [DatabaseFact]
    public async Task Persetujuan_batal_jika_isi_aksi_berubah()
    {
        var plan = await CreatePlanAsync();
        await ApproveAllAsync(plan);
        await QueryAsync(db => db.Invoices.Where(i => i.Amount == 7_000_000m)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.PaidAmount, 500_000m)));

        var result = await ExecuteAsync(plan);

        Assert.Contains("Persetujuan 1 aksi batal", result.Error);
        Assert.Equal(0, await CountMessagesAsync());
        var after = await ReloadAsync();
        Assert.Equal(PlanActionStatus.Pending, after.Actions.Single(a => a.TargetName == "Toko X").Status);
        Assert.Equal(PlanActionStatus.Approved, after.Actions.Single(a => a.TargetName == "Supplier B").Status);
        Assert.Equal(PlanStatus.Proposed, after.Status);

        // Isi yang baru harus disetujui lagi, dan persetujuan untuk isi lama ditolak.
        var changed = after.Actions.Single(a => a.TargetName == "Toko X");
        Assert.Equal(409, (await ApproveAsync(changed, plan.Actions.Single(a => a.Id == changed.Id).ContentHash)).StatusCode);
        Assert.Null((await ApproveAsync(changed)).Error);
        Assert.Equal(2, (await ExecuteAsync(plan)).Value!.MessageCount);
    }

    [DatabaseTheory]
    [InlineData("lunas", "batal")]
    [InlineData("dikirim", "sudah dikirim")]
    [InlineData("aturan", "melanggar aturan")]
    [InlineData("target", "tidak lagi mencapai target")]
    public async Task Data_diperiksa_ulang_sebelum_berjalan(string change, string expected)
    {
        var plan = await CreatePlanAsync();
        await ApproveAllAsync(plan);
        await QueryAsync(async db =>
        {
            switch (change)
            {
                case "lunas": (await db.Invoices.SingleAsync(i => i.Amount == 7_000_000m)).Status = InvoiceStatus.Paid; break;
                case "dikirim": (await db.PurchaseOrders.SingleAsync(p => p.Amount == 6_000_000m)).IsShipped = true; break;
                case "target": (await db.CashGoals.SingleAsync()).MinimumCash = 2_000_000m; break;
                default:
                    db.OwnerRules.Add(new OwnerRule
                    {
                        Id = Guid.NewGuid(), BusinessId = _business, RuleType = OwnerRuleType.NoCollect, Reason = "x",
                        CustomerId = (await db.Customers.SingleAsync(c => c.Name == "Toko X")).Id, ValidUntil = new DateOnly(2027, 1, 31)
                    });
                    break;
            }
            return await db.SaveChangesAsync();
        });

        var result = await ExecuteAsync(plan);

        Assert.Equal(409, result.StatusCode);
        Assert.Contains(expected, result.Error);
        Assert.Contains("Tidak ada pesan yang dikirim", result.Error);
        Assert.Equal(0, await CountMessagesAsync());
    }

    [DatabaseFact]
    public async Task Persetujuan_dengan_isi_yang_berbeda_dari_yang_ditampilkan_ditolak()
    {
        var plan = await CreatePlanAsync();

        Assert.Equal(409, (await ApproveAsync(plan.Actions[0], plan.Actions[1].ContentHash)).StatusCode);
        Assert.Null((await ApproveAsync(plan.Actions[0])).Error);
        Assert.Equal(409, (await ApproveAsync(plan.Actions[0])).StatusCode);
        Assert.Equal(1, await QueryAsync(db => db.Approvals.CountAsync()));
    }

    [DatabaseFact]
    public async Task Aksi_yang_sudah_disetujui_masih_bisa_ditolak_sebelum_dijalankan()
    {
        var plan = await CreatePlanAsync();
        await ApproveAllAsync(plan);

        await using (var db = TestDatabase.Create(_business))
            Assert.Null((await TestDatabase.Service(db, new FakeLlm(Fail("429"))).RejectAsync(plan.Actions[0].Id, "berubah pikiran", default)).Error);

        Assert.Equal(409, (await ExecuteAsync(plan)).StatusCode);
        Assert.Equal(409, (await ApproveAsync(plan.Actions[1])).StatusCode);
        Assert.Equal(0, await CountMessagesAsync());
        var decisions = await QueryAsync(db => db.Approvals.OrderBy(a => a.DecidedAt).ToListAsync());
        Assert.Equal((ApprovalDecision.Rejected, "berubah pikiran"), (decisions[^1].Decision, decisions[^1].Reason));
        Assert.Equal(3, decisions.Count);
    }

    [DatabaseFact]
    public async Task Usaha_lain_tidak_bisa_menyetujui_atau_menjalankan()
    {
        var plan = await CreatePlanAsync();
        await ApproveAllAsync(plan);
        var other = await TestDatabase.CreateBusinessAsync();

        Assert.Equal(404, (await ApproveAsync(plan.Actions[0], business: other)).StatusCode);
        Assert.Equal(404, (await ExecuteAsync(plan, other)).StatusCode);
        Assert.Equal(0, await CountMessagesAsync());
        await using var anonymous = TestDatabase.Create(null);
        Assert.Equal(404, (await Service(anonymous).ExecuteAsync(plan.Id, default)).StatusCode);
    }

    [DatabaseFact]
    public async Task Agen_tidak_bisa_membuat_versi_baru_setelah_rencana_dijalankan()
    {
        var plan = await CreatePlanAsync();
        await ApproveAllAsync(plan);

        // Pemilik menjalankan rencana saat agen masih menyusun versi baru.
        await using var db = TestDatabase.Create(_business);
        var during = await TestDatabase.Service(db, new FakeLlm([
            history => { ExecuteAsync(plan).GetAwaiter().GetResult(); return Call("cari_piutang")(history); }, .. TagihXTundaB[1..]]))
            .RunAsync(AgentRunTrigger.Manual, default);
        await using var next = TestDatabase.Create(_business);
        var after = await TestDatabase.Service(next, new FakeLlm(TagihXTundaB)).RunAsync(AgentRunTrigger.Manual, default);

        Assert.Equal((AgentRunStatus.Failed, false), (during.Value!.Status, during.Value.CanRetry));
        Assert.Contains("sudah dijalankan", during.Value.Message);
        Assert.Equal(409, after.StatusCode);
        Assert.Equal((1, PlanStatus.Executed), (await QueryAsync(d => d.Plans.CountAsync()), (await ReloadAsync()).Status));
        Assert.Equal(2, await CountMessagesAsync());
    }
}
