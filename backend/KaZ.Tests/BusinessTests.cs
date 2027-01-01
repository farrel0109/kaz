using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KaZ.Tests;

/// <summary>Usaha nyata: dibuat kosong, dibuka dengan kode, dibatasi, dan dihapus tanpa menyentuh usaha lain. Semua data fiktif.</summary>
public class BusinessTests
{
    // 15 Januari pukul 00.30 WIT, sedangkan di WIB dan WITA masih 14 Januari.
    private static readonly DateTimeOffset Now = new(2027, 1, 14, 15, 30, 0, TimeSpan.Zero);

    private static CreateBusinessRequest Request(
        BusinessTimeZone zone = BusinessTimeZone.WIB, decimal cash = 5_000_000m, string? name = "Grosir Contoh",
        DateOnly? target = null, decimal minimum = 1_000_000m, bool aliases = true) =>
        new(name, zone, cash, new GoalRequest("Gaji akhir bulan", target ?? new DateOnly(2027, 1, 31), minimum), aliases);

    private static async Task<T> ServiceAsync<T>(Guid? token, Func<BusinessService, Task<T>> work, bool isOpen = true)
    {
        await TestDatabase.CreateBusinessAsync();
        await using var db = TestDatabase.Create(token);
        return await work(new BusinessService(new BusinessRepository(db), new ManualClock(Now), Options.Create(TestDatabase.RealLimits(isCreationOpen: isOpen))));
    }

    private static async Task<(Guid Id, string Code)> CreateAsync(CreateBusinessRequest? request = null)
    {
        var created = await ServiceAsync(null, s => s.CreateAsync(request ?? Request(), default));
        Assert.Null(created.Error);
        var id = await ServiceAsync(null, s => s.FindByCodeAsync(created.Value!.AccessCode, default));
        return (id!.Value, created.Value!.AccessCode);
    }

    private static async Task<CashResult> ProjectAsync(Guid business)
    {
        await using var db = TestDatabase.Create(business);
        return await new CashPlanService(new CashDataRepository(db, new ManualClock(Now))).SimulateAsync([], default);
    }

    [DatabaseTheory]
    [InlineData(BusinessTimeZone.WIB, 14)]
    [InlineData(BusinessTimeZone.WITA, 14)]
    [InlineData(BusinessTimeZone.WIT, 15)]
    public async Task Usaha_baru_hanya_berisi_saldo_dan_target_dan_dimulai_hari_ini_di_zonanya(BusinessTimeZone zone, int day)
    {
        var (business, _) = await CreateAsync(Request(zone));

        await using var db = TestDatabase.Create(business);
        var saved = await db.Businesses.SingleAsync();
        Assert.Equal(("Grosir Contoh", false, null, zone), (saved.Name, saved.IsDemo, saved.ExpiresAt, saved.TimeZone));
        Assert.Equal(0, await db.Invoices.CountAsync() + await db.PurchaseOrders.CountAsync() + await db.Customers.CountAsync() + await db.Suppliers.CountAsync());
        var opening = await db.CashEntries.SingleAsync();
        Assert.Equal((new DateOnly(2027, 1, day), 5_000_000m, false), (opening.EntryDate, opening.Amount, opening.IsForecast));
        var projection = (await ProjectAsync(business)).Projection!;
        Assert.Equal((new DateOnly(2027, 1, day), 5_000_000m, 1_000_000m), (projection.Days[0].Date, projection.AtTarget.Cash, projection.MinimumCash));
    }

    [DatabaseFact]
    public async Task Saldo_nol_tetap_bisa_dihitung()
    {
        var (business, _) = await CreateAsync(Request(cash: 0));

        var projection = (await ProjectAsync(business)).Projection!;

        Assert.Equal((0m, false), (projection.AtTarget.Cash, projection.TargetMet));
    }

    public static TheoryData<string, CreateBusinessRequest> InvalidRequests => new()
    {
        { "samaran", Request(aliases: false) },
        { "Nama usaha", Request(name: "  ") },
        { "Nama usaha", Request(name: new string('a', 61)) },
        { "Saldo kas", Request(cash: -1) },
        { "Saldo kas", Request(cash: 0.5m) },
        { "Batas minimum", Request(minimum: -1) },
        { "Zona waktu", Request((BusinessTimeZone)9) },
        { "sebelum 14 Jan", Request(target: new DateOnly(2027, 1, 13)) },
        // Di WIT hari sudah berganti, jadi tanggal yang sama ditolak.
        { "sebelum 15 Jan", Request(BusinessTimeZone.WIT, target: new DateOnly(2027, 1, 14)) },
        { "Tanggal target", Request(target: new DateOnly(2029, 1, 1)) },
        { "Target", Request() with { Goal = null } }
    };

