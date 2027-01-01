using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services;

namespace KaZ.Tests;

public class CashEngineTests
{
    private const decimal Million = 1_000_000m;
    private static readonly DateOnly Jan23 = new(2027, 1, 23);
    private static readonly DateOnly Jan28 = new(2027, 1, 28);
    private static readonly DateOnly Feb1 = new(2027, 2, 1);
    private static readonly DateOnly Feb5 = new(2027, 2, 5);

    private readonly CashData _data;
    private readonly Invoice _tokoX;
    private readonly Invoice _tokoY;
    private readonly PurchaseOrder _poA;
    private readonly PurchaseOrder _poB;

    public CashEngineTests()
    {
        var rows = DemoData.Create(Guid.NewGuid());
        _data = new CashData(
            rows.OfType<CashGoal>().Single(),
            rows.OfType<CashEntry>().ToList(),
            rows.OfType<Invoice>().ToList(),
            rows.OfType<PurchaseOrder>().ToList(),
            rows.OfType<Supplier>().Where(s => s.AllowsPartialPayment).Select(s => s.Id).ToHashSet());
        _tokoX = _data.Invoices.Single(i => i.Amount == 7 * Million);
        _tokoY = _data.Invoices.Single(i => i.Amount == 5 * Million);
        _poA = _data.PurchaseOrders.Single(p => p.Amount == 12 * Million);
        _poB = _data.PurchaseOrders.Single(p => p.Amount == 6 * Million);
    }

    [Theory]
    [InlineData(0, 6, 6)]
    [InlineData(2, 4, 6)]
    [InlineData(6, 0, 6)]
    [InlineData(9, 0, 3)]
    public void Pembayaran_sebagian_menutup_bagian_pertama_lebih_dulu(int paid, int now, int later)
    {
        _poA.PaidAmount = paid * Million;
        Assert.Equal([(_poA.PayDate, (12 - paid) * Million)], CashEngine.ScheduleOf(_poA));
        _poA.RemainderPayDate = Feb1;

        Assert.Equal([.. now == 0 ? [] : new[] { (_poA.PayDate, now * Million) }, (Feb1, later * Million)], CashEngine.ScheduleOf(_poA));
    }

    [Fact]
    public void Sisa_po_yang_dibayar_sebagian_tetap_dihitung_dan_bisa_ditunda()
    {
        _poA.PaidAmount = 2 * Million;
        var without = CashEngine.Simulate(_data, []).Projection!;
        Assert.Equal(-10 * Million, without.AtTarget.Cash);
        var postponed = CashEngine.Simulate(_data, [new() { Type = PlanActionType.PostponePo, TargetId = _poA.Id, Date = Feb1 }]).Projection!;
        // Penundaannya belum disetujui supplier, jadi kas pasti tidak berubah.
        Assert.Equal((0m, without.AtTarget.CertainCash), (postponed.AtTarget.Cash, postponed.AtTarget.CertainCash));
    }

    [Fact]
    public void Jadwal_yang_disepakati_tidak_bisa_diubah_lagi()
    {
        _poA.IsScheduleAgreed = true;

        Assert.Contains("disepakati", CashEngine.Simulate(_data, [new() { Type = PlanActionType.PostponePo, TargetId = _poA.Id, Date = Feb1 }]).Error);
    }

    [Theory]
    [InlineData(0, 45)]
    [InlineData(1, 44)]
    [InlineData(45, 0)]
    [InlineData(60, 0)]
    [InlineData(-3, 45)]
    public void Sisa_stok_berkurang_setiap_hari_sampai_nol(int daysPassed, int expected) =>
        Assert.Equal(expected, _poB.StockDaysLeftOn(new DateOnly(2027, 1, 10).AddDays(daysPassed)));

