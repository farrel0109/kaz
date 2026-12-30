using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KaZ.Api.Repositories;

public class PaymentRepository(AppDbContext db)
{
    public Task<IDbContextTransaction> BeginAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(cancellationToken);

    /// <summary>
    /// Mengunci rencana yang menunggu keputusan, dengan urutan yang sama seperti eksekutor.
    /// Tanpa ini, pesan tagihan bisa masuk kotak uji tepat saat tagihannya dicatat lunas.
    /// </summary>
    public Task LockProposedPlansAsync(CancellationToken cancellationToken) =>
        db.Plans.Where(p => p.Status == PlanStatus.Proposed)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, p => p.Status), cancellationToken);

    /// <summary>Sisa tagihan yang baru dilunasi, atau null jika invoice tidak ada atau sudah lunas.</summary>
    public async Task<decimal?> TryPayInvoiceAsync(Guid id, CancellationToken cancellationToken)
    {
        // Perubahan status mengunci baris, jadi klik kedua menunggu lalu tidak menemukan invoice terbuka lagi.
        var updated = await db.Invoices.Where(i => i.Id == id && i.Status == InvoiceStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvoiceStatus.Paid), cancellationToken);
        if (updated == 0) return null;
        var invoice = await db.Invoices.SingleAsync(i => i.Id == id, cancellationToken);
        var remaining = invoice.Amount - invoice.PaidAmount;
        invoice.PaidAmount = invoice.Amount;
        return remaining;
    }

    /// <summary>Nominal PO yang baru dibayar, atau null jika PO tidak ada atau sudah dibayar.</summary>
    public async Task<decimal?> TryPayPurchaseOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        var updated = await db.PurchaseOrders.Where(p => p.Id == id && p.Status == PurchaseOrderStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PurchaseOrderStatus.Paid), cancellationToken);
        return updated == 0 ? null : await db.PurchaseOrders.Where(p => p.Id == id).Select(p => p.Amount).SingleAsync(cancellationToken);
    }

    /// <summary>Dibaca setelah LockProposedPlansAsync, jadi rencana yang sedang dijalankan sudah selesai lebih dulu.</summary>
    public Task<bool> IsPartialPaymentPlannedAsync(Guid purchaseOrderId, CancellationToken cancellationToken) =>
        db.PlanActions.AnyAsync(a => a.TargetId == purchaseOrderId
            && a.ActionType == PlanActionType.PartialPayPo && a.Status == PlanActionStatus.Executed, cancellationToken);

    public Task<bool> InvoiceExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Invoices.AnyAsync(i => i.Id == id, cancellationToken);

    public Task<bool> PurchaseOrderExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.PurchaseOrders.AnyAsync(p => p.Id == id, cancellationToken);

    public void Add(CashEntry entry) => db.CashEntries.Add(entry);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
