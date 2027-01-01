using System.Text.Json;
using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KaZ.Tests;

/// <summary>Hari yang berganti di usaha nyata: perkiraan kas yang lewat, hasil target, dan target baru. Semua data fiktif.</summary>
public class GoalTests
{
    private static readonly DateOnly Jan10 = new(2027, 1, 10), Jan12 = new(2027, 1, 12), Jan15 = new(2027, 1, 15), Jan20 = new(2027, 1, 20);

    /// <summary>Usaha WIB dengan kas Rp5 juta pada 10 Januari, target minimum Rp3 juta pada 15 Januari.</summary>
    private sealed class Owner(Guid business, BusinessTimeZone zone)
    {
        private readonly ManualClock _clock = new(BusinessClock.StartOfDay(zone, new DateTimeOffset(2027, 1, 10, 5, 0, 0, TimeSpan.Zero)).AddHours(9));

        public Guid Business => business;
        public RecheckQueue Rechecks { get; } = TestDatabase.Rechecks();

        public static async Task<Owner> CreateAsync(BusinessTimeZone zone = BusinessTimeZone.WIB, bool isDemo = false)
        {
            var owner = new Owner(isDemo ? await TestDatabase.CreateBusinessAsync() : await TestDatabase.CreateRealBusinessAsync(zone), zone);
            if (isDemo) return owner;
            await owner.UseAsync(async db =>
            {
                await db.PurchaseOrders.ExecuteDeleteAsync();
                await db.CashEntries.Where(e => e.IsForecast).ExecuteDeleteAsync();
                await db.CashEntries.ExecuteUpdateAsync(s => s.SetProperty(e => e.Amount, 5_000_000m));
                return await db.CashGoals.ExecuteUpdateAsync(s => s.SetProperty(g => g.TargetDate, Jan15).SetProperty(g => g.MinimumCash, 3_000_000m));
            });
            return owner;
        }

        /// <summary>Maju ke pukul 09.00 pada tanggal itu, di zona waktu usaha.</summary>
        public void GoTo(DateOnly day) =>
            _clock.Advance((day.DayNumber - BusinessClock.Today(zone, _clock.GetUtcNow()).DayNumber) * 86_400d);

        public void Advance(double seconds) => _clock.Advance(seconds);

        public async Task<T> UseAsync<T>(Func<AppDbContext, Task<T>> work)
        {
            await using var db = TestDatabase.Create(business);
            return await work(db);
        }

        private Task<T> GoalsAsync<T>(Func<GoalService, Task<T>> work) => UseAsync(db =>
            work(new GoalService(new DataEntryRepository(db), new CashDataRepository(db, _clock), _clock, Rechecks, Options.Create(TestDatabase.RealLimits()))));

        public Task<BusinessStatusResponse> StatusAsync() => GoalsAsync(async s => (await s.GetStatusAsync(default))!);

        public async Task<Guid> AddForecastAsync(CashDirection direction, decimal amount, DateOnly date)
        {
            var added = await UseAsync(db => new DataEntryService(
                    new DataEntryRepository(db), new CashDataRepository(db, _clock), Options.Create(TestDatabase.Limits()),
                    Options.Create(TestDatabase.RealLimits()), TestDatabase.Rechecks())
                .AddCashForecastAsync(new(direction, amount, date, "Sewa", CashCertainty.Certain), default));
            Assert.Null(added.Error);
            return added.Value!.Id;
        }

        public Task<ServiceResult<CreatedResponse>> HappenedAsync(Guid id, decimal amount, DateOnly date) =>
            GoalsAsync(s => s.ConfirmHappenedAsync(id, new(amount, date), default));
        public Task<ServiceResult<CreatedResponse>> MoveAsync(Guid id, DateOnly date) => GoalsAsync(s => s.MoveAsync(id, new(date), default));
        public Task<ServiceResult<CreatedResponse>> RemoveAsync(Guid id) => GoalsAsync(s => s.RemoveAsync(id, default));
        public Task<ServiceResult<CreatedResponse>> SetGoalAsync(DateOnly date, decimal minimum = 2_000_000m, string? name = "Target baru") =>
            GoalsAsync(s => s.SetGoalAsync(new(name, date, minimum), default));

        public async Task<decimal> CashAtTargetAsync() => (await UseAsync(db =>
            new CashPlanService(new CashDataRepository(db, _clock)).SimulateAsync([], default))).Projection!.AtTarget.Cash;

        public Task<List<PlanResponse>> PlansAsync() =>
            UseAsync(db => TestDatabase.Service(db, new FakeLlm(), clock: _clock).GetPlansAsync(default));

