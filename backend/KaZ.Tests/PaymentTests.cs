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

        var paid = (await PayAsync(business, s => s.PayInvoiceAsync(id, default))).Value!;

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

        var paid = (await PayAsync(business, async s => await s.PayPurchaseOrderAsync(await PoAsync(business, PoA), default))).Value!;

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

        Assert.Equal(TokoX - alreadyPaid, (await PayAsync(business, s => s.PayInvoiceAsync(id, default))).Value!.Amount);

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
            PayAsync(business, s => isInvoice ? s.PayInvoiceAsync(id, default) : s.PayPurchaseOrderAsync(id, default));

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

        Assert.Equal(404, (await PayAsync(other, s => s.PayInvoiceAsync(invoice, default))).StatusCode);
        Assert.Equal(404, (await PayAsync(other, s => s.PayPurchaseOrderAsync(po, default))).StatusCode);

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

        Assert.Null((await PayAsync(business, async s => await s.PayInvoiceAsync(await InvoiceAsync(business, TokoX), default))).Error);

        var updated = await LatestPlanAsync(business);
        // Rencana 2 tetap Rp1.000.000: perkiraan bayar Toko X diganti kas nyata, bukan ditambah.
        Assert.Equal((PlanStatus.Executed, 1_000_000m), (updated.Status, updated.Cash!.AtTarget));

        Assert.Null((await PayAsync(business, async s => await s.PayPurchaseOrderAsync(await PoAsync(business, PoB), default))).Error);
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

        Assert.Null((await PayAsync(business, async s => await s.PayInvoiceAsync(await InvoiceAsync(business, TokoX), default))).Error);

        Assert.Equal(409, (await UseAsync(business, db => Approvals(db).ExecuteAsync(plan.Id, default))).StatusCode);
        Assert.Equal(0, await UseAsync(business, db => db.OutboundMessages.CountAsync()));
    }

    [DatabaseFact]
    public async Task Po_yang_direncanakan_dibayar_separuh_tidak_bisa_dicatat_lunas()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var poA = await PoAsync(business, PoA);
        var plan = await ProposeAsync(business, HalfPoA);
        // Sebelum dijalankan, rencana belum mengikat apa pun.
        Assert.DoesNotContain(await PurchaseOrdersAsync(business), p => p.IsPartialPaymentPlanned);
        await ApproveAllAsync(business, plan);
        Assert.Null((await UseAsync(business, db => Approvals(db).ExecuteAsync(plan.Id, default))).Error);

        var result = await PayAsync(business, s => s.PayPurchaseOrderAsync(poA, default));

        Assert.Equal((409, PaymentService.PartialPaymentPlanned), (result.StatusCode, result.Error));
        Assert.Empty(await ActualAsync(business));
        var rows = await PurchaseOrdersAsync(business);
        Assert.Equal((true, PurchaseOrderStatus.Open), rows.Where(p => p.Id == poA).Select(p => (p.IsPartialPaymentPlanned, p.Status)).Single());
        // PO lain tidak ikut terkunci, dan sesi lain tidak bisa mengetahui PO ini ada.
        Assert.Null((await PayAsync(business, async s => await s.PayPurchaseOrderAsync(await PoAsync(business, PoB), default))).Error);
        Assert.Equal(404, (await PayAsync(await TestDatabase.CreateBusinessAsync(), s => s.PayPurchaseOrderAsync(poA, default))).StatusCode);
    }

    [DatabaseFact]
    public async Task Bayar_penuh_dan_jalankan_bayar_separuh_bersamaan_hanya_satu_yang_berhasil()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var poA = await PoAsync(business, PoA);
        var plan = await ProposeAsync(business, HalfPoA);
        await ApproveAllAsync(business, plan);

        var execute = UseAsync(business, async db => (await Approvals(db).ExecuteAsync(plan.Id, default)).Error);
        var pay = PayAsync(business, s => s.PayPurchaseOrderAsync(poA, default));

        Assert.Single([await execute, (await pay).Error], error => error is null);
    }

    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse> HalfPoA = Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("PARTIAL_PAY_PO", 12, "2027-01-26"));

    private static Task<List<PurchaseOrderResponse>> PurchaseOrdersAsync(Guid business) =>
        UseAsync(business, db => new PurchaseOrderService(new PurchaseOrderRepository(db)).GetAllAsync(default));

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
            submit ?? Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("POSTPONE_PO", 6, "2027-01-27")))).RunAsync(AgentRunTrigger.Manual, default)).Value!.Plan!);
}
