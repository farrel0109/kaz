using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;

namespace KaZ.Api.Services;

public class CashEntryService(CashEntryRepository repository)
{
    public async Task<List<CashEntryResponse>> GetAllAsync(CancellationToken cancellationToken) =>
        (await repository.GetAllAsync(cancellationToken)).ConvertAll(ToResponse);

    public static CashEntryResponse ToResponse(CashEntry c) =>
        new(c.Id, c.EntryDate, c.Amount, c.Direction, c.Category, c.IsForecast, c.Certainty);
}
