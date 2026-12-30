using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public class DemoSessionRepository(AppDbContext db)
{
    private const int BatchSize = 50;

    /// <summary>
    /// Hanya menghapus usaha demo yang punya masa berlaku dan sudah lewat. Tokennya berakhir pada waktu yang sama.
    /// Sesi yang agennya masih berjalan dilewati sampai putaran berikutnya.
    /// </summary>
    public async Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            var ids = await db.Businesses.IgnoreQueryFilters()
                .Where(b => b.IsDemo && b.ExpiresAt < now
                    && !db.AgentRuns.IgnoreQueryFilters().Any(r => r.BusinessId == b.Id && r.Status == AgentRunStatus.Running))
                .OrderBy(b => b.ExpiresAt).Select(b => b.Id).Take(BatchSize).ToListAsync(cancellationToken);
            if (ids.Count == 0) return total;

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // Anak lebih dulu, karena semua foreign key memakai Restrict.
            await DeleteAsync<OutboundMessage>();
            await DeleteAsync<Approval>();
            await DeleteAsync<PlanAction>();
            await DeleteAsync<Plan>();
            await DeleteAsync<AgentStep>();
            await DeleteAsync<AgentRun>();
            await DeleteAsync<OwnerRule>();
            await DeleteAsync<InboundMessage>();
            await DeleteAsync<Invoice>();
            await DeleteAsync<PurchaseOrder>();
            await DeleteAsync<CashEntry>();
            await DeleteAsync<CashGoal>();
            await DeleteAsync<Customer>();
            await DeleteAsync<Supplier>();
            total += await db.Businesses.IgnoreQueryFilters().Where(b => ids.Contains(b.Id)).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            Task DeleteAsync<T>() where T : class, IBusinessOwned =>
                db.Set<T>().IgnoreQueryFilters().Where(e => ids.Contains(e.BusinessId)).ExecuteDeleteAsync(cancellationToken);
        }
    }
}
