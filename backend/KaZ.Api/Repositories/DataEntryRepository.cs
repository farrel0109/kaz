using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KaZ.Api.Repositories;

public class DataEntryRepository(AppDbContext db)
{
    // Data bawaan setiap usaha tidak ikut dihitung sebagai tambahan.
    private static readonly int BaseRowCount = DemoData.Create(Guid.Empty)
        .Count(row => row is Invoice or PurchaseOrder or CashEntry { IsForecast: true });

    public Task<IDbContextTransaction> BeginAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(cancellationToken);

    /// <summary>Mengunci usaha ini sampai transaksi selesai, supaya penambahan bersamaan dihitung bergantian. Null jika usahanya tidak ada.</summary>
    public async Task<Guid?> LockBusinessAsync(CancellationToken cancellationToken)
    {
        await db.Businesses.ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name), cancellationToken);
        return await db.Businesses.Select(b => (Guid?)b.Id).SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>Invoice, PO, dan perkiraan kas yang ditambahkan pemilik. Kas dari pembayaran bukan perkiraan, jadi tidak memakai jatah.</summary>
    public async Task<int> CountAddedAsync(CancellationToken cancellationToken) =>
        await db.Invoices.CountAsync(cancellationToken)
        + await db.PurchaseOrders.CountAsync(cancellationToken)
        + await db.CashEntries.CountAsync(e => e.IsForecast, cancellationToken)
        - BaseRowCount;

    public Task<bool> CustomerExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Customers.AnyAsync(c => c.Id == id, cancellationToken);

    public Task<bool> SupplierExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Suppliers.AnyAsync(s => s.Id == id, cancellationToken);

    /// <summary>Pelanggan dan supplier diperiksa bersama, karena nama yang sama tidak bisa dibedakan saat disamarkan untuk LLM.</summary>
    public async Task<bool> IsNameUsedAsync(string name, CancellationToken cancellationToken)
    {
        var names = await db.Customers.Select(c => c.Name).Concat(db.Suppliers.Select(s => s.Name)).ToListAsync(cancellationToken);
        return names.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    public void Add(IBusinessOwned row) => db.Add(row);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
