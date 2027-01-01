using KaZ.Api.Models;

namespace KaZ.Api.Services;

/// <summary>Tanggal di zona waktu usaha. Ketiga zona tidak punya jam musim panas, jadi selisihnya tetap dan tidak bergantung pada data zona waktu server.</summary>
public static class BusinessClock
{
    public static DateOnly Today(BusinessTimeZone zone, DateTimeOffset now) =>
        DateOnly.FromDateTime(now.ToOffset(Offset(zone)).DateTime);

    /// <summary>Awal hari ini di zona usaha, dalam UTC.</summary>
    public static DateTimeOffset StartOfDay(BusinessTimeZone zone, DateTimeOffset now) =>
        new DateTimeOffset(Today(zone, now), TimeOnly.MinValue, Offset(zone)).ToUniversalTime();

    private static TimeSpan Offset(BusinessTimeZone zone) => TimeSpan.FromHours(zone switch
    {
        BusinessTimeZone.WIB => 7,
        BusinessTimeZone.WITA => 8,
        BusinessTimeZone.WIT => 9,
        _ => throw new ArgumentOutOfRangeException(nameof(zone))
    });
}
