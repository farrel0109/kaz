using System.Text.Json;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services.Agent;

public enum MorningCause
{
    /// <summary>Pelanggan berjanji, tanggalnya lewat, dan pembayarannya belum dicatat.</summary>
    PromisePassed,

    /// <summary>Tagihan sudah dikirim, perkiraan bayarnya lewat, dan pembayarannya belum dicatat.</summary>
    CollectionPassed,

    /// <summary>Perkiraan kas masuk yang tanggalnya lewat dan belum dijawab pemilik.</summary>
    IncomeUnanswered
}

/// <param name="Id">Invoice atau perkiraan kas. Namanya dicari saat ditampilkan, jadi tidak tersimpan di log.</param>
/// <param name="Date">Tanggal yang sudah lewat.</param>
/// <param name="CheckedOn">Hari pemeriksaannya, supaya "kemarin" tetap benar saat log dibaca lagi.</param>
public sealed record MorningEvent(MorningCause Cause, Guid Id, decimal Amount, DateOnly Date, DateOnly CheckedOn);

/// <summary>Pemeriksaan sekali sehari untuk usaha nyata. Kapan dijalankan dan apa penyebabnya ditentukan kode, bukan LLM.</summary>
public static class MorningCheck
{
    private const int MaxSentences = 3;

    public static bool IsDue(BusinessTimeZone? zone, DateOnly? lastCheckedOn, DateTimeOffset now, TimeSpan startsAt) =>
        zone is { } z && lastCheckedOn != BusinessClock.Today(z, now) && now >= BusinessClock.StartOfDay(z, now) + startsAt;

    /// <summary>Hanya kejadian yang mengurangi kas dibanding perkiraan sebelumnya. Yang nominalnya terbesar lebih dulu.</summary>
    public static IReadOnlyList<MorningEvent> FindCauses(AgentContext context, IReadOnlyList<ProposedAction> collections)
    {
        var (cash, today) = (context.Cash, context.Today);
        var counted = context.Sent.Select(s => s.TargetId).ToHashSet();
        var invoices = cash.Invoices.Where(i => i.Status == InvoiceStatus.Open && !counted.Contains(i.Id)).Select(i =>
            i.PromisedDate is { } promised
                ? promised < today ? new MorningEvent(MorningCause.PromisePassed, i.Id, i.RemainingAmount, promised, today) : null
                : collections.FirstOrDefault(c => c.TargetId == i.Id)?.Date is { } expected && expected < today
                    ? new MorningEvent(MorningCause.CollectionPassed, i.Id, i.RemainingAmount, expected, today) : null);
        var incomes = cash.Entries.Where(e => e is { IsForecast: true, Direction: CashDirection.In } && e.EntryDate < today)
            .Select(e => new MorningEvent(MorningCause.IncomeUnanswered, e.Id, e.Amount, e.EntryDate, today));
        return [.. invoices.OfType<MorningEvent>().Concat(incomes).OrderByDescending(e => e.Amount).ThenBy(e => e.Date)];
    }

    public static string Describe(JsonElement events, CodeNames? codes)
    {
        List<MorningEvent> list = events.ValueKind == JsonValueKind.Array ? events.Deserialize<List<MorningEvent>>(Options)! : [];
        if (list.Count == 0) return "Pemeriksaan pagi: target belum tercapai dan belum ada rencana yang masih berlaku.";
        var more = list.Count > MaxSentences ? $" Ada {list.Count - MaxSentences} hal lain yang juga lewat tanggalnya." : "";
        return $"Pemeriksaan pagi: {string.Join(" ", list.Take(MaxSentences).Select(e => Sentence(e, codes)))}{more}";
    }

    private static readonly JsonSerializerOptions Options = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private static string Sentence(MorningEvent item, CodeNames? codes)
    {
        var day = (item.CheckedOn.DayNumber - item.Date.DayNumber) switch
        {
            1 => "kemarin",
            var days => $"{days} hari lalu"
        };
        return item.Cause switch
        {
            MorningCause.PromisePassed => $"{codes?.PartyNameOf(item.Id) ?? "Pelanggan"} berjanji bayar {day}, tetapi belum tercatat dibayar.",
            MorningCause.CollectionPassed => $"{codes?.PartyNameOf(item.Id) ?? "Pelanggan"} diperkirakan bayar {day}, tetapi belum tercatat dibayar.",
            _ => $"Perkiraan kas masuk {PlanExplanation.Rupiah(item.Amount)} untuk {day} belum Anda jawab, jadi belum dihitung."
        };
    }
}

/// <summary>
/// Setiap menit mencari usaha nyata yang pemeriksaan paginya belum dilakukan hari ini, lalu memasukkannya ke RecheckQueue.
/// Hari terakhirnya disimpan di database, jadi server yang baru hidup siang hari tetap memeriksa sekali, dan tidak mengulang.
/// </summary>
public sealed class MorningCheckWorker(
    IServiceScopeFactory scopes, RecheckQueue queue, IOptions<BusinessOptions> options, TimeProvider clock, ILogger<MorningCheckWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.MorningCheckInterval);
        do await AddDueAsync(stoppingToken);
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task AddDueAsync(CancellationToken cancellationToken)
    {
        try
        {
            var now = clock.GetUtcNow();
            await using var scope = scopes.CreateAsyncScope();
            var opened = await scope.ServiceProvider.GetRequiredService<BusinessRepository>()
                .GetOpenedSinceAsync(now - options.Value.MorningCheckOpenedWithin, cancellationToken);
            foreach (var business in opened.Where(b => MorningCheck.IsDue(b.TimeZone, b.LastMorningCheckOn, now, options.Value.MorningCheckAt)))
                queue.AddIfIdle(business.Id, DataChange.MorningCheck);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Pemeriksaan pagi gagal dimulai, dicoba lagi di putaran berikutnya.");
        }
    }
}
