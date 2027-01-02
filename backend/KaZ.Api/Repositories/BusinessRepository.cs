using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public enum BusinessDeletion
{
    Deleted,
    NotFound,
    WrongName,
    AgentRunning
}

/// <summary>Membuat dan mencari usaha nyata, serta menghapus usaha beserta semua datanya.</summary>
public class BusinessRepository(AppDbContext db)
{
    private const int BatchSize = 50;

    /// <summary>Semua baris disimpan sekaligus atau tidak sama sekali.</summary>
    public Task AddAsync(IEnumerable<object> rows, CancellationToken cancellationToken)
    {
        db.AddRange(rows);
        return db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Dicari tanpa filter usaha, karena pengunjung belum punya token.</summary>
    public Task<Guid?> FindIdByCodeHashAsync(string hash, CancellationToken cancellationToken) =>
        db.Businesses.IgnoreQueryFilters().Where(b => b.AccessCodeHash == hash).Select(b => (Guid?)b.Id).SingleOrDefaultAsync(cancellationToken);

    /// <summary>Usaha nyata yang halamannya dibuka sejak waktu itu, di semua usaha. Hanya dipakai pemeriksaan pagi.</summary>
    public Task<List<Business>> GetOpenedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        db.Businesses.IgnoreQueryFilters().AsNoTracking().Where(b => !b.IsDemo && b.LastOpenedAt >= since).ToListAsync(cancellationToken);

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
            total += await DeleteAsync(ids, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Menghapus usaha nyata milik token ini. Id-nya dibaca lewat filter usaha, bukan dari permintaan, jadi usaha lain tidak bisa ikut terhapus.
    /// </summary>
    /// <param name="name">Nama yang diketik pemilik sebagai konfirmasi.</param>
    public async Task<BusinessDeletion> DeleteOwnAsync(string name, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.Businesses.AsNoTracking().SingleOrDefaultAsync(b => !b.IsDemo, cancellationToken) is not { } business)
            return BusinessDeletion.NotFound;
        if (!string.Equals(business.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) return BusinessDeletion.WrongName;
        // Baris usaha dikunci, jadi agen atau form lain tidak bisa menambah data selama penghapusan.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM businesses WHERE id = {business.Id} FOR UPDATE", cancellationToken);
        if (await db.AgentRuns.AnyAsync(r => r.Status == AgentRunStatus.Running, cancellationToken)) return BusinessDeletion.AgentRunning;
        await DeleteAsync([business.Id], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return BusinessDeletion.Deleted;
    }

    private async Task<int> DeleteAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        // Anak lebih dulu, karena semua foreign key memakai Restrict.
        await DeleteRowsAsync<ChatMessage>();
        await DeleteRowsAsync<OutboundMessage>();
        await DeleteRowsAsync<Approval>();
        await DeleteRowsAsync<PlanAction>();
        await DeleteRowsAsync<Plan>();
        await DeleteRowsAsync<AgentStep>();
        await DeleteRowsAsync<AgentRun>();
        await DeleteRowsAsync<OwnerRule>();
        await DeleteRowsAsync<InboundMessage>();
        await DeleteRowsAsync<Invoice>();
        await DeleteRowsAsync<PurchaseOrder>();
        await DeleteRowsAsync<CashEntry>();
        await DeleteRowsAsync<CashGoal>();
        await DeleteRowsAsync<Customer>();
        await DeleteRowsAsync<Supplier>();
        return await db.Businesses.IgnoreQueryFilters().Where(b => ids.Contains(b.Id)).ExecuteDeleteAsync(cancellationToken);

        Task DeleteRowsAsync<T>() where T : class, IBusinessOwned =>
            db.Set<T>().IgnoreQueryFilters().Where(e => ids.Contains(e.BusinessId)).ExecuteDeleteAsync(cancellationToken);
    }
}
