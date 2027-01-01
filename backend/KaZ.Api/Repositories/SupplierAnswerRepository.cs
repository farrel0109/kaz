using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KaZ.Api.Repositories;

public class SupplierAnswerRepository(AppDbContext db)
{
    /// <summary>Rencana yang menunggu keputusan dikunci lebih dulu, dengan urutan yang sama seperti eksekutor.</summary>
    public async Task<IDbContextTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockProposedPlansAsync(cancellationToken);
        return transaction;
    }

    public async Task<PurchaseOrder> LockPurchaseOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        await db.PurchaseOrders.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, p => p.Status), cancellationToken);
        return await db.PurchaseOrders.SingleAsync(p => p.Id == id, cancellationToken);
    }

    /// <summary>False jika jawabannya sudah dicatat oleh permintaan lain.</summary>
    public async Task<bool> TryAnswerAsync(Guid actionId, SupplierAnswer answer, DateOnly? agreedDate, CancellationToken cancellationToken) =>
        await db.PlanActions.Where(a => a.Id == actionId && a.Status == PlanActionStatus.Executed && a.SupplierAnswer == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SupplierAnswer, answer).SetProperty(a => a.AgreedDate, agreedDate), cancellationToken) == 1;

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
