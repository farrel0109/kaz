using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KaZ.Api.Repositories;

public class ApprovalRepository(AppDbContext db)
{
    public Task<IDbContextTransaction> BeginAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(cancellationToken);

    public Task<Plan?> FindPlanAsync(Guid planId, CancellationToken cancellationToken) =>
        db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId, cancellationToken);

    /// <summary>
    /// Mengunci baris rencana sampai transaksi selesai, supaya setuju, tolak, versi baru, dan eksekusi berjalan bergantian.
    /// False jika rencana tidak lagi menunggu keputusan.
    /// </summary>
    public async Task<bool> TryLockProposedAsync(Guid planId, CancellationToken cancellationToken) =>
        await db.Plans.Where(p => p.Id == planId && p.Status == PlanStatus.Proposed)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, p => p.Status), cancellationToken) == 1;

    public Task<List<PlanAction>> GetActionsAsync(Guid planId, CancellationToken cancellationToken) =>
        db.PlanActions.Where(a => a.PlanId == planId).OrderBy(a => a.IdempotencyKey).ToListAsync(cancellationToken);

    /// <summary>Keputusan terakhir untuk setiap aksi di satu rencana.</summary>
    public async Task<Dictionary<Guid, Approval>> GetLatestApprovalsAsync(Guid planId, CancellationToken cancellationToken)
    {
        var approvals = await db.Approvals.AsNoTracking()
            .Where(a => db.PlanActions.Any(p => p.Id == a.ActionId && p.PlanId == planId))
            .ToListAsync(cancellationToken);
        return approvals.GroupBy(a => a.ActionId).ToDictionary(g => g.Key, g => g.MaxBy(a => a.DecidedAt)!);
    }

    public void Add(Approval approval) => db.Approvals.Add(approval);

    public void Add(OutboundMessage message) => db.OutboundMessages.Add(message);

    public Task MarkExecutedAsync(Guid planId, CancellationToken cancellationToken) =>
        db.Plans.Where(p => p.Id == planId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PlanStatus.Executed), cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
