using KaZ.Api.Data;
using KaZ.Api.Models;

namespace KaZ.Tests;

public class DemoDataTests
{
    private static readonly Guid BusinessId = Guid.NewGuid();
    private readonly IReadOnlyList<object> _data = DemoData.Create(BusinessId);

    [Fact]
    public void Tanpa_tindakan_kas_25_januari_minus_12_juta()
    {
        var target = new DateOnly(2027, 1, 25);
        var cash = _data.OfType<CashEntry>().Where(c => c.EntryDate <= target)
            .Sum(c => c.Direction == CashDirection.In ? c.Amount : -c.Amount);
        var purchaseOrders = _data.OfType<PurchaseOrder>().Where(p => p.PayDate <= target).Sum(p => p.Amount);

        Assert.Equal(-12_000_000m, cash - purchaseOrders);
    }

    [Fact]
    public void Pemasukan_8_juta_diperkirakan_lagi_pada_1_februari()
    {
        var income = _data.OfType<CashEntry>().Single(c => c.EntryDate > new DateOnly(2027, 1, 25));

        Assert.Equal((new DateOnly(2027, 2, 1), 8_000_000m, CashDirection.In, true, CashCertainty.Uncertain),
            (income.EntryDate, income.Amount, income.Direction, income.IsForecast, income.Certainty));
    }

    [Fact]
    public void Invoice_lewat_jatuh_tempo_dan_po_belum_dikirim()
    {
        var invoices = _data.OfType<Invoice>().ToList();
        var purchaseOrders = _data.OfType<PurchaseOrder>().ToList();

        Assert.Equal([7_000_000m, 5_000_000m], invoices.Select(i => i.Amount));
        Assert.All(invoices, i => Assert.True(i.DueDate < new DateOnly(2027, 1, 10)));
        Assert.Equal([12_000_000m, 6_000_000m], purchaseOrders.Select(p => p.Amount));
        Assert.All(purchaseOrders, p => Assert.False(p.IsShipped));
    }

    [Fact]
    public void Semua_data_milik_usaha_yang_diminta()
    {
        Assert.All(_data.OfType<IBusinessOwned>(), d => Assert.Equal(BusinessId, d.BusinessId));
        Assert.Equal(BusinessId, Assert.Single(_data.OfType<Business>()).Id);
    }
}