    [DatabaseTheory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Isian_yang_salah_ditolak(string expected, CreateBusinessRequest request)
    {
        var result = await ServiceAsync(null, s => s.CreateAsync(request, default));

        Assert.Equal(400, result.StatusCode);
        Assert.Contains(expected, result.Error);
    }

    [DatabaseFact]
    public async Task Pembuatan_bisa_ditutup_tetapi_usaha_lama_tetap_bisa_masuk()
    {
        var (business, code) = await CreateAsync();

        var closed = await ServiceAsync(null, s => s.CreateAsync(Request(), default), isOpen: false);

        Assert.Equal(403, closed.StatusCode);
        Assert.Equal(business, await ServiceAsync(null, s => s.FindByCodeAsync(code, default), isOpen: false));
    }

    [DatabaseFact]
    public async Task Kode_hanya_disimpan_sebagai_hash_dan_kode_salah_tidak_membuka_usaha()
    {
        var (business, code) = await CreateAsync();
        var (other, otherCode) = await CreateAsync();

        await using (var db = TestDatabase.Create(business))
        {
            var hash = (await db.Businesses.SingleAsync()).AccessCodeHash!;
            Assert.Equal(64, hash.Length);
            Assert.DoesNotContain(code.Replace("-", ""), hash);
        }
        Assert.NotEqual(code, otherCode);
        Assert.Equal(other, await ServiceAsync(null, s => s.FindByCodeAsync(otherCode, default)));
        Assert.Equal(business, await ServiceAsync(null, s => s.FindByCodeAsync($" {code.Replace("-", " ").ToLowerInvariant()} ", default)));
        var changed = code[..^1] + (code[^1] == '0' ? '1' : '0');
        foreach (var wrong in new[] { changed, code[..^1], code + "0", "", null, "' OR 1=1 --" })
            Assert.Null(await ServiceAsync(null, s => s.FindByCodeAsync(wrong, default)));
    }

    [Fact]
    public void Kode_mudah_disalin_dan_tidak_berulang()
    {
        var codes = Enumerable.Range(0, 1000).Select(_ => AccessCode.Create()).ToList();

        Assert.Equal(1000, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^([0-9A-HJKMNP-TV-Z]{5}-){3}[0-9A-HJKMNP-TV-Z]{5}$", c));
        Assert.Equal(AccessCode.Hash("00000-11111-00000-11111"), AccessCode.Hash("ooooo-iiiii-OOOOO-lllll"));
    }

    [Fact]
    public void Hanya_kode_salah_yang_dihitung_per_alamat_dan_hitungannya_berakhir()
    {
        var clock = new ManualClock(Now);
        var limit = new FailedLoginLimit(clock, Options.Create(TestDatabase.RealLimits()));
        for (var i = 0; i < 100; i++)
        {
            Assert.Null(limit.TryReserve("a"));
            limit.Release("a");
        }
        for (var i = 0; i < 30; i++) Assert.Null(limit.TryReserve("a"));

        Assert.Equal(TimeSpan.FromMinutes(15), limit.TryReserve("a"));
        Assert.Null(limit.TryReserve("b"));
        clock.Advance(15 * 60 - 1);
        Assert.NotNull(limit.TryReserve("a"));
        clock.Advance(1);
        Assert.Null(limit.TryReserve("a"));
    }

    [DatabaseFact]
    public async Task Usaha_nyata_tidak_bisa_diberi_masa_berlaku_atau_kehilangan_kodenya()
    {
        var (business, _) = await CreateAsync();
        await using var db = TestDatabase.Create(business);

        await Assert.ThrowsAnyAsync<Exception>(() => db.Businesses.ExecuteUpdateAsync(s => s.SetProperty(b => b.ExpiresAt, Now)));
        await Assert.ThrowsAnyAsync<Exception>(() => db.Businesses.ExecuteUpdateAsync(s => s.SetProperty(b => b.AccessCodeHash, (string?)null)));
        await Assert.ThrowsAnyAsync<Exception>(() => db.Businesses.ExecuteUpdateAsync(s => s.SetProperty(b => b.IsDemo, true)));
    }

    [DatabaseFact]
    public async Task Dua_usaha_nyata_dan_demo_tidak_bisa_saling_membuka_data()
    {
        var mine = await TestDatabase.CreateRealBusinessAsync();
        var theirs = await TestDatabase.CreateRealBusinessAsync();
        var demo = await TestDatabase.CreateBusinessAsync();

        foreach (var other in new[] { theirs, demo })
        {
            await using var own = TestDatabase.Create(other);
            var invoice = await own.Invoices.FirstAsync();
            await using var db = TestDatabase.Create(mine);
            Assert.All(await db.CashEntries.ToListAsync(), e => Assert.Equal(mine, e.BusinessId));
            Assert.Equal(mine, (await db.Businesses.SingleAsync()).Id);
            Assert.False(await db.Invoices.AnyAsync(i => i.Id == invoice.Id));
            Assert.Equal(404, (await TestDatabase.Payments(db, mine).PayInvoiceAsync(invoice.Id, new(invoice.Amount, invoice.Amount), default)).StatusCode);
            Assert.Equal(InvoiceStatus.Open, (await own.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id)).Status);
        }
    }

    [DatabaseFact]
    public async Task Hapus_usaha_hanya_menghapus_usaha_milik_token()
    {
        var mine = await DemoLimitTests.CreateFilledBusinessAsync(null, isDemo: false);
        var theirs = await DemoLimitTests.CreateFilledBusinessAsync(null, isDemo: false);
        var demo = await DemoLimitTests.CreateFilledBusinessAsync(null);

        // Nama usahanya sama persis, jadi yang membedakan hanya token.
        Assert.Equal((null, 204), await ServiceAsync(mine, s => s.DeleteAsync(" grosir demo ", default)));

        Assert.All(await DemoLimitTests.CountRowsAsync(mine), t => Assert.Equal((t.Table, 0), t));
        foreach (var kept in new[] { theirs, demo })
            Assert.All(await DemoLimitTests.CountRowsAsync(kept), t => Assert.True(t.Count > 0, t.Table));
        Assert.Equal(404, (await ServiceAsync(mine, s => s.DeleteAsync("Grosir Demo", default))).StatusCode);
    }

    [DatabaseFact]
    public async Task Hapus_usaha_ditolak_tanpa_nama_yang_cocok_untuk_demo_dan_saat_agen_berjalan()
    {
        var real = await TestDatabase.CreateRealBusinessAsync();
        var demo = await TestDatabase.CreateBusinessAsync();

        Assert.Equal(400, (await ServiceAsync(real, s => s.DeleteAsync("Grosir Lain", default))).StatusCode);
        Assert.Equal(404, (await ServiceAsync(demo, s => s.DeleteAsync("Grosir Demo", default))).StatusCode);
        Assert.Equal(404, (await ServiceAsync(null, s => s.DeleteAsync("Grosir Demo", default))).StatusCode);
        await using var db = TestDatabase.Create(real);
        Assert.NotNull(await new AgentRepository(db, new CashDataRepository(db, TimeProvider.System))
            .TryStartRunAsync(await db.CashGoals.SingleAsync(), AgentRunTrigger.Manual, default));
        Assert.Equal(409, (await ServiceAsync(real, s => s.DeleteAsync("Grosir Demo", default))).StatusCode);
        Assert.Equal(10, await db.Invoices.CountAsync() + await db.PurchaseOrders.CountAsync() + await db.CashEntries.CountAsync() + await db.CashGoals.CountAsync());
    }

    // ---- Jatah agen ----

    /// <summary>Hari acak yang jauh, supaya hitungan harian bersama tidak memakai hitungan test lain.</summary>
    private static DateTimeOffset RandomDay() => new DateTimeOffset(3000, 1, 1, 12, 0, 0, TimeSpan.Zero).AddDays(Random.Shared.Next(300_000));

    private static Action<IReadOnlyList<object>> TargetAfter(DateTimeOffset now) =>
        rows => rows.OfType<CashGoal>().Single().TargetDate = DateOnly.FromDateTime(now.UtcDateTime).AddDays(10);

    private static async Task<int> StartAndFinishAsync(Guid business, DateTimeOffset now, DemoOptions demo, BusinessOptions real)
    {
        await using var db = TestDatabase.Create(business);
        var clock = new ManualClock(now);
        var started = await TestDatabase.Service(db, new FakeLlm(), demo, real, clock).StartAsync(AgentRunTrigger.Manual, default);
        // Run dicatat dengan jam server asli, jadi waktunya disamakan dengan jam test.
        await db.AgentRuns.Where(r => r.Status == AgentRunStatus.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, AgentRunStatus.Completed).SetProperty(r => r.StartedAt, now));
        return started.StatusCode;
    }