        public Task<Guid> AddPlanAsync(PlanStatus status) => UseAsync(async db =>
        {
            var plan = new Plan
            {
                Id = Guid.NewGuid(), BusinessId = business, GoalId = (await db.CashGoals.SingleAsync(g => g.Status == CashGoalStatus.Active)).Id,
                Version = await db.Plans.CountAsync() + 1, Explanation = "Rencana test", Status = status
            };
            db.Add(plan);
            await db.SaveChangesAsync();
            return plan.Id;
        });
    }

    [DatabaseFact]
    public async Task Perkiraan_yang_lewat_ditanyakan_dan_tidak_hilang_dari_hitungan()
    {
        var owner = await Owner.CreateAsync();
        var expense = await owner.AddForecastAsync(CashDirection.Out, 1_000_000m, Jan10.AddDays(1));
        var income = await owner.AddForecastAsync(CashDirection.In, 700_000m, Jan12);
        Assert.Empty((await owner.StatusAsync()).PastForecasts);
        Assert.Equal(4_700_000m, await owner.CashAtTargetAsync());

        owner.GoTo(Jan12);
        // Tanggalnya baru hari ini, jadi belum ditanyakan.
        Assert.Equal([expense], (await owner.StatusAsync()).PastForecasts.Select(f => f.Id));
        owner.GoTo(Jan12.AddDays(1));

        Assert.Equal([expense, income], (await owner.StatusAsync()).PastForecasts.Select(f => f.Id));
        // Kas keluar tetap mengurangi, kas masuk tidak menambah sampai pemilik menjawab.
        Assert.Equal(4_000_000m, await owner.CashAtTargetAsync());
    }

    [DatabaseFact]
    public async Task Sudah_terjadi_mencatat_nominal_dan_tanggal_sebenarnya()
    {
        var owner = await Owner.CreateAsync();
        var expense = await owner.AddForecastAsync(CashDirection.Out, 1_000_000m, Jan10.AddDays(1));
        owner.GoTo(Jan12);

        var tomorrow = await owner.HappenedAsync(expense, 1_250_000m, Jan12.AddDays(1));
        Assert.Equal(400, tomorrow.StatusCode);
        Assert.Contains("setelah hari ini", tomorrow.Error);
        Assert.Equal(400, (await owner.HappenedAsync(expense, 0, Jan12)).StatusCode);
        Assert.False(owner.Rechecks.IsPending(owner.Business));
        Assert.Null((await owner.HappenedAsync(expense, 1_250_000m, Jan12)).Error);

        var entry = await owner.UseAsync(db => db.CashEntries.SingleAsync(e => e.Id == expense));
        Assert.Equal((false, 1_250_000m, Jan12, CashDirection.Out), (entry.IsForecast, entry.Amount, entry.EntryDate, entry.Direction));
        Assert.Empty((await owner.StatusAsync()).PastForecasts);
        Assert.Equal(3_750_000m, await owner.CashAtTargetAsync());
        Assert.True(owner.Rechecks.IsPending(owner.Business));
        // Klik kedua dan kas yang sudah nyata ditolak.
        Assert.Equal(404, (await owner.HappenedAsync(expense, 1_250_000m, Jan12)).StatusCode);
        Assert.Equal(404, (await owner.MoveAsync(expense, Jan15)).StatusCode);
        Assert.Equal(404, (await owner.RemoveAsync(expense)).StatusCode);
    }

    [DatabaseFact]
    public async Task Perkiraan_bisa_dipindahkan_atau_dihapus()
    {
        var owner = await Owner.CreateAsync();
        var moved = await owner.AddForecastAsync(CashDirection.In, 700_000m, Jan10.AddDays(1));
        var removed = await owner.AddForecastAsync(CashDirection.Out, 1_000_000m, Jan10.AddDays(1));
        owner.GoTo(Jan12);

        Assert.Equal(400, (await owner.MoveAsync(moved, Jan12.AddDays(-1))).StatusCode);
        Assert.Null((await owner.MoveAsync(moved, Jan12)).Error);
        Assert.Null((await owner.RemoveAsync(removed)).Error);

        Assert.Empty((await owner.StatusAsync()).PastForecasts);
        Assert.Equal(5_700_000m, await owner.CashAtTargetAsync());
        Assert.True(owner.Rechecks.IsPending(owner.Business));
        Assert.Equal(404, (await owner.RemoveAsync(removed)).StatusCode);
    }

