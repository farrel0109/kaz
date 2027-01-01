using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Tombol "Sudah dibayar": uangnya dicatat tepat sekali, dan awal proyeksi tidak bergeser.</summary>
public class PaymentTests
{
    private const decimal TokoX = 7_000_000m, PoA = 12_000_000m, PoB = 6_000_000m;
    private static readonly DateOnly Jan10 = new(2027, 1, 10);

    private static PaymentRequest Full(decimal remaining) => new(remaining, remaining);

    private static async Task<T> UseAsync<T>(Guid business, Func<AppDbContext, Task<T>> work)
    {
        await using var db = TestDatabase.Create(business);
        return await work(db);
    }

    private static Task<ServiceResult<PaymentResponse>> PayAsync(Guid business, Func<PaymentService, Task<ServiceResult<PaymentResponse>>> pay) =>
        UseAsync(business, db => pay(TestDatabase.Payments(db, business)));

    private static Task<Guid> InvoiceAsync(Guid business, decimal amount) =>
        UseAsync(business, db => db.Invoices.Where(i => i.Amount == amount).Select(i => i.Id).SingleAsync());

    private static Task<Guid> PoAsync(Guid business, decimal amount) =>
        UseAsync(business, db => db.PurchaseOrders.Where(p => p.Amount == amount).Select(p => p.Id).SingleAsync());

    private static Task<CashResult> SimulateAsync(Guid business, params ProposedAction[] actions) =>
        UseAsync(business, db => new CashPlanService(new CashDataRepository(db, TimeProvider.System)).SimulateAsync(actions, default));

    private static Task<List<CashEntry>> ActualAsync(Guid business) =>
        UseAsync(business, db => db.CashEntries.Where(e => !e.IsForecast && e.Category != "Saldo awal").ToListAsync());

    [DatabaseFact]
    public async Task Invoice_lunas_masuk_kas_sekali_dan_awal_proyeksi_tidak_bergeser()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var id = await InvoiceAsync(business, TokoX);
        var before = (await SimulateAsync(business)).Projection!;

        var paid = (await PayAsync(business, s => s.PayInvoiceAsync(id, Full(TokoX), default))).Value!;

        Assert.Equal((TokoX, Jan10), (paid.Amount, paid.PaidOn));
        var after = (await SimulateAsync(business)).Projection!;
        Assert.Equal((before.Days[0].Date, before.Days.Count), (after.Days[0].Date, after.Days.Count));
        Assert.Equal((27_000_000m, -5_000_000m), (after.Days[0].Cash, after.AtTarget.Cash));
        Assert.Equal(before.AtTarget.CertainCash + TokoX, after.AtTarget.CertainCash);

