using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KaZ.Api.Repositories;

public class DataEntryRepository(AppDbContext db)
{
    // Data bawaan sesi demo tidak ikut dihitung sebagai tambahan. Usaha nyata mulai kosong.
    private static readonly int BaseRowCount = DemoData.Create(Guid.Empty)
        .Count(row => row is Invoice or PurchaseOrder or CashEntry { IsForecast: true });

    public Task<IDbContextTransaction> BeginAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(cancellationToken);

    /// <summary>Mengunci usaha ini sampai transaksi selesai, supaya penambahan bersamaan dihitung bergantian. Null jika usahanya tidak ada.</summary>
    public async Task<Business?> LockBusinessAsync(CancellationToken cancellationToken)
    {
        await db.Businesses.ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name), cancellationToken);
        return await db.Businesses.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
    }

    public Task MarkOpenedAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Businesses.ExecuteUpdateAsync(s => s.SetProperty(b => b.LastOpenedAt, now), cancellationToken);

    /// <summary>
    /// Invoice, PO, dan perkiraan kas yang ditambahkan pemilik. Di demo, kas dari pembayaran tidak memakai jatah.
    /// Di usaha nyata, kas nyata ikut dihitung, karena perkiraan bisa diubah menjadi kas nyata.
    /// </summary>
    public async Task<int> CountAddedAsync(bool isDemo, CancellationToken cancellationToken) =>
        await db.Invoices.CountAsync(cancellationToken)
        + await db.PurchaseOrders.CountAsync(cancellationToken)
        + await db.CashEntries.CountAsync(e => e.IsForecast || !isDemo, cancellationToken)
        - (isDemo ? BaseRowCount : 0);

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

    /// <summary>Perkiraan kas untuk diubah. Null jika tidak ada di usaha ini atau sudah menjadi kas nyata.</summary>
    public Task<CashEntry?> FindForecastAsync(Guid id, CancellationToken cancellationToken) =>
        db.CashEntries.SingleOrDefaultAsync(e => e.Id == id && e.IsForecast, cancellationToken);

    /// <summary>Perkiraan yang tanggalnya sudah lewat dan belum dijawab pemilik.</summary>
    public Task<List<CashEntry>> GetPastForecastsAsync(DateOnly today, CancellationToken cancellationToken) =>
        db.CashEntries.AsNoTracking().Where(e => e.IsForecast && e.EntryDate < today)
            .OrderBy(e => e.EntryDate).ThenBy(e => e.Id).ToListAsync(cancellationToken);

    public Task<CashGoal?> FindActiveGoalAsync(CancellationToken cancellationToken) =>
        db.CashGoals.Where(g => g.Status == CashGoalStatus.Active).OrderBy(g => g.TargetDate).FirstOrDefaultAsync(cancellationToken);

    public Task<CashGoal?> FindLastClosedGoalAsync(CancellationToken cancellationToken) =>
        db.CashGoals.AsNoTracking().Where(g => g.ClosedAt != null).OrderByDescending(g => g.ClosedAt).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Kas nyata sampai akhir hari itu, tanpa perkiraan.</summary>
    public Task<decimal> GetRealCashAsync(DateOnly until, CancellationToken cancellationToken) =>
        db.CashEntries.Where(e => !e.IsForecast && e.EntryDate <= until)
            .SumAsync(e => e.Direction == CashDirection.In ? e.Amount : -e.Amount, cancellationToken);

    /// <summary>
    /// Rencana yang menunggu keputusan dibuat untuk target lama, jadi persetujuannya ikut batal.
    /// Rencana yang baru ditolak dibiarkan, karena pemilik mungkin sedang memilih aturannya.
    /// </summary>
    public Task<int> SupersedeOpenPlansAsync(Guid goalId, CancellationToken cancellationToken) =>
        db.Plans.Where(p => p.GoalId == goalId && (p.Status == PlanStatus.Proposed || p.Status == PlanStatus.Infeasible))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PlanStatus.Superseded), cancellationToken);

    public void Remove(CashEntry entry) => db.Remove(entry);

    public void Add(IBusinessOwned row) => db.Add(row);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