    [DatabaseFact]
    public async Task Usaha_lain_dan_demo_tidak_bisa_mengubah_perkiraan_atau_target()
    {
        var owner = await Owner.CreateAsync();
        var forecast = await owner.AddForecastAsync(CashDirection.Out, 1_000_000m, Jan12);
        var stranger = await Owner.CreateAsync();
        var demo = await Owner.CreateAsync(isDemo: true);
        var demoForecast = await demo.UseAsync(db => db.CashEntries.Where(e => e.IsForecast).Select(e => e.Id).FirstAsync());

        Assert.Equal(404, (await stranger.HappenedAsync(forecast, 1, Jan10)).StatusCode);
        Assert.Equal(404, (await stranger.MoveAsync(forecast, Jan15)).StatusCode);
        Assert.Equal(404, (await stranger.RemoveAsync(forecast)).StatusCode);
        Assert.Equal(409, (await demo.HappenedAsync(demoForecast, 1, Jan10)).StatusCode);
        Assert.Equal(409, (await demo.MoveAsync(demoForecast, Jan15)).StatusCode);
        Assert.Equal(409, (await demo.RemoveAsync(demoForecast)).StatusCode);
        Assert.Equal(409, (await demo.SetGoalAsync(Jan20)).StatusCode);

        Assert.True(await owner.UseAsync(db => db.CashEntries.AnyAsync(e => e.Id == forecast && e.IsForecast && e.EntryDate == Jan12)));
        Assert.True(await demo.UseAsync(db => db.CashEntries.AnyAsync(e => e.Id == demoForecast && e.IsForecast)));
    }

    [DatabaseTheory]
    [InlineData(BusinessTimeZone.WIB)]
    [InlineData(BusinessTimeZone.WITA)]
    [InlineData(BusinessTimeZone.WIT)]
    public async Task Target_selesai_tepat_setelah_harinya_berakhir_di_zona_usaha(BusinessTimeZone zone)
    {
        var owner = await Owner.CreateAsync(zone);
        owner.GoTo(Jan15);
        owner.Advance(15 * 3600 - 1);
        var before = await owner.StatusAsync();
        Assert.Equal((Jan15, false), (before.Today, before.NeedsGoal));

        owner.Advance(1);

        var after = await owner.StatusAsync();
        Assert.Equal((Jan15.AddDays(1), true, true), (after.Today, after.NeedsGoal, after.LastGoal!.IsAchieved));
    }

    [DatabaseTheory]
    [InlineData(2_000_000, true, 3_000_000)]
    [InlineData(2_000_001, false, 2_999_999)]
    public async Task Kas_akhir_target_hanya_dari_kas_nyata_sampai_tanggal_target(int spent, bool isAchieved, int finalCash)
    {
        var owner = await Owner.CreateAsync();
        var expense = await owner.AddForecastAsync(CashDirection.Out, 1_000_000m, Jan12);
        var late = await owner.AddForecastAsync(CashDirection.In, 9_000_000m, Jan15.AddDays(1));
        owner.GoTo(Jan20);

        var waiting = await owner.StatusAsync();
        Assert.Equal((false, true), (waiting.NeedsGoal, waiting.IsGoalWaiting));
        Assert.Equal(409, (await owner.SetGoalAsync(Jan20)).StatusCode);
        Assert.Null((await owner.HappenedAsync(expense, spent, Jan15)).Error);
        // Uang ini masuk setelah tanggal target, jadi tidak menolong target lama.
        Assert.Null((await owner.HappenedAsync(late, 9_000_000m, Jan15.AddDays(1))).Error);

        var status = await owner.StatusAsync();

        Assert.Equal((true, false), (status.NeedsGoal, status.IsGoalWaiting));
        Assert.Equal((isAchieved, (decimal)finalCash, Jan15), (status.LastGoal!.IsAchieved, status.LastGoal.FinalCash, status.LastGoal.TargetDate));
        var goal = await owner.UseAsync(db => db.CashGoals.SingleAsync());
        Assert.Equal((isAchieved ? CashGoalStatus.Achieved : CashGoalStatus.Missed, (decimal?)finalCash), (goal.Status, goal.FinalCash));
        Assert.NotNull(goal.ClosedAt);
    }

    [DatabaseFact]
    public async Task Perkiraan_setelah_tanggal_target_tidak_menahan_dan_tidak_mengubah_hasil()
    {
        var owner = await Owner.CreateAsync();
        var late = await owner.AddForecastAsync(CashDirection.Out, 4_000_000m, Jan15.AddDays(1));
        owner.GoTo(Jan20);

        var status = await owner.StatusAsync();

        Assert.Equal((true, 5_000_000m), (status.NeedsGoal, status.LastGoal!.FinalCash));
        Assert.Equal([late], status.PastForecasts.Select(f => f.Id));
    }

