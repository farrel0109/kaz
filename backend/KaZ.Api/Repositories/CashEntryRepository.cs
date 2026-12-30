using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public class CashEntryRepository(AppDbContext db)
{
    public Task<List<CashEntry>> GetAllAsync(CancellationToken cancellationToken) =>
        db.CashEntries.AsNoTracking()
            .OrderBy(c => c.EntryDate).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
}