    [Fact]
    public void Tanpa_tindakan_kas_target_minus_12()
    {
        var result = Project();

        Assert.Equal(-12 * Million, result.AtTarget.Cash);
        Assert.False(result.TargetMet);
        Assert.Equal([CashWarning.TargetBelowMinimum, CashWarning.LowestBelowMinimum], result.Warnings);
    }

    [Fact]
    public void Proyeksi_harian_dari_10_januari_sampai_30_hari_setelah_target()
    {
        var days = Project().Days;

        Assert.Equal(new DateOnly(2027, 1, 10), days[0].Date);
        Assert.Equal(20 * Million, days[0].Cash);
        Assert.Equal(new DateOnly(2027, 2, 24), days[^1].Date);
        Assert.Equal(46, days.Count);
    }

    [Fact]
    public void Rencana_1_toko_x_dan_y_membayar_menyisakan_0_tanpa_cadangan()
    {
        var result = Project(Collect(_tokoX, Jan23), Collect(_tokoY, Jan23));

        Assert.Equal(0, result.AtTarget.Cash);
        Assert.True(result.TargetMet);
        Assert.Contains(CashWarning.NoReserve, result.Warnings);
    }

    [Fact]
    public void Rencana_2_toko_x_membayar_dan_po_b_ditunda()
    {
        var result = Project(Collect(_tokoX, Jan23), Postpone(_poB, Feb1));

        Assert.Equal(1 * Million, result.AtTarget.Cash);
        // Kas 1 Februari: 1 + pemasukan 8 - PO B 6.
        Assert.Equal(3 * Million, result.Days.Single(d => d.Date == Feb1).Cash);
        Assert.Equal(1 * Million, result.Lowest.Cash);
        Assert.Equal([CashWarning.DependsOnUncertainCash], result.Warnings);
    }

    [Fact]
    public void Po_b_dibayar_sebelum_pemasukan_1_februari_membuat_kas_minus_5()
    {
        var result = Project(Collect(_tokoX, Jan23), Postpone(_poB, Jan28));

        Assert.Equal((-5 * Million, Jan28), (result.Lowest.Cash, result.Lowest.Date));
        Assert.Equal([CashWarning.LowestBelowMinimum, CashWarning.DependsOnUncertainCash], result.Warnings);
    }

    [Fact]
    public void Toko_x_mundur_ke_28_januari_dan_po_b_ditunda()
    {
        var result = Project(Collect(_tokoX, Jan28), Postpone(_poB, Feb1));

        Assert.Equal(-6 * Million, result.AtTarget.Cash);
    }

    [Fact]
    public void Rencana_3_ditambah_po_a_dibayar_separuh()
    {
        var result = Project(Collect(_tokoX, Jan28), Postpone(_poB, Feb1), PartialPay(_poA, Feb5));

        Assert.Equal(0, result.AtTarget.Cash);
        // 0 + Toko X 7 + pemasukan 8 - PO B 6 - separuh PO A 6.
        Assert.Equal(3 * Million, result.Days.Single(d => d.Date == Feb5).Cash);
        Assert.Equal(0, result.Lowest.Cash);
        Assert.Contains(CashWarning.NoReserve, result.Warnings);
    }

    [Theory]
    [InlineData(PlanActionType.PostponePo)]
    [InlineData(PlanActionType.PartialPayPo)]
    public void Po_yang_sudah_dikirim_tidak_bisa_diringankan(PlanActionType type)
    {
        _poA.IsShipped = true;

        AssertRejected("sudah dikirim", new ProposedAction { Type = type, TargetId = _poA.Id, Date = Feb1 });
    }

    [Fact]
    public void Kas_pasti_tidak_menghitung_pemasukan_belum_pasti_dan_keringanan()
    {
        // 20 - 4 - 12 - 6 - 18: tanpa pemasukan perkiraan, pembayaran Toko X, dan penundaan PO B.
        var target = Project(Collect(_tokoX, Jan23), Postpone(_poB, Feb1)).AtTarget;

        Assert.Equal(-20 * Million, target.CertainCash);
        Assert.Equal(-20 * Million, target.CertainAndPromisedCash);
    }

