using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public class CashDataRepository(AppDbContext db, TimeProvider clock)
{
    /// <summary>Data untuk target aktif yang paling dekat, atau null jika tidak ada target aktif.</summary>
    public async Task<CashData?> GetForActiveGoalAsync(CancellationToken cancellationToken)
    {
        var goal = await db.CashGoals.AsNoTracking()
            .Where(g => g.Status == CashGoalStatus.Active)
            .OrderBy(g => g.TargetDate).ThenBy(g => g.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (goal is null) return null;

        return new CashData(
            goal,
            await db.CashEntries.AsNoTracking().ToListAsync(cancellationToken),
            await db.Invoices.AsNoTracking().ToListAsync(cancellationToken),
            await db.PurchaseOrders.AsNoTracking().ToListAsync(cancellationToken),
            await db.Suppliers.Where(s => s.AllowsPartialPayment).Select(s => s.Id).ToHashSetAsync(cancellationToken))
        {
            ClockToday = await GetClockTodayAsync(cancellationToken)
        };
    }

    /// <summary>"Hari ini" yang sama dengan CashData.Today. Usaha nyata tidak perlu target aktif. Null jika demo belum punya target aktif atau kas nyata.</summary>
    public async Task<DateOnly?> GetTodayAsync(CancellationToken cancellationToken) =>
        await GetClockTodayAsync(cancellationToken) ?? (await GetForActiveGoalAsync(cancellationToken))?.Today;

    private async Task<DateOnly?> GetClockTodayAsync(CancellationToken cancellationToken) =>
        await db.Businesses.Select(b => b.TimeZone).SingleOrDefaultAsync(cancellationToken) is { } zone
            ? BusinessClock.Today(zone, clock.GetUtcNow()) : null;
}