    [DatabaseFact]
    public async Task Setelah_target_selesai_agen_berhenti_sampai_ada_target_baru()
    {
        var owner = await Owner.CreateAsync();
        await owner.AddPlanAsync(PlanStatus.Executed);
        owner.GoTo(Jan20);
        await owner.StatusAsync();
        await owner.UseAsync(async db =>
        {
            var agent = TestDatabase.Service(db, new FakeLlm(), clock: new ManualClock(new DateTimeOffset(2027, 1, 20, 5, 0, 0, TimeSpan.Zero)));
            Assert.NotEqual(200, (await agent.StartAsync(AgentRunTrigger.Manual, default)).StatusCode);
            return 0;
        });

        Assert.Equal(400, (await owner.SetGoalAsync(Jan20.AddDays(-1))).StatusCode);
        Assert.Null((await owner.SetGoalAsync(Jan20.AddDays(9), 6_000_000m, " Bayar supplier ")).Error);

        var goals = await owner.UseAsync(db => db.CashGoals.OrderBy(g => g.TargetDate).ToListAsync());
        Assert.Equal([CashGoalStatus.Achieved, CashGoalStatus.Active], goals.Select(g => g.Status));
        Assert.Equal(("Bayar supplier", 6_000_000m, null), (goals[1].Description, goals[1].MinimumCash, goals[1].FinalCash));
        Assert.Equal(5_000_000m, await owner.CashAtTargetAsync());
        // Rencana target lama tidak ikut tampil di target baru.
        Assert.Empty(await owner.PlansAsync());
        Assert.True(owner.Rechecks.IsPending(owner.Business));
    }

    [DatabaseFact]
    public async Task Mengubah_target_membatalkan_rencana_yang_belum_dijalankan()
    {
        var owner = await Owner.CreateAsync();
        var executed = await owner.AddPlanAsync(PlanStatus.Executed);
        var rejected = await owner.AddPlanAsync(PlanStatus.Rejected);
        var proposed = await owner.AddPlanAsync(PlanStatus.Proposed);

        Assert.Equal(400, (await owner.SetGoalAsync(Jan20, -1)).StatusCode);
        Assert.Equal(PlanStatus.Proposed, await owner.UseAsync(db => db.Plans.Where(p => p.Id == proposed).Select(p => p.Status).SingleAsync()));
        Assert.Null((await owner.SetGoalAsync(Jan20, 4_000_000m)).Error);

        var plans = await owner.UseAsync(db => db.Plans.ToDictionaryAsync(p => p.Id, p => p.Status));
        Assert.Equal((PlanStatus.Executed, PlanStatus.Rejected, PlanStatus.Superseded), (plans[executed], plans[rejected], plans[proposed]));
        var goal = await owner.UseAsync(db => db.CashGoals.SingleAsync());
        Assert.Equal((Jan20, 4_000_000m, CashGoalStatus.Active), (goal.TargetDate, goal.MinimumCash, goal.Status));
        Assert.True(owner.Rechecks.IsPending(owner.Business));
    }

    [DatabaseFact]
    public async Task Keadaan_demo_memakai_tanggal_data_dan_tidak_pernah_meminta_target_baru()
    {
        var demo = await Owner.CreateAsync(isDemo: true);
        demo.GoTo(new DateOnly(2030, 1, 1));

        var status = await demo.StatusAsync();

        Assert.Equal((true, null, Jan10, false, false), (status.IsDemo, status.TimeZone, status.Today, status.NeedsGoal, status.IsGoalWaiting));
        Assert.Empty(status.PastForecasts);
        Assert.Equal(CashGoalStatus.Active, await demo.UseAsync(db => db.CashGoals.Select(g => g.Status).SingleAsync()));
    }

    [Theory]
    [InlineData(DataChange.ForecastHappened, "perkiraan kas yang sudah terjadi")]
    [InlineData(DataChange.ForecastMoved, "perkiraan kas yang pindah tanggal")]
    [InlineData(DataChange.ForecastRemoved, "perkiraan kas yang dihapus")]
    [InlineData(DataChange.GoalChanged, "target baru")]
    public void Log_menyebut_penyebab_pemeriksaan(DataChange change, string cause)
    {
        var output = JsonSerializer.SerializeToElement(new { penyebab = change.ToString() });

        Assert.Equal($"Agen memeriksa ulang karena ada {cause}.", StepSummary.Of(AgentService.DataChangedStep, output, output, null));
    }
}
