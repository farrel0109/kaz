using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services;

/// <summary>Usaha nyata: dibuat kosong, dibuka dengan kode akses, dan dihapus oleh pemiliknya.</summary>
public class BusinessService(BusinessRepository repository, TimeProvider clock, IOptions<BusinessOptions> options)
{
    private const string Closed = "Pembuatan usaha baru sedang ditutup. Anda tetap bisa mencoba demo atau masuk dengan kode.";
    private const string NeedsAlias = "Centang dulu bahwa Anda memakai nama samaran, bukan data pribadi asli.";

    public async Task<ServiceResult<NewBusinessResponse>> CreateAsync(CreateBusinessRequest request, CancellationToken cancellationToken)
    {
        if (!options.Value.IsCreationOpen) return new(null, Closed, StatusCodes.Status403Forbidden);
        if (!request.UsesAliases) return ServiceResult<NewBusinessResponse>.Invalid(NeedsAlias);
        if (!Enum.IsDefined(request.TimeZone)) return ServiceResult<NewBusinessResponse>.Invalid("Zona waktu harus WIB, WITA, atau WIT.");
        var today = BusinessClock.Today(request.TimeZone, clock.GetUtcNow());
        var error = InputRules.Text(request.Name, "Nama usaha")
            ?? InputRules.AmountOrZero(request.CurrentCash, "Saldo kas") ?? InputRules.Goal(request.Goal, today);
        if (error is not null) return ServiceResult<NewBusinessResponse>.Invalid(error);

        var code = AccessCode.Create();
        var businessId = Guid.NewGuid();
        List<object> rows =
        [
            new Business
            {
                Id = businessId, Name = request.Name!.Trim(), TimeZone = request.TimeZone, AccessCodeHash = AccessCode.Hash(code),
                // Datanya baru akan diisi, jadi pemeriksaan pagi pertama adalah besok.
                LastMorningCheckOn = today
            },
            new CashGoal
            {
                Id = Guid.NewGuid(), BusinessId = businessId, Description = request.Goal!.Description!.Trim(),
                TargetDate = request.Goal.TargetDate, MinimumCash = request.Goal.MinimumCash
            }
        ];
        // Saldo Rp0 tidak perlu dicatat. Invoice, PO, dan kas lain mulai kosong.
        if (request.CurrentCash > 0)
            rows.Add(new CashEntry
            {
                Id = Guid.NewGuid(), BusinessId = businessId, EntryDate = today, Amount = request.CurrentCash,
                Direction = CashDirection.In, Category = "Saldo awal", IsForecast = false, Certainty = CashCertainty.Certain
            });
        await repository.AddAsync(rows, cancellationToken);
        return new(new NewBusinessResponse(code));
    }

    /// <summary>Null jika kodenya salah.</summary>
    public async Task<Guid?> FindByCodeAsync(string? code, CancellationToken cancellationToken) =>
        AccessCode.Hash(code) is { } hash ? await repository.FindIdByCodeHashAsync(hash, cancellationToken) : null;

    /// <summary>Error null jika usahanya sudah terhapus.</summary>
    public async Task<(string? Error, int StatusCode)> DeleteAsync(string name, CancellationToken cancellationToken) =>
        await repository.DeleteOwnAsync(name, cancellationToken) switch
        {
            BusinessDeletion.Deleted => (null, StatusCodes.Status204NoContent),
            BusinessDeletion.WrongName => ("Nama usaha tidak cocok. Tidak ada yang dihapus.", StatusCodes.Status400BadRequest),
            BusinessDeletion.AgentRunning => ("Agen masih berjalan. Tunggu sampai selesai, lalu hapus lagi.", StatusCodes.Status409Conflict),
            _ => ("Usaha tidak ditemukan. Sesi demo terhapus sendiri.", StatusCodes.Status404NotFound)
        };
}