    [Fact]
    public void Invoice_dengan_janji_bayar_masuk_kas_dijanjikan()
    {
        _tokoX.PromisedDate = Jan23;

        var target = Project(Collect(_tokoX, Jan23)).AtTarget;

        Assert.Equal(-20 * Million, target.CertainCash);
        Assert.Equal(-13 * Million, target.CertainAndPromisedCash);
    }

    [Fact]
    public void Peringatan_memakai_batas_minimum_pemilik()
    {
        _data.Goal.MinimumCash = 2 * Million;

        var result = Project(Collect(_tokoX, Jan23), Postpone(_poB, Feb1));

        Assert.False(result.TargetMet);
        Assert.Contains(CashWarning.TargetBelowMinimum, result.Warnings);
    }

    [Fact]
    public void Kas_0_setelah_target_juga_diberi_peringatan_tanpa_cadangan()
    {
        _poB.Amount = 1 * Million;

        var result = Project(Collect(_tokoX, Jan23), Postpone(_poB, Jan28));

        Assert.Equal(1 * Million, result.AtTarget.Cash);
        Assert.Equal(0, result.Lowest.Cash);
        Assert.Contains(CashWarning.NoReserve, result.Warnings);
    }

    [Fact]
    public void Aksi_null_ditolak() => AssertRejected("tidak boleh kosong", [null!]);

    [Fact]
    public void Po_terlambat_dibayar_tetap_mengurangi_kas()
    {
        _poA.PayDate = new DateOnly(2027, 1, 5);

        var result = Project();

        Assert.Equal(8 * Million, result.Days[0].Cash);
        Assert.Equal(-12 * Million, result.AtTarget.Cash);
    }

    [Fact]
    public void Tanggal_di_luar_proyeksi_ditolak_supaya_utang_tidak_tersembunyi() =>
        AssertRejected("Tanggal aksi", Postpone(_poB, new DateOnly(2027, 2, 25)));

    [Fact]
    public void Po_tidak_bisa_dimajukan_dengan_aksi_tunda() =>
        AssertRejected("setelah tanggal bayar", Postpone(_poB, new DateOnly(2027, 1, 22)));

    [Fact]
    public void Dua_aksi_untuk_po_yang_sama_ditolak() =>
        AssertRejected("satu aksi", Postpone(_poA, Feb1), PartialPay(_poA, Feb5));

    [Fact]
    public void Bayar_separuh_ditolak_jika_supplier_tidak_menerima() =>
        AssertRejected("tidak menerima", PartialPay(_poB, Feb5));

    [Fact]
    public void Invoice_yang_tidak_ada_ditolak() =>
        AssertRejected("tidak ditemukan", new ProposedAction { Type = PlanActionType.CollectInvoice, TargetId = Guid.NewGuid(), Date = Jan23 });

    private CashProjection Project(params ProposedAction[] actions)
    {
        var result = CashEngine.Simulate(_data, actions);
        Assert.Null(result.Error);
        return result.Projection!;
    }

    private void AssertRejected(string expectedError, params ProposedAction[] actions)
    {
        var result = CashEngine.Simulate(_data, actions);
        Assert.Null(result.Projection);
        Assert.Contains(expectedError, result.Error);
    }

    private static ProposedAction Collect(Invoice invoice, DateOnly date) =>
        new() { Type = PlanActionType.CollectInvoice, TargetId = invoice.Id, Date = date };

    private static ProposedAction Postpone(PurchaseOrder po, DateOnly date) =>
        new() { Type = PlanActionType.PostponePo, TargetId = po.Id, Date = date };

    private static ProposedAction PartialPay(PurchaseOrder po, DateOnly date) =>
        new() { Type = PlanActionType.PartialPayPo, TargetId = po.Id, Date = date };
}
