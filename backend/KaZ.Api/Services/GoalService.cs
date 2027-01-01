using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services;

/// <summary>
/// Yang hanya terjadi di usaha nyata karena harinya berjalan: perkiraan kas yang lewat dan target yang selesai.
/// Hanya lewat permintaan pemilik, agen tidak punya jalan ke sini. Di demo semua perubahan ditolak.
/// </summary>
public class GoalService(
    DataEntryRepository repository, CashDataRepository cashData, TimeProvider clock, RecheckQueue rechecks, IOptions<BusinessOptions> options)
{
    private const string NotForDemo = "Ini hanya tersedia untuk usaha Anda sendiri, bukan demo.";
    private const string NotFound = "Perkiraan kas tidak ditemukan atau sudah dijawab.";
    private const string AnswerFirst = "Jawab dulu perkiraan kas yang tanggalnya sudah lewat, supaya hasil target lama bisa dicatat.";

    /// <summary>Juga mencatat hasil target yang sudah lewat, jadi pemilik selalu melihat hasilnya saat membuka halaman.</summary>
    public async Task<BusinessStatusResponse?> GetStatusAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginAsync(cancellationToken);
        if (await repository.LockBusinessAsync(cancellationToken) is not { } business) return null;
        var today = await cashData.GetTodayAsync(cancellationToken);
        if (business.IsDemo || today is not { } day)
            return new(business.Name, business.IsDemo, business.TimeZone, today, [], false, false, null);

        var past = await repository.GetPastForecastsAsync(day, cancellationToken);
        var goal = await CloseIfOverAsync(past, day, cancellationToken);
        await repository.MarkOpenedAsync(clock.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        // Usaha yang baru dibuka lagi setelah lama ditinggalkan langsung diperiksa, jadi halaman tahu harus menunggu hasilnya.
        if (MorningCheck.IsDue(business.TimeZone, business.LastMorningCheckOn, clock.GetUtcNow(), options.Value.MorningCheckAt))
            rechecks.AddIfIdle(business.Id, DataChange.MorningCheck);
        var last = goal is null ? await repository.FindLastClosedGoalAsync(cancellationToken) : null;
        return new(
            business.Name, false, business.TimeZone, day, past.ConvertAll(CashEntryService.ToResponse),
            goal is null, goal?.TargetDate < day,
            last is null ? null : new(last.Description, last.TargetDate, last.MinimumCash, last.FinalCash ?? 0, last.Status == CashGoalStatus.Achieved));
    }

    public Task<ServiceResult<CreatedResponse>> ConfirmHappenedAsync(Guid id, ForecastHappenedRequest request, CancellationToken cancellationToken) =>
        ChangeForecastAsync(id, DataChange.ForecastHappened,
            today => InputRules.Amount(request.Amount) ?? InputRules.Date(request.Date, today, "Tanggal")
                ?? (request.Date > today ? $"Tanggal tidak boleh setelah hari ini, {PlanExplanation.Date(today)}." : null),
            entry => (entry.IsForecast, entry.Certainty, entry.Amount, entry.EntryDate) = (false, CashCertainty.Certain, request.Amount, request.Date),
            cancellationToken);

    public Task<ServiceResult<CreatedResponse>> MoveAsync(Guid id, MoveForecastRequest request, CancellationToken cancellationToken) =>
        ChangeForecastAsync(id, DataChange.ForecastMoved,
            today => InputRules.Date(request.Date, today, "Tanggal")
                ?? (request.Date < today ? $"Tanggal baru tidak boleh sebelum hari ini, {PlanExplanation.Date(today)}." : null),
            entry => entry.EntryDate = request.Date, cancellationToken);

    public Task<ServiceResult<CreatedResponse>> RemoveAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeForecastAsync(id, DataChange.ForecastRemoved, _ => null, repository.Remove, cancellationToken);

    /// <summary>Mengubah target yang berjalan, atau membuat target baru jika yang lama sudah selesai.</summary>
    public async Task<ServiceResult<CreatedResponse>> SetGoalAsync(GoalRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginAsync(cancellationToken);
        var (business, today, error) = await LockRealBusinessAsync(cancellationToken);
        if (error is not null) return error;
        if (InputRules.Goal(request, today) is { } invalid) return ServiceResult<CreatedResponse>.Invalid(invalid);

        var goal = await CloseIfOverAsync(await repository.GetPastForecastsAsync(today, cancellationToken), today, cancellationToken);
        if (goal?.TargetDate < today) return ServiceResult<CreatedResponse>.Conflict(AnswerFirst);
        if (goal is null)
        {
            goal = new CashGoal { Id = Guid.NewGuid(), BusinessId = business!.Id, Description = "" };
            repository.Add(goal);
        }
        else await repository.SupersedeOpenPlansAsync(goal.Id, cancellationToken);
        (goal.Description, goal.TargetDate, goal.MinimumCash) = (request.Description!.Trim(), request.TargetDate, request.MinimumCash);
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        rechecks.Add(business!.Id, DataChange.GoalChanged);
        return new(new CreatedResponse(goal.Id));
    }

    /// <summary>
    /// Target yang masih aktif, atau null jika tidak ada. Target yang lewat ditutup hanya jika semua perkiraan sampai tanggalnya sudah dijawab.
    /// Dipanggil setelah usaha dikunci, jadi datanya tidak berubah di tengah hitungan.
    /// </summary>
    private async Task<CashGoal?> CloseIfOverAsync(List<CashEntry> pastForecasts, DateOnly today, CancellationToken cancellationToken)
    {
        if (await repository.FindActiveGoalAsync(cancellationToken) is not { } goal) return null;
        if (goal.TargetDate >= today || pastForecasts.Exists(e => e.EntryDate <= goal.TargetDate)) return goal;
        goal.FinalCash = await repository.GetRealCashAsync(goal.TargetDate, cancellationToken);
        goal.Status = goal.FinalCash >= goal.MinimumCash ? CashGoalStatus.Achieved : CashGoalStatus.Missed;
        goal.ClosedAt = clock.GetUtcNow();
        await repository.SaveAsync(cancellationToken);
        return null;
    }

    private async Task<ServiceResult<CreatedResponse>> ChangeForecastAsync(
        Guid id, DataChange change, Func<DateOnly, string?> validate, Action<CashEntry> apply, CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginAsync(cancellationToken);
        var (business, today, error) = await LockRealBusinessAsync(cancellationToken);
        if (error is not null) return error;
        if (validate(today) is { } invalid) return ServiceResult<CreatedResponse>.Invalid(invalid);
        // Dibaca setelah usaha dikunci, jadi klik kedua tidak menemukan perkiraan yang sama lagi.
        if (await repository.FindForecastAsync(id, cancellationToken) is not { } entry) return ServiceResult<CreatedResponse>.NotFound(NotFound);
        apply(entry);
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        rechecks.Add(business!.Id, change);
        return new(new CreatedResponse(id));
    }

    private async Task<(Business? Business, DateOnly Today, ServiceResult<CreatedResponse>? Error)> LockRealBusinessAsync(CancellationToken cancellationToken)
    {
        var business = await repository.LockBusinessAsync(cancellationToken);
        if (business is null) return (null, default, ServiceResult<CreatedResponse>.NotFound("Usaha tidak ditemukan."));
        if (business.IsDemo) return (business, default, ServiceResult<CreatedResponse>.Conflict(NotForDemo));
        return (business, (await cashData.GetTodayAsync(cancellationToken))!.Value, null);
    }
}