        var entry = Assert.Single(await ActualAsync(business));
        Assert.Equal((Jan10, TokoX, CashDirection.In, CashCertainty.Certain), (entry.EntryDate, entry.Amount, entry.Direction, entry.Certainty));
        var invoice = await UseAsync(business, db => db.Invoices.SingleAsync(i => i.Id == id));
        Assert.Equal((InvoiceStatus.Paid, TokoX), (invoice.Status, invoice.PaidAmount));
        // Tagihan yang sudah lunas tidak bisa ditagih, jadi tidak bisa ditambahkan lagi ke kas.
        Assert.Contains("sudah lunas", (await SimulateAsync(business,
            new ProposedAction { Type = PlanActionType.CollectInvoice, TargetId = id, Date = Jan10 })).Error);
    }

    [DatabaseFact]
    public async Task Po_dibayar_pindah_ke_hari_ini_tanpa_mengubah_kas_target()
    {
        var business = await TestDatabase.CreateBusinessAsync();

        var paid = (await PayAsync(business, async s => await s.PayPurchaseOrderAsync(await PoAsync(business, PoA), Full(PoA), default))).Value!;

        Assert.Equal((PoA, Jan10), (paid.Amount, paid.PaidOn));
        var after = (await SimulateAsync(business)).Projection!;
        Assert.Equal((Jan10, 8_000_000m, -12_000_000m), (after.Days[0].Date, after.Days[0].Cash, after.AtTarget.Cash));
        Assert.Equal(CashDirection.Out, Assert.Single(await ActualAsync(business)).Direction);
    }

    [DatabaseTheory]
    [InlineData(2_500_000, 1)]
    [InlineData(7_000_000, 0)]
    public async Task Hanya_sisa_tagihan_yang_dicatat(int alreadyPaid, int expectedEntries)
    {
        var business = await TestDatabase.CreateBusinessAsync(rows => rows.OfType<Invoice>().Single(i => i.Amount == TokoX).PaidAmount = alreadyPaid);
        var id = await InvoiceAsync(business, TokoX);

        Assert.Equal(TokoX - alreadyPaid, (await PayAsync(business, s => s.PayInvoiceAsync(id, Full(TokoX - alreadyPaid), default))).Value!.Amount);

        var entries = await ActualAsync(business);
        Assert.Equal(expectedEntries, entries.Count);
        Assert.Equal(TokoX - alreadyPaid, entries.Sum(e => e.Amount));
    }

    [DatabaseTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Klik_bersamaan_hanya_mencatat_sekali(bool isInvoice)
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var id = isInvoice ? await InvoiceAsync(business, TokoX) : await PoAsync(business, PoA);
        Task<ServiceResult<PaymentResponse>> Click() =>
            PayAsync(business, s => isInvoice ? s.PayInvoiceAsync(id, Full(TokoX), default) : s.PayPurchaseOrderAsync(id, Full(PoA), default));

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Click()));

        Assert.Single(results, r => r.Error is null);
        Assert.All(results.Where(r => r.Error is not null), r => Assert.Equal(409, r.StatusCode));
        Assert.Equal(409, (await Click()).StatusCode);
        Assert.Single(await ActualAsync(business));
    }

    [DatabaseFact]
    public async Task Sesi_lain_tidak_bisa_mencatat_pembayaran()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var other = await TestDatabase.CreateBusinessAsync();
        var invoice = await InvoiceAsync(business, TokoX);
        var po = await PoAsync(business, PoA);

        Assert.Equal(404, (await PayAsync(other, s => s.PayInvoiceAsync(invoice, Full(TokoX), default))).StatusCode);
        Assert.Equal(404, (await PayAsync(other, s => s.PayPurchaseOrderAsync(po, Full(PoA), default))).StatusCode);

        Assert.Empty(await ActualAsync(other));
        Assert.Empty(await ActualAsync(business));
        Assert.Equal(InvoiceStatus.Open, await UseAsync(business, db => db.Invoices.Where(i => i.Id == invoice).Select(i => i.Status).SingleAsync()));
    }

    [DatabaseFact]
    public async Task Pembayaran_setelah_rencana_dijalankan_tidak_terhitung_dua_kali()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var plan = await ProposeAsync(business);
        await UseAsync(business, async db =>
        {
            var approvals = Approvals(db);
            foreach (var action in plan.Actions) Assert.Null((await approvals.ApproveAsync(action.Id, action.ContentHash!, default)).Error);
            Assert.Null((await approvals.ExecuteAsync(plan.Id, default)).Error);
            return true;
        });

        Assert.Null((await PayAsync(business, async s => await s.PayInvoiceAsync(await InvoiceAsync(business, TokoX), Full(TokoX), default))).Error);

        var updated = await LatestPlanAsync(business);
        // Rencana 2 tetap Rp1.000.000: perkiraan bayar Toko X diganti kas nyata, bukan ditambah.
        Assert.Equal((PlanStatus.Executed, 1_000_000m), (updated.Status, updated.Cash!.AtTarget));

        Assert.Null((await PayAsync(business, async s => await s.PayPurchaseOrderAsync(await PoAsync(business, PoB), Full(PoB), default))).Error);
        // PO B ternyata dibayar sekarang, jadi penundaannya batal dan target meleset.
        Assert.Equal(-5_000_000m, (await LatestPlanAsync(business)).Cash!.AtTarget);
    }

    [DatabaseFact]
    public async Task Rencana_dengan_tagihan_yang_baru_lunas_tidak_bisa_dijalankan()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var plan = await ProposeAsync(business);
        await UseAsync(business, async db =>
        {
            foreach (var action in plan.Actions) Assert.Null((await Approvals(db).ApproveAsync(action.Id, action.ContentHash!, default)).Error);
            return true;
        });

        Assert.Null((await PayAsync(business, async s => await s.PayInvoiceAsync(await InvoiceAsync(business, TokoX), Full(TokoX), default))).Error);

        Assert.Equal(409, (await UseAsync(business, db => Approvals(db).ExecuteAsync(plan.Id, default))).StatusCode);
        Assert.Equal(0, await UseAsync(business, db => db.OutboundMessages.CountAsync()));
    }

    [DatabaseFact]
    public async Task Po_yang_direncanakan_dibayar_separuh_bisa_dibayar_bertahap_sampai_lunas()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var poA = await PoAsync(business, PoA);
        var plan = await ProposeAsync(business, HalfPoA);
        await ApproveAllAsync(business, plan);
        Assert.Null((await UseAsync(business, db => Approvals(db).ExecuteAsync(plan.Id, default))).Error);
        Assert.Equal(1_000_000m, (await LatestPlanAsync(business)).Cash!.AtTarget);

        var first = (await PayAsync(business, s => s.PayPurchaseOrderAsync(poA, new(6_000_000m, PoA), default))).Value!;

        Assert.Equal((6_000_000m, 6_000_000m), (first.Amount, first.RemainingAmount));
        // Separuh yang dibayar menutup bagian pertama. Sisanya tetap mundur, bukan dibagi dua lagi.
        var half = await LatestPlanAsync(business);
        Assert.Equal((1_000_000m, 6_000_000m), (half.Cash!.AtTarget, half.Actions.Single(a => a.TargetId == poA).CashImpact));
        Assert.Null((await PayAsync(business, s => s.PayPurchaseOrderAsync(poA, Full(6_000_000m), default))).Error);

        Assert.Equal([6_000_000m, 6_000_000m], (await ActualAsync(business)).Select(e => e.Amount));
        Assert.Equal((PurchaseOrderStatus.Paid, PoA, 0m),
            (await PurchaseOrdersAsync(business)).Where(p => p.Id == poA).Select(p => (p.Status, p.PaidAmount, p.RemainingAmount)).Single());
        Assert.Equal(-5_000_000m, (await LatestPlanAsync(business)).Cash!.AtTarget);
    }

    [DatabaseFact]
    public async Task Bayar_penuh_dan_jalankan_bayar_separuh_bersamaan_tidak_mengirim_pesan_untuk_po_lunas()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var poA = await PoAsync(business, PoA);
        var plan = await ProposeAsync(business, HalfPoA);
        await ApproveAllAsync(business, plan);

        var execute = UseAsync(business, async db => (await Approvals(db).ExecuteAsync(plan.Id, default)).Error);
        var pay = PayAsync(business, s => s.PayPurchaseOrderAsync(poA, Full(PoA), default));

        Assert.Null((await pay).Error);
        // Jika pembayaran lebih dulu, eksekusinya ditolak. Jika pesannya lebih dulu, pembayarannya tetap sah.
        Assert.Equal(await execute is null ? 2 : 0, await UseAsync(business, db => db.OutboundMessages.CountAsync()));
        Assert.Equal(PoA, Assert.Single(await ActualAsync(business)).Amount);
    }

    [DatabaseFact]
    public async Task Invoice_dibayar_sebagian_menambah_kas_nyata_dan_sisanya_tetap_ditagih()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var id = await InvoiceAsync(business, TokoX);
        var collect = new ProposedAction { Type = PlanActionType.CollectInvoice, TargetId = id, Date = new(2027, 1, 24) };
        var before = (await SimulateAsync(business, collect)).Projection!;

        var paid = (await PayAsync(business, s => s.PayInvoiceAsync(id, new(2_500_000m, TokoX), default))).Value!;

        Assert.Equal((2_500_000m, 4_500_000m), (paid.Amount, paid.RemainingAmount));
        var after = (await SimulateAsync(business, collect)).Projection!;
        Assert.Equal(before.Days[0].Cash + 2_500_000m, after.Days[0].Cash);
        Assert.Equal(before.AtTarget.Cash, after.AtTarget.Cash);
        Assert.Equal(before.AtTarget.CertainCash + 2_500_000m, after.AtTarget.CertainCash);
        var invoice = await UseAsync(business, db => db.Invoices.SingleAsync(i => i.Id == id));
        Assert.Equal((InvoiceStatus.Open, 2_500_000m), (invoice.Status, invoice.PaidAmount));
        Assert.Equal("Pembayaran sebagian piutang", Assert.Single(await ActualAsync(business)).Category);
    }

    [DatabaseTheory]
    [InlineData(0, 7_000_000, 400)]
    [InlineData(-1, 7_000_000, 400)]
    [InlineData(1.5, 7_000_000, 400)]
    [InlineData(7_000_001, 7_000_000, 400)]
    [InlineData(1_000_000, 6_000_000, 409)]
    [InlineData(9_000_000, 9_000_000, 409)]
    public async Task Pembayaran_yang_tidak_cocok_ditolak_tanpa_mengubah_kas(double amount, double remaining, int status)
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var id = await InvoiceAsync(business, TokoX);

        Assert.Equal(status, (await PayAsync(business, s => s.PayInvoiceAsync(id, new((decimal)amount, (decimal)remaining), default))).StatusCode);

        Assert.Empty(await ActualAsync(business));
        Assert.Equal(0m, await UseAsync(business, db => db.Invoices.Where(i => i.Id == id).Select(i => i.PaidAmount).SingleAsync()));
    }

    [DatabaseTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Klik_bersamaan_untuk_bayar_sebagian_hanya_mencatat_sekali(bool isInvoice)
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var id = isInvoice ? await InvoiceAsync(business, TokoX) : await PoAsync(business, PoA);
        var request = new PaymentRequest(1_000_000m, isInvoice ? TokoX : PoA);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            PayAsync(business, s => isInvoice ? s.PayInvoiceAsync(id, request, default) : s.PayPurchaseOrderAsync(id, request, default))));

        Assert.Single(results, r => r.Error is null);
        Assert.All(results.Where(r => r.Error is not null), r => Assert.Equal(409, r.StatusCode));
        Assert.Equal(1_000_000m, Assert.Single(await ActualAsync(business)).Amount);
    }

    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse> HalfPoA = Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("PARTIAL_PAY_PO", 12, "2027-02-01"));

    private static Task<List<PurchaseOrderResponse>> PurchaseOrdersAsync(Guid business) =>
        UseAsync(business, db => new PurchaseOrderService(new PurchaseOrderRepository(db), new CashDataRepository(db, TimeProvider.System)).GetAllAsync(default));

    private static Task<bool> ApproveAllAsync(Guid business, PlanResponse plan) => UseAsync(business, async db =>
    {
        foreach (var action in plan.Actions) Assert.Null((await Approvals(db).ApproveAsync(action.Id, action.ContentHash!, default)).Error);
        return true;
    });

    private static ApprovalService Approvals(AppDbContext db) => new(new ApprovalRepository(db), new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)));

    private static Task<PlanResponse> LatestPlanAsync(Guid business) =>
        UseAsync(business, async db => (await TestDatabase.Service(db, new FakeLlm()).GetPlansAsync(default))[0]);

    private static Task<PlanResponse> ProposeAsync(Guid business, Func<IReadOnlyList<LlmMessage>, LlmResponse>? submit = null) => UseAsync(business, async db =>
        (await TestDatabase.Service(db, new FakeLlm(
            Call("cari_piutang"), Call("cari_po"),
            submit ?? Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("POSTPONE_PO", 6, "2027-02-01")))).RunAsync(AgentRunTrigger.Manual, default)).Value!.Plan!);
}
