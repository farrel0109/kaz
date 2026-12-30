using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Data;

/// <summary>Skenario acuan di docs/rancangan.md. Semua data fiktif, dimulai 10 Januari 2027.</summary>
public static class DemoData
{
    public static readonly Guid LocalBusinessId = new("11111111-1111-1111-1111-111111111111");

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

            new PurchaseOrder { Id = Guid.NewGuid(), BusinessId = businessId, SupplierId = supplierA.Id, Amount = 12_000_000m, PayDate = January(20), StockDaysLeft = 5, IsBestSeller = true },
            new PurchaseOrder { Id = Guid.NewGuid(), BusinessId = businessId, SupplierId = supplierB.Id, Amount = 6_000_000m, PayDate = January(22), StockDaysLeft = 45, IsBestSeller = false },

            // Invoice dan PO sengaja tidak ada di sini, supaya tidak terhitung dua kali.
            Cash(businessId, 10, 20_000_000m, CashDirection.In, "Saldo awal", isForecast: false, CashCertainty.Certain),
            Cash(businessId, 15, 4_000_000m, CashDirection.Out, "Operasional", isForecast: true, CashCertainty.Certain),
            Cash(businessId, 18, 8_000_000m, CashDirection.In, "Pemasukan", isForecast: true, CashCertainty.Uncertain),
            Cash(businessId, 25, 18_000_000m, CashDirection.Out, "Gaji", isForecast: true, CashCertainty.Certain),

            new CashGoal { Id = Guid.NewGuid(), BusinessId = businessId, Description = "Gaji tanggal 25 harus terbayar", TargetDate = January(25), MinimumCash = 0m }
        ];
    }

    /// <summary>Mengisi usaha demo lokal sekali saja. Data yang sudah ada tidak dihapus atau ditimpa.</summary>
    public static async Task<bool> SeedLocalAsync(AppDbContext db)
    {
        // Perintah ini berjalan tanpa token, jadi filter usaha harus dilewati untuk pengecekan.
        if (await db.Businesses.IgnoreQueryFilters().AnyAsync(b => b.Id == LocalBusinessId)) return false;

        db.AddRange(Create(LocalBusinessId));
        await db.SaveChangesAsync();
        return true;
    }

    private static DateOnly January(int day) => new(2027, 1, day);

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