    [DatabaseTheory]
    [InlineData(BusinessTimeZone.WIB, 17)]
    [InlineData(BusinessTimeZone.WITA, 16)]
    [InlineData(BusinessTimeZone.WIT, 15)]
    public async Task Jatah_usaha_nyata_dihitung_per_hari_dan_kembali_pada_tengah_malam_di_zonanya(BusinessTimeZone zone, int midnightUtc)
    {
        var day = RandomDay();
        var business = await TestDatabase.CreateRealBusinessAsync(zone, TargetAfter(day));
        var (demo, real) = (TestDatabase.Limits(runsPerSession: 1), TestDatabase.RealLimits(runsPerDay: 2));
        var midnight = new DateTimeOffset(day.Year, day.Month, day.Day, midnightUtc, 0, 0, TimeSpan.Zero);

        Assert.Equal(200, await StartAndFinishAsync(business, midnight.AddHours(-2), demo, real));
        Assert.Equal(200, await StartAndFinishAsync(business, midnight.AddHours(-1), demo, real));
        Assert.Equal(429, await StartAndFinishAsync(business, midnight.AddSeconds(-1), demo, real));
        Assert.Equal(200, await StartAndFinishAsync(business, midnight, demo, real));
    }

    [DatabaseFact]
    public async Task Usaha_nyata_bersama_sama_tidak_bisa_menghabiskan_jatah_demo()
    {
        var day = RandomDay();
        var (demo, real) = (TestDatabase.Limits(runsPerDay: 5), TestDatabase.RealLimits(sharedRunsPerDay: 2));
        async Task<Guid> RealAsync() => await TestDatabase.CreateRealBusinessAsync(change: TargetAfter(day));

        Assert.Equal(200, await StartAndFinishAsync(await RealAsync(), day, demo, real));
        Assert.Equal(200, await StartAndFinishAsync(await RealAsync(), day, demo, real));
        var third = await RealAsync();
        Assert.Equal(429, await StartAndFinishAsync(third, day, demo, real));
        await using (var db = TestDatabase.Create(third))
            Assert.Contains("hari ini sudah habis",
                await TestDatabase.Service(db, new FakeLlm(), demo, real, new ManualClock(day)).FindLimitErrorAsync(default));

        // Demo masih mendapat seluruh sisanya, lalu batas aplikasi berlaku.
        for (var i = 0; i < 3; i++) Assert.Equal(200, await StartAndFinishAsync(await TestDatabase.CreateBusinessAsync(), day, demo, real));
        Assert.Equal(429, await StartAndFinishAsync(await TestDatabase.CreateBusinessAsync(), day, demo, real));
    }

