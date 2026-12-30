using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public class ReplyRepository(AppDbContext db)
{
    public async Task AddAsync(InboundMessage message, CancellationToken cancellationToken)
    {
        db.InboundMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<InboundMessage?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.InboundMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancellationToken);

    /// <summary>Menyimpan janji di invoice. False jika balasan sudah dikonfirmasi atau invoice sudah lunas.</summary>
    public async Task<bool> TryConfirmAsync(InboundMessage message, DateOnly promisedDate, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var confirmed = await db.InboundMessages.Where(m => m.Id == message.Id && m.ConfirmedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ConfirmedAt, DateTimeOffset.UtcNow), cancellationToken);
        if (confirmed == 0) return false;
        var updated = await db.Invoices.Where(i => i.Id == message.InvoiceId && i.Status == InvoiceStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.PromisedDate, promisedDate), cancellationToken);
        if (updated == 0) return false;
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
