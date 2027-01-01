using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KaZ.Api.Repositories;

public class PaymentRepository(AppDbContext db)
{
    public Task<IDbContextTransaction> BeginAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(cancellationToken);

    public Task LockProposedPlansAsync(CancellationToken cancellationToken) => db.LockProposedPlansAsync(cancellationToken);

    /// <summary>
    /// Menambah yang sudah dibayar jika sisanya masih sama dengan yang dilihat pemilik. Perubahannya mengunci baris,
    /// jadi klik kedua menunggu lalu tidak cocok lagi. False jika invoice tidak ada, sudah lunas, atau sisanya berubah.
    /// </summary>
    public async Task<bool> TryPayInvoiceAsync(Guid id, decimal amount, decimal remaining, CancellationToken cancellationToken)
    {
        var status = amount == remaining ? InvoiceStatus.Paid : InvoiceStatus.Open;
        return await db.Invoices.Where(i => i.Id == id && i.Status == InvoiceStatus.Open && i.Amount - i.PaidAmount == remaining)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.PaidAmount, i => i.PaidAmount + amount).SetProperty(i => i.Status, status), cancellationToken) == 1;
    }

    /// <inheritdoc cref="TryPayInvoiceAsync"/>
    public async Task<bool> TryPayPurchaseOrderAsync(Guid id, decimal amount, decimal remaining, CancellationToken cancellationToken)
    {
        var status = amount == remaining ? PurchaseOrderStatus.Paid : PurchaseOrderStatus.Open;
        return await db.PurchaseOrders.Where(p => p.Id == id && p.Status == PurchaseOrderStatus.Open && p.Amount - p.PaidAmount == remaining)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.PaidAmount, p => p.PaidAmount + amount).SetProperty(p => p.Status, status), cancellationToken) == 1;
    }

    /// <summary>Null jika tidak ada di usaha ini.</summary>
    public Task<bool?> IsInvoicePaidAsync(Guid id, CancellationToken cancellationToken) =>
        db.Invoices.Where(i => i.Id == id).Select(i => (bool?)(i.Status == InvoiceStatus.Paid)).SingleOrDefaultAsync(cancellationToken);

    /// <inheritdoc cref="IsInvoicePaidAsync"/>
    public Task<bool?> IsPurchaseOrderPaidAsync(Guid id, CancellationToken cancellationToken) =>
        db.PurchaseOrders.Where(p => p.Id == id).Select(p => (bool?)(p.Status == PurchaseOrderStatus.Paid)).SingleOrDefaultAsync(cancellationToken);

    public Task<int> CountRealCashAsync(CancellationToken cancellationToken) => db.CashEntries.CountAsync(e => !e.IsForecast, cancellationToken);

    public void Add(CashEntry entry) => db.CashEntries.Add(entry);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

public static class PlanLock
{
    /// <summary>
    /// Mengunci rencana yang menunggu keputusan, dengan urutan yang sama seperti eksekutor.
    /// Tanpa ini, pesan bisa masuk kotak uji tepat saat tagihannya dicatat lunas atau jadwal PO-nya berubah.
    /// </summary>
    public static Task LockProposedPlansAsync(this AppDbContext db, CancellationToken cancellationToken) =>
        db.Plans.Where(p => p.Status == PlanStatus.Proposed)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, p => p.Status), cancellationToken);
}
