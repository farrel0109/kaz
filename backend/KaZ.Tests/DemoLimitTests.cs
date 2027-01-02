using System.Net;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Batas pemakaian, pembersihan sesi, dan run yang terputus saat server mati.</summary>
public class DemoLimitTests
{
    private static async Task<ServiceResult<KaZ.Api.Contracts.AgentRunStartedResponse>> StartAsync(Guid business, DemoOptions options)
    {
        await using var db = TestDatabase.Create(business);
        return await TestDatabase.Service(db, new FakeLlm(), options).StartAsync(AgentRunTrigger.Manual, default);
    }

    private static async Task FinishRunsAsync(Guid business)
    {
        await using var db = TestDatabase.Create(business);
        await db.AgentRuns.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, AgentRunStatus.Completed));
    }

    [DatabaseFact]
    public async Task Sesi_berhenti_setelah_batas_jalan_agen_dan_usulan_aturan_tidak_dihitung()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var options = TestDatabase.Limits(runsPerSession: 2);
        await using (var db = TestDatabase.Create(business))
        {
            db.AgentRuns.Add(new AgentRun
            {
                Id = Guid.NewGuid(), BusinessId = business, GoalId = (await db.CashGoals.SingleAsync()).Id,
                Trigger = AgentRunTrigger.RuleProposal, Status = AgentRunStatus.Completed, StartedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }
        for (var i = 0; i < 2; i++)
        {
            Assert.Null((await StartAsync(business, options)).Error);
            await FinishRunsAsync(business);
        }

        var third = await StartAsync(business, options);
        var other = await StartAsync(await TestDatabase.CreateBusinessAsync(), options);

        Assert.Equal(429, third.StatusCode);
        Assert.Contains("2 kali jalan agen", third.Error);
        Assert.Null(other.Error);
        await using var after = TestDatabase.Create(business);
        Assert.Equal(3, await after.AgentRuns.CountAsync());
        Assert.False(await after.AgentRuns.AnyAsync(r => r.Status == AgentRunStatus.Running));
    }

    [DatabaseFact]
    public async Task Batas_harian_yang_habis_tidak_meninggalkan_run()
    {
        var business = await TestDatabase.CreateBusinessAsync();

        var result = await StartAsync(business, TestDatabase.Limits(runsPerDay: 0));

        Assert.Equal(429, result.StatusCode);
        Assert.Contains("hari ini sudah habis", result.Error);
        await using var db = TestDatabase.Create(business);
        Assert.False(await db.AgentRuns.AnyAsync());
    }

    [DatabaseFact]
    public async Task Batas_harian_tidak_terlewati_oleh_permintaan_bersamaan_dan_dihitung_per_hari()
    {
        await TestDatabase.CreateBusinessAsync();
        // Hari acak di masa lalu, supaya tidak memakai hitungan test lain.
        var day = new DateOnly(1000, 1, 1).AddDays(Random.Shared.Next(300_000));

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => UseAsync(day)));

        Assert.Equal(3, results.Count(isAllowed => isAllowed));
        Assert.True(await UseAsync(day.AddDays(1)));

        static async Task<bool> UseAsync(DateOnly day)
        {
            await using var db = TestDatabase.Create(null);
            return await new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)).TryUseDailyRunAsync(day, 3, null, default);
        }
    }

    [DatabaseFact]
    public async Task Pembersihan_hanya_menghapus_sesi_demo_yang_kedaluwarsa_beserta_semua_datanya()
    {
        var expired = await CreateFilledBusinessAsync(DateTimeOffset.UtcNow.AddMinutes(-1));
        var active = await CreateFilledBusinessAsync(DateTimeOffset.UtcNow.AddHours(1));
        var permanent = await CreateFilledBusinessAsync(null);
        var real = await CreateFilledBusinessAsync(null, isDemo: false);
        var running = await CreateFilledBusinessAsync(DateTimeOffset.UtcNow.AddMinutes(-1));
        Assert.Null((await StartAsync(running, TestDatabase.Limits())).Error);
        // Setiap tabel harus terisi. Tabel baru yang lupa dibersihkan akan membuat test ini gagal.
        Assert.All(await CountRowsAsync(expired), t => Assert.True(t.Count > 0, t.Table));

        await using (var db = TestDatabase.Create(null))
            Assert.True(await new BusinessRepository(db).DeleteExpiredAsync(DateTimeOffset.UtcNow, default) >= 1);

        Assert.All(await CountRowsAsync(expired), t => Assert.Equal((t.Table, 0), t));
        foreach (var kept in new[] { active, permanent, real, running })
            Assert.All(await CountRowsAsync(kept), t => Assert.True(t.Count > 0, t.Table));
    }

    internal static async Task<Guid> CreateFilledBusinessAsync(DateTimeOffset? expiresAt, bool isDemo = true)
    {
        var business = isDemo ? await TestDatabase.CreateBusinessAsync() : await TestDatabase.CreateRealBusinessAsync();
        await using var db = TestDatabase.Create(business);
        var goal = await db.CashGoals.SingleAsync();
        var run = new AgentRun { Id = Guid.NewGuid(), BusinessId = business, GoalId = goal.Id, Status = AgentRunStatus.Completed, StartedAt = DateTimeOffset.UtcNow };
        var plan = new Plan { Id = Guid.NewGuid(), BusinessId = business, GoalId = goal.Id, Version = 1, Explanation = "" };
        var action = new PlanAction
        {
            Id = Guid.NewGuid(), BusinessId = business, PlanId = plan.Id, TargetId = Guid.NewGuid(), Payload = "{}", IdempotencyKey = $"{plan.Id:N}-000"
        };
        db.AddRange(run, plan, action,
            new AgentStep { Id = Guid.NewGuid(), BusinessId = business, RunId = run.Id, StepNo = 1, ToolName = "x", Input = "{}", Output = "{}" },
            new Approval { Id = Guid.NewGuid(), BusinessId = business, ActionId = action.Id, PayloadHash = "x", DecidedAt = DateTimeOffset.UtcNow },
            new OutboundMessage { Id = Guid.NewGuid(), BusinessId = business, ActionId = action.Id, Recipient = "x", Body = "x", SentAt = DateTimeOffset.UtcNow },
            new InboundMessage { Id = Guid.NewGuid(), BusinessId = business, InvoiceId = (await db.Invoices.FirstAsync()).Id, Body = "x" },
            new ChatMessage { Id = Guid.NewGuid(), BusinessId = business, SentAt = DateTimeOffset.UtcNow },
            new OwnerRule
            {
                Id = Guid.NewGuid(), BusinessId = business, CustomerId = (await db.Customers.FirstAsync()).Id, Reason = "x", ValidUntil = goal.TargetDate
            });
        (await db.Businesses.SingleAsync()).ExpiresAt = expiresAt;
        await db.SaveChangesAsync();
        return business;
    }

    internal static async Task<List<(string Table, int Count)>> CountRowsAsync(Guid business)
    {
        await using var db = TestDatabase.Create(business);
        var counts = new List<(string, int)> { ("businesses", await db.Businesses.CountAsync()) };
        foreach (var type in db.Model.GetEntityTypes().Where(e => typeof(IBusinessOwned).IsAssignableFrom(e.ClrType)))
        {
            var rows = (IQueryable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), [])!.MakeGenericMethod(type.ClrType).Invoke(db, null)!;
            counts.Add((type.GetTableName()!, await rows.CountAsync()));
        }
        return counts;
    }

    [DatabaseFact]
    public async Task Run_yang_terputus_saat_server_mati_ditandai_gagal_dan_bisa_dicoba_lagi()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var runId = (await StartAsync(business, TestDatabase.Limits())).Value!.RunId;
        await using var db = TestDatabase.Create(business);
        // Waktu mulai dibuat sangat lama, supaya batasnya tidak mengenai run milik test lain.
        await db.AgentRuns.ExecuteUpdateAsync(s => s.SetProperty(r => r.StartedAt, new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero)));

        await using (var startup = TestDatabase.Create(null))
            Assert.True(await new AgentRepository(startup, new CashDataRepository(startup, TimeProvider.System))
                .FailInterruptedRunsAsync(new DateTimeOffset(2002, 1, 1, 0, 0, 0, TimeSpan.Zero), default) >= 1);

        var service = TestDatabase.Service(db, new FakeLlm());
        var run = await service.GetRunAsync(runId, default);
        Assert.Equal((AgentRunStatus.Failed, true), (run!.Status, run.CanRetry));
        Assert.Contains("coba lagi", run.Message);
        Assert.NotNull(run.FinishedAt);
        Assert.Null((await StartAsync(business, TestDatabase.Limits())).Error);
    }

    [Theory]
    [InlineData("203.0.113.7", "::ffff:203.0.113.7", true)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    public void Batas_sesi_mengenali_jaringan_yang_sama(string first, string second, bool isSame) =>
        Assert.Equal(isSame, SessionRateLimit.KeyOf(IPAddress.Parse(first)) == SessionRateLimit.KeyOf(IPAddress.Parse(second)));
}
