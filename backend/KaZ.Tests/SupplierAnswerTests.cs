using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Jawaban supplier yang dicatat pemilik. Rencana awalnya selalu mencapai tepat Rp1.000.000 pada 25 Januari.</summary>
public class SupplierAnswerTests
{
    private const decimal PoA = 12_000_000m, PoB = 6_000_000m;
    private static readonly DateOnly Jan10 = new(2027, 1, 10), Jan20 = new(2027, 1, 20), Jan22 = new(2027, 1, 22), Jan25 = new(2027, 1, 25), Feb2 = new(2027, 2, 2);
    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse> Postpone = Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("POSTPONE_PO", 6, "2027-02-01"));
    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse> Half = Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("PARTIAL_PAY_PO", 12, "2027-02-01"));

    private sealed class Owner(Guid business)
    {
        private readonly ManualClock _clock = new(new DateTimeOffset(2027, 1, 10, 3, 0, 0, TimeSpan.Zero));

        public Guid Business => business;
        public RecheckQueue Rechecks { get; } = TestDatabase.Rechecks();

        public async Task<T> UseAsync<T>(Func<AppDbContext, Task<T>> work)
        {
            await using var db = TestDatabase.Create(business);
            return await work(db);
        }

        private CashDataRepository Cash(AppDbContext db) => new(db, _clock);
        private AgentService Agent(AppDbContext db, FakeLlm? llm = null) => TestDatabase.Service(db, llm ?? new FakeLlm(), clock: _clock);

        /// <summary>Usaha dengan rencana yang sudah dijalankan. Yang dikembalikan adalah aksi PO-nya.</summary>
        public static async Task<(Owner Owner, PlanActionResponse Action)> CreateAsync(
            Func<IReadOnlyList<LlmMessage>, LlmResponse> submit, bool isReal = false)
        {
            var owner = new Owner(isReal ? await TestDatabase.CreateRealBusinessAsync() : await TestDatabase.CreateBusinessAsync());
            var plan = await owner.UseAsync(async db => (await owner.Agent(db, new FakeLlm(Call("cari_piutang"), Call("cari_po"), submit))
                .RunAsync(AgentRunTrigger.Manual, default)).Value!.Plan!);
            await owner.UseAsync(async db =>
            {
                var approvals = new ApprovalService(new ApprovalRepository(db), new AgentRepository(db, owner.Cash(db)));
                foreach (var action in plan.Actions) Assert.Null((await approvals.ApproveAsync(action.Id, action.ContentHash!, default)).Error);
                Assert.Null((await approvals.ExecuteAsync(plan.Id, default)).Error);
                return true;
            });
            return (owner, plan.Actions.Single(a => a.Type != PlanActionType.CollectInvoice));
        }

        public Task<ServiceResult<SupplierAnswerResponse>> AnswerAsync(Guid action, DateOnly? date) => UseAsync(db =>
            new SupplierAnswerService(new SupplierAnswerRepository(db), new AgentRepository(db, Cash(db)), Cash(db), Rechecks).AnswerAsync(action, date, default));

        public async Task<PlanResponse> PlanAsync() => (await UseAsync(db => Agent(db).GetPlansAsync(default)))[0];
        public async Task<PlanActionResponse> ActionAsync(Guid id) => (await PlanAsync()).Actions.Single(a => a.Id == id);
        public Task<AgentContext> ContextAsync() => UseAsync(async db => (await new AgentRepository(db, Cash(db)).GetContextAsync(default))!);
        public async Task<PurchaseOrderResponse> PoAsync(decimal amount) =>
            (await UseAsync(db => new PurchaseOrderService(new PurchaseOrderRepository(db), Cash(db)).GetAllAsync(default))).Single(p => p.Amount == amount);
        public Task<RecheckResult> RecheckAsync(DataChange change) => UseAsync(db => Agent(db).RecheckAsync(change, default));

        public Task<ServiceResult<CreatedResponse>> SetGoalAsync(DateOnly date, decimal minimum) => UseAsync(db => new GoalService(
            new DataEntryRepository(db), Cash(db), _clock, TestDatabase.Rechecks(), Options.Create(TestDatabase.RealLimits())).SetGoalAsync(new("Target baru", date, minimum), default));

        public Task<ServiceResult<PaymentResponse>> PayPoAsync(Guid id, decimal amount, decimal remaining) =>
            UseAsync(db => TestDatabase.Payments(db, business).PayPurchaseOrderAsync(id, new(amount, remaining), default));

        /// <summary>Menutup target lama dan membuat target baru, seperti setelah tanggalnya lewat.</summary>
        public async Task ReplaceGoalAsync(DateOnly date, decimal minimum)
        {
            await UseAsync(db => db.CashGoals.ExecuteUpdateAsync(s => s.SetProperty(g => g.Status, CashGoalStatus.Achieved)));
            Assert.Null((await SetGoalAsync(date, minimum)).Error);
        }
    }

    [DatabaseFact]
    public async Task Setuju_menunda_mengubah_tanggal_po_menjadi_pasti()
    {
        var (owner, action) = await Owner.CreateAsync(Postpone);
        var before = await owner.ContextAsync();
        Assert.Equal(action.Id, (await owner.PoAsync(PoB)).SupplierRequest!.ActionId);

        Assert.Null((await owner.AnswerAsync(action.Id, Feb2)).Error);

        var po = await owner.PoAsync(PoB);
        Assert.Equal([new PaymentDueResponse(Feb2, PoB)], po.Schedule);
        Assert.Equal((true, false, null), (po.IsScheduleAgreed, po.CanPostpone, po.SupplierRequest));
        var after = await owner.ContextAsync();
        var (was, now) = (PlanPolicy.Simulate(before, []).Projection!, PlanPolicy.Simulate(after, []).Projection!);
        Assert.Equal((1_000_000m, 1_000_000m), (was.AtTarget.Cash, now.AtTarget.Cash));
        Assert.Equal(was.AtTarget.CertainCash + PoB, now.AtTarget.CertainCash);
        Assert.Equal(-PoB, now.Days.Single(d => d.Date == Feb2).CertainCash - now.Days.Single(d => d.Date == Feb2.AddDays(-1)).CertainCash);
        // Pengaruhnya sudah pindah ke jadwal PO, jadi tidak dihitung dua kali di kartu aksinya.
        var shown = await owner.ActionAsync(action.Id);
        Assert.Equal((SupplierAnswer.Agreed, Feb2, 0m, CashCertainty.Certain, false),
            (shown.SupplierAnswer, shown.Date, shown.CashImpact, shown.Certainty, shown.IsExpected));
        Assert.True(owner.Rechecks.IsPending(owner.Business));
    }

    [DatabaseFact]
    public async Task Setuju_separuh_membuat_dua_jadwal_bayar()
    {
        var (owner, action) = await Owner.CreateAsync(Half);

        Assert.Null((await owner.AnswerAsync(action.Id, Feb2)).Error);

        var po = await owner.PoAsync(PoA);
        Assert.Equal([new PaymentDueResponse(Jan20, 6_000_000m), new PaymentDueResponse(Feb2, 6_000_000m)], po.Schedule);
        Assert.Equal(1_000_000m, (await owner.PlanAsync()).Cash!.AtTarget);
        // Pembayaran menutup jadwal yang paling dekat lebih dulu.
        Assert.Null((await owner.PayPoAsync(po.Id, 2_000_000m, PoA)).Error);
        Assert.Equal([new PaymentDueResponse(Jan20, 4_000_000m), new PaymentDueResponse(Feb2, 6_000_000m)], (await owner.PoAsync(PoA)).Schedule);
        Assert.Null((await owner.PayPoAsync(po.Id, 5_000_000m, 10_000_000m)).Error);
        Assert.Equal([new PaymentDueResponse(Feb2, 5_000_000m)], (await owner.PoAsync(PoA)).Schedule);
    }

    [DatabaseFact]
    public async Task Menolak_membatalkan_hitungan_dan_memicu_pemeriksaan()
    {
        var (owner, action) = await Owner.CreateAsync(Postpone);

        Assert.Null((await owner.AnswerAsync(action.Id, null)).Error);

        var plan = await owner.PlanAsync();
        Assert.Equal(-5_000_000m, plan.Cash!.AtTarget);
        var shown = plan.Actions.Single(a => a.Id == action.Id);
        Assert.Equal((SupplierAnswer.Refused, 0m, false), (shown.SupplierAnswer, shown.CashImpact, shown.IsExpected));
        Assert.Equal([new PaymentDueResponse(Jan22, PoB)], (await owner.PoAsync(PoB)).Schedule);
        var context = await owner.ContextAsync();
        Assert.Contains("ditolak", PlanPolicy.Evaluate(context, [new() { Type = PlanActionType.PostponePo, TargetId = action.TargetId, Date = Feb2 }]).Error);
        Assert.True(owner.Rechecks.IsPending(owner.Business));
        Assert.Equal(RecheckResult.Started, await owner.RecheckAsync(DataChange.SupplierAnswered));
    }

    [DatabaseFact]
    public async Task Jawaban_bersamaan_hanya_tercatat_sekali()
    {
        var (owner, action) = await Owner.CreateAsync(Postpone);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => owner.AnswerAsync(action.Id, i % 2 == 0 ? Feb2 : null)));

        var saved = Assert.Single(results, r => r.Error is null).Value!;
        Assert.All(results.Where(r => r.Error is not null), r => Assert.Equal(409, r.StatusCode));
        Assert.Equal(saved.Answer, (await owner.ActionAsync(action.Id)).SupplierAnswer);
        Assert.Equal(saved.Answer == SupplierAnswer.Agreed ? Feb2 : Jan22, Assert.Single((await owner.PoAsync(PoB)).Schedule).Date);
    }

    [DatabaseFact]
    public async Task Jawaban_yang_tidak_sah_ditolak()
    {
        var (owner, action) = await Owner.CreateAsync(Postpone);
        var (stranger, _) = await Owner.CreateAsync(Postpone);
        var collect = (await owner.PlanAsync()).Actions.Single(a => a.Type == PlanActionType.CollectInvoice);

        Assert.Equal(404, (await stranger.AnswerAsync(action.Id, Feb2)).StatusCode);
        Assert.Equal(409, (await owner.AnswerAsync(collect.Id, Feb2)).StatusCode);
        Assert.Equal(400, (await owner.AnswerAsync(action.Id, Jan22)).StatusCode);
        Assert.Equal(400, (await owner.AnswerAsync(action.Id, Jan10.AddDays(-1))).StatusCode);
        Assert.Equal(400, (await owner.AnswerAsync(action.Id, Jan10.AddDays(366))).StatusCode);
        await owner.UseAsync(db => db.PlanActions.Where(a => a.Id == action.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, PlanActionStatus.Approved)));
        Assert.Equal(409, (await owner.AnswerAsync(action.Id, Feb2)).StatusCode);
        await owner.UseAsync(db => db.PlanActions.Where(a => a.Id == action.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, PlanActionStatus.Executed)));
        Assert.Null((await owner.PayPoAsync(action.TargetId, PoB, PoB)).Error);
        Assert.Equal(409, (await owner.AnswerAsync(action.Id, Feb2)).StatusCode);

        Assert.False(owner.Rechecks.IsPending(owner.Business));
        Assert.Null((await owner.ActionAsync(action.Id)).SupplierAnswer);
    }

    [DatabaseTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Kesepakatan_tetap_berlaku_setelah_target_berganti(bool isAnsweredBefore)
    {
        var (owner, action) = await Owner.CreateAsync(Postpone, isReal: true);
        if (isAnsweredBefore) Assert.Null((await owner.AnswerAsync(action.Id, Feb2)).Error);
        await owner.ReplaceGoalAsync(Jan25, 0);
        // Jawaban yang terlambat tetap bisa dicatat dari daftar PO.
        if (!isAnsweredBefore) Assert.Null((await owner.AnswerAsync((await owner.PoAsync(PoB)).SupplierRequest!.ActionId, Feb2)).Error);

        var context = await owner.ContextAsync();

        Assert.Equal([new PaymentDueResponse(Feb2, PoB)], (await owner.PoAsync(PoB)).Schedule);
        Assert.Equal(-6_000_000m, PlanPolicy.Simulate(context, []).Projection!.AtTarget.Cash);
        Assert.Contains("disepakati", PlanPolicy.Evaluate(context, [new() { Type = PlanActionType.PostponePo, TargetId = action.TargetId, Date = Feb2.AddDays(5) }]).Error);
    }

    [DatabaseFact]
    public async Task Penolakan_hanya_berlaku_untuk_target_yang_sama()
    {
        var (owner, action) = await Owner.CreateAsync(Postpone, isReal: true);
        Assert.Null((await owner.AnswerAsync(action.Id, null)).Error);
        var again = new ProposedAction { Type = PlanActionType.PostponePo, TargetId = action.TargetId, Date = Feb2 };
        // Mengubah tanggal atau minimum target yang sama tidak menghapus penolakan.
        Assert.Null((await owner.SetGoalAsync(Jan25, 500_000m)).Error);
        Assert.NotNull(PlanPolicy.Evaluate(await owner.ContextAsync(), [again]).Error);

        await owner.ReplaceGoalAsync(Jan25, 0);

        Assert.Null(PlanPolicy.Evaluate(await owner.ContextAsync(), [again]).Error);
    }
}
