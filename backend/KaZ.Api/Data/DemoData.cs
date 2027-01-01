using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Data;

/// <summary>Skenario acuan di docs/rancangan.md. Semua data fiktif, dimulai 10 Januari 2027.</summary>
public static class DemoData
{
    /// <summary>Membuat satu set data untuk satu usaha, sehingga setiap sesi demo bisa punya salinan sendiri.</summary>
    public static IReadOnlyList<object> Create(Guid businessId)
    {
        var tokoX = new Customer { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Toko X", AvgDaysLate = 3 };
        var tokoY = new Customer { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Toko Y", AvgDaysLate = 10 };
        var supplierA = new Supplier { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Supplier A", AllowsPartialPayment = true };
        var supplierB = new Supplier { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Supplier B", AllowsPartialPayment = false };

        return
        [
            new Business { Id = businessId, Name = "Grosir Demo", IsDemo = true },
            tokoX, tokoY, supplierA, supplierB,

            new Invoice { Id = Guid.NewGuid(), BusinessId = businessId, CustomerId = tokoX.Id, Amount = 7_000_000m, DueDate = January(5) },
            new Invoice { Id = Guid.NewGuid(), BusinessId = businessId, CustomerId = tokoY.Id, Amount = 5_000_000m, DueDate = January(3) },

            new PurchaseOrder { Id = Guid.NewGuid(), BusinessId = businessId, SupplierId = supplierA.Id, Amount = 12_000_000m, PayDate = January(20), StockDaysLeft = 5, StockCountedOn = January(10), IsBestSeller = true },
            new PurchaseOrder { Id = Guid.NewGuid(), BusinessId = businessId, SupplierId = supplierB.Id, Amount = 6_000_000m, PayDate = January(22), StockDaysLeft = 45, StockCountedOn = January(10), IsBestSeller = false },

            // Invoice dan PO sengaja tidak ada di sini, supaya tidak terhitung dua kali.
            Cash(businessId, 10, 20_000_000m, CashDirection.In, "Saldo awal", isForecast: false, CashCertainty.Certain),
            Cash(businessId, 15, 4_000_000m, CashDirection.Out, "Operasional", isForecast: true, CashCertainty.Certain),
            Cash(businessId, 18, 8_000_000m, CashDirection.In, "Pemasukan", isForecast: true, CashCertainty.Uncertain),
            Cash(businessId, 25, 18_000_000m, CashDirection.Out, "Gaji", isForecast: true, CashCertainty.Certain),
            Cash(businessId, 32, 8_000_000m, CashDirection.In, "Pemasukan", isForecast: true, CashCertainty.Uncertain),

            new CashGoal { Id = Guid.NewGuid(), BusinessId = businessId, Description = "Gaji tanggal 25 harus terbayar", TargetDate = January(25), MinimumCash = 0m }
        ];
    }

    /// <summary>Usaha baru untuk satu sesi demo, sehingga pengunjung lain tidak melihat perubahannya.</summary>
    public static async Task<Guid> CreateSessionAsync(AppDbContext db, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var businessId = Guid.NewGuid();
        var rows = Create(businessId);
        rows.OfType<Business>().Single().ExpiresAt = DateTimeOffset.UtcNow + lifetime;
        db.AddRange(rows);
        await db.SaveChangesAsync(cancellationToken);
        return businessId;
    }

    /// <summary>Hari ke-32 adalah 1 Februari.</summary>
    private static DateOnly January(int day) => new DateOnly(2027, 1, 1).AddDays(day - 1);

    private static CashEntry Cash(
        Guid businessId, int day, decimal amount, CashDirection direction, string category, bool isForecast, CashCertainty certainty) =>
        new()
        {
            Id = Guid.NewGuid(),
            BusinessId = businessId,
            EntryDate = January(day),
            Amount = amount,
            Direction = direction,
            Category = category,
            IsForecast = isForecast,
            Certainty = certainty
        };
}
