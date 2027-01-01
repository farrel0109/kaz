using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services;

namespace KaZ.Tests;

/// <summary>Tanpa database, supaya bisa dijalankan juga di dalam container.</summary>
public class BusinessClockTests
{
    [Theory]
    [InlineData(BusinessTimeZone.WIB, "2027-01-14T16:59:59Z", "2027-01-14")]
    [InlineData(BusinessTimeZone.WIB, "2027-01-14T17:00:00Z", "2027-01-15")]
    [InlineData(BusinessTimeZone.WITA, "2027-01-14T15:59:59Z", "2027-01-14")]
    [InlineData(BusinessTimeZone.WITA, "2027-01-14T16:00:00Z", "2027-01-15")]
    [InlineData(BusinessTimeZone.WIT, "2027-01-14T14:59:59Z", "2027-01-14")]
    [InlineData(BusinessTimeZone.WIT, "2027-01-14T15:00:00Z", "2027-01-15")]
    [InlineData(BusinessTimeZone.WIT, "2026-12-31T15:00:00Z", "2027-01-01")]
    public void Hari_berganti_pada_tengah_malam_di_zona_usaha(BusinessTimeZone zone, string now, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), BusinessClock.Today(zone, DateTimeOffset.Parse(now)));

    [Theory]
    [InlineData(BusinessTimeZone.WIB, "2027-01-14T17:00:00Z")]
    [InlineData(BusinessTimeZone.WITA, "2027-01-14T16:00:00Z")]
    [InlineData(BusinessTimeZone.WIT, "2027-01-14T15:00:00Z")]
    public void Awal_hari_adalah_tengah_malam_di_zona_usaha(BusinessTimeZone zone, string start)
    {
        var midnight = DateTimeOffset.Parse(start);

        Assert.Equal(midnight, BusinessClock.StartOfDay(zone, midnight));
        Assert.Equal(midnight, BusinessClock.StartOfDay(zone, midnight.AddDays(1).AddTicks(-1)));
    }

    private static CashData Data(DateOnly? clockToday)
    {
        var rows = DemoData.Create(Guid.NewGuid());
        return new CashData(
            rows.OfType<CashGoal>().Single(), rows.OfType<CashEntry>().ToList(), rows.OfType<Invoice>().ToList(),
            rows.OfType<PurchaseOrder>().ToList(), new HashSet<Guid>()) { ClockToday = clockToday };
    }

    [Fact]
    public void Demo_memakai_tanggal_dari_data_dan_usaha_nyata_memakai_jam()
    {
        Assert.Equal(new DateOnly(2027, 1, 10), Data(null).Today);
        Assert.Equal(new DateOnly(2027, 1, 12), Data(new DateOnly(2027, 1, 12)).Today);
        Assert.Equal(new DateOnly(2027, 1, 12), CashEngine.Simulate(Data(new DateOnly(2027, 1, 12)), []).Projection!.Days[0].Date);
    }

    [Fact]
    public void Perkiraan_lewat_yang_belum_dijawab_menghitung_kas_keluar_tetapi_bukan_kas_masuk()
    {
        // 19 Januari: operasional -4 juta (15 Jan) dan pemasukan +8 juta (18 Jan) sudah lewat.
        var days = CashEngine.Simulate(Data(new DateOnly(2027, 1, 19)), []).Projection!.Days;

        Assert.Equal(16_000_000m, days[0].Cash);
        Assert.Equal(-20_000_000m, days.Single(d => d.Date == new DateOnly(2027, 1, 25)).Cash);
    }
}