    [DatabaseFact]
    public async Task Jatah_bersama_tidak_terlewati_oleh_permintaan_bersamaan()
    {
        await TestDatabase.CreateBusinessAsync();
        var day = DateOnly.FromDateTime(RandomDay().UtcDateTime);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = TestDatabase.Create(null);
            return await new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)).TryUseDailyRunAsync(day, 100, 3, default);
        }));

        Assert.Equal(3, results.Count(isAllowed => isAllowed));
    }

    [Fact]
    public void Konfigurasi_bawaan_menyisakan_jatah_untuk_demo()
    {
        var demo = new DemoOptions();
        var real = new BusinessOptions();
        var configuration = TestDatabase.Configuration;
        Microsoft.Extensions.Configuration.ConfigurationBinder.Bind(configuration.GetSection("Demo"), demo);
        Microsoft.Extensions.Configuration.ConfigurationBinder.Bind(configuration.GetSection("Business"), real);

        Assert.True(demo.IsValid() && real.IsValid());
        Assert.Equal((100, 10), (demo.RunsPerDay, demo.RunsPerSession));
        Assert.Equal((40, 10, 30, TimeSpan.FromMinutes(15), true),
            (real.SharedRunsPerDay, real.RunsPerDay, real.FailedLoginsPerIp, real.FailedLoginsWindow, real.IsCreationOpen));
    }
}
