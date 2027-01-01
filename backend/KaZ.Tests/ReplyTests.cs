using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Langkah 4 dan 5 urutan demo: Toko X mundur ke 28 Januari, lalu agen menyusun rencana 3.</summary>
public class ReplyTests
{
    private const string Reply = "Maaf, Toko X baru bisa tanggal 28";
    private static readonly DateOnly Jan28 = new(2027, 1, 28);

    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse>[] Rencana2 =
    [
        Call("cari_piutang"), Call("cari_po"),
        Submit(("COLLECT_INVOICE", 7, "2027-01-24"), ("POSTPONE_PO", 6, "2027-01-27"))
    ];

    private static readonly Func<IReadOnlyList<LlmMessage>, LlmResponse>[] Rencana3 =
        [Call("proyeksi_kas"), Call("cari_po"), Submit(("PARTIAL_PAY_PO", 12, "2027-01-27"))];

    private Guid _business;

    private async Task<T> UseAsync<T>(FakeLlm llm, Func<AppDbContext, AgentService, ReplyService, Task<T>> work, Guid? business = null, DemoOptions? limits = null)
    {
        await using var db = TestDatabase.Create(business ?? _business);
        var agent = TestDatabase.Service(db, llm, limits);
        return await work(db, agent, new ReplyService(
            new ReplyRepository(db), new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)), agent, new PromiseProposer(llm)));
    }

    private Task<List<PlanResponse>> PlansAsync() => UseAsync(new FakeLlm(), (_, agent, _) => agent.GetPlansAsync(default));

    /// <summary>Rencana 2 sudah dijalankan: pesan ke Toko X dan Supplier B terkirim.</summary>
    private async Task<PlanResponse> ExecutePlan2Async()
    {
        _business = await TestDatabase.CreateBusinessAsync();
        var plan = (await UseAsync(new FakeLlm(Rencana2), (_, agent, _) => agent.RunAsync(AgentRunTrigger.Manual, default))).Value!.Plan!;
        await ApproveAndExecuteAsync(plan);
        return (await PlansAsync())[0];
    }

    private async Task<ExecutionResponse> ApproveAndExecuteAsync(PlanResponse plan)
    {
        await using var db = TestDatabase.Create(_business);
        var approvals = new ApprovalService(new ApprovalRepository(db), new AgentRepository(db, new CashDataRepository(db, TimeProvider.System)));
        foreach (var action in plan.Actions) Assert.Null((await approvals.ApproveAsync(action.Id, action.ContentHash!, default)).Error);
        var result = await approvals.ExecuteAsync(plan.Id, default);
        Assert.Null(result.Error);
        return result.Value!;
    }

    private static PlanActionResponse TokoX(PlanResponse plan) => plan.Actions.Single(a => a.TargetName == "Toko X");

    private Task<ServiceResult<ReplyProposalResponse>> ReadAsync(PlanActionResponse action, FakeLlm llm, Guid? business = null) =>
        UseAsync(llm, (_, _, replies) => replies.ReadAsync(action.Id, Reply, default), business);

    private Task<ServiceResult<PromiseResponse>> ConfirmAsync(Guid messageId, DateOnly date, Guid? business = null) =>
        UseAsync(new FakeLlm(), (_, _, replies) => replies.ConfirmAsync(messageId, date, default), business);

    private static FakeLlm Promise(string date) => new(Call("usulkan_janji_bayar", new { tanggal_janji = date }));

    private Task<DateOnly?> PromisedDateAsync() =>
        UseAsync(new FakeLlm(), (db, _, _) => db.Invoices.Where(i => i.Amount == 7_000_000m).Select(i => i.PromisedDate).SingleAsync());

    private async Task<PlanResponse> RunPlan3Async(Guid runId, FakeLlm llm)
    {
        await UseAsync(llm, async (_, agent, _) => { await agent.ExecuteAsync(runId, default); return true; });
        return (await PlansAsync())[0];
    }

    [DatabaseFact]
    public async Task Toko_x_mundur_ke_28_januari_menghasilkan_rencana_3_di_atas_pesan_yang_sudah_terkirim()
    {
        var plan2 = await ExecutePlan2Async();
        Assert.Equal(1_000_000m, plan2.Cash!.AtTarget);

        var proposal = (await ReadAsync(TokoX(plan2), Promise("2027-01-28"))).Value!;
        Assert.Equal((Jan28, true), (proposal.PromisedDate, proposal.FromLlm));
        // Usulan LLM belum berlaku sampai pemilik mengonfirmasi.
        Assert.Null(await PromisedDateAsync());

        var promise = (await ConfirmAsync(proposal.Id, Jan28)).Value!;
        var updated = (await PlansAsync())[0];
        Assert.Equal((-6_000_000m, CashStatus.Short), (updated.Cash!.AtTarget, updated.Cash.Status));
        Assert.Equal((Jan28, Jan28, 0m, CashCertainty.Promised),
            (TokoX(updated).Date, TokoX(updated).PromisedDate, TokoX(updated).CashImpact, TokoX(updated).Certainty));

        var llm = new FakeLlm(Rencana3);
        var plan3 = await RunPlan3Async(promise.RunId!.Value, llm);

        var action = Assert.Single(plan3.Actions);
        Assert.Equal((2, PlanStatus.Proposed, 0m, -6_000_000m), (plan3.Version, plan3.Status, plan3.Cash!.AtTarget, plan3.CashBefore));
        Assert.Equal((PlanActionType.PartialPayPo, 6_000_000m, false), (action.Type, action.CashImpact, action.IsOptional));
        Assert.Contains(plan3.Cash.Warnings, w => w.Contains("Tanpa cadangan"));
        Assert.Contains("sudah dijalankan", llm.Sent[0]);

        Assert.Equal(1, (await ApproveAndExecuteAsync(plan3)).MessageCount);
        var plans = await PlansAsync();
        Assert.Equal([PlanStatus.Executed, PlanStatus.Executed], plans.Select(p => p.Status));
        // Tiga pesan untuk tiga aksi: Supplier B tidak dihubungi dua kali.
        Assert.Equal(["Supplier A", "Supplier B", "Toko X"],
            await UseAsync(new FakeLlm(), (db, _, _) => db.OutboundMessages.Select(m => m.Recipient).Order().ToListAsync()));
        Assert.Equal(409, (await UseAsync(new FakeLlm(), (_, agent, _) => agent.StartAsync(AgentRunTrigger.Manual, default))).StatusCode);
    }

    [DatabaseFact]
    public async Task Agen_tidak_bisa_mengulang_aksi_yang_pesannya_sudah_dikirim()
    {
        var proposal = (await ReadAsync(TokoX(await ExecutePlan2Async()), Promise("2027-01-28"))).Value!;
        var runId = (await ConfirmAsync(proposal.Id, Jan28)).Value!.RunId!.Value;

        var plan = await RunPlan3Async(runId, new FakeLlm([
            Call("cari_piutang"), Call("cari_po"), Submit(("POSTPONE_PO", 6, "2027-02-10"), ("PARTIAL_PAY_PO", 12, "2027-01-27")), .. Rencana3[1..]]));

        Assert.Equal(PlanActionType.PartialPayPo, Assert.Single(plan.Actions).Type);
        var steps = await UseAsync(new FakeLlm(), (_, agent, _) => agent.GetRunAsync(runId, default));
        Assert.Contains(steps!.Steps, s => s.Output.GetRawText().Contains("sudah dikirim dan sudah dihitung"));
    }

    [DatabaseFact]
    public async Task Janji_sebelum_target_tersimpan_tanpa_rencana_baru()
    {
        var proposal = (await ReadAsync(TokoX(await ExecutePlan2Async()), Promise("2027-01-22"))).Value!;

        var promise = (await ConfirmAsync(proposal.Id, new DateOnly(2027, 1, 22))).Value!;

        Assert.Null(promise.RunId);
        Assert.Contains("masih tercapai", promise.Message);
        var plan = (await PlansAsync())[0];
        Assert.Equal((1_000_000m, CashCertainty.Promised, 7_000_000m), (plan.Cash!.AtTarget, TokoX(plan).Certainty, TokoX(plan).CashImpact));
    }

    [DatabaseFact]
    public async Task Janji_melewati_masa_proyeksi_tidak_dihitung_sebagai_kas()
    {
        var proposal = (await ReadAsync(TokoX(await ExecutePlan2Async()), Promise("2027-06-01"))).Value!;

        Assert.NotNull((await ConfirmAsync(proposal.Id, new DateOnly(2027, 6, 1))).Value!.RunId);

        var plan = (await PlansAsync())[0];
        Assert.Equal((-6_000_000m, 0m), (plan.Cash!.AtTarget, TokoX(plan).CashImpact));
    }

    [DatabaseTheory]
    [InlineData("", true)]
    [InlineData("2027-01-05", false)]
    [InlineData("tanggal 28", false)]
    public async Task Tanggal_yang_tidak_jelas_diserahkan_ke_pemilik(string fromLlm, bool isAnswered)
    {
        var action = TokoX(await ExecutePlan2Async());

        var proposal = (await ReadAsync(action, Promise(fromLlm))).Value!;

        Assert.Equal((null, isAnswered), (proposal.PromisedDate, proposal.FromLlm));
        Assert.Equal(400, (await ConfirmAsync(proposal.Id, new DateOnly(2027, 1, 9))).StatusCode);
        Assert.Null(await PromisedDateAsync());
        Assert.Null((await ConfirmAsync(proposal.Id, Jan28)).Error);
        Assert.Equal(Jan28, await PromisedDateAsync());
        Assert.Equal(409, (await ConfirmAsync(proposal.Id, new DateOnly(2027, 1, 20))).StatusCode);
        Assert.Equal(Jan28, await PromisedDateAsync());
    }

    [DatabaseFact]
    public async Task Balasan_tetap_bisa_dicatat_jika_llm_gagal_dan_namanya_disamarkan()
    {
        var action = TokoX(await ExecutePlan2Async());
        var llm = Promise("2027-01-28");

        Assert.False((await ReadAsync(action, new FakeLlm(Fail("429")))).Value!.FromLlm);
        await ReadAsync(action, llm);

        Assert.Contains("baru bisa tanggal 28", llm.Sent[0]);
        Assert.DoesNotContain("Toko X", llm.Sent[0]);
        Assert.Equal([Reply, Reply], await UseAsync(llm, (db, _, _) => db.InboundMessages.Select(m => m.Body).ToListAsync()));
    }

    [DatabaseFact]
    public async Task Balasan_hanya_untuk_tagihan_yang_pesannya_sudah_dikirim_di_usaha_sendiri()
    {
        _business = await TestDatabase.CreateBusinessAsync();
        var proposed = (await UseAsync(new FakeLlm(Rencana2), (_, agent, _) => agent.RunAsync(AgentRunTrigger.Manual, default))).Value!.Plan!;
        Assert.Equal(409, (await ReadAsync(TokoX(proposed), Promise("2027-01-28"))).StatusCode);

        await ApproveAndExecuteAsync(proposed);
        var other = await TestDatabase.CreateBusinessAsync();
        Assert.Equal(409, (await ReadAsync(proposed.Actions.Single(a => a.TargetName == "Supplier B"), Promise("2027-01-28"))).StatusCode);
        Assert.Equal(404, (await ReadAsync(TokoX(proposed), Promise("2027-01-28"), other)).StatusCode);
        var message = (await ReadAsync(TokoX(proposed), Promise("2027-01-28"))).Value!;
        Assert.Equal(404, (await ConfirmAsync(message.Id, Jan28, other)).StatusCode);
        Assert.Null(await PromisedDateAsync());
    }

    [DatabaseFact]
    public async Task Pembacaan_balasan_memakai_jatah_jalan_agen()
    {
        var action = TokoX(await ExecutePlan2Async());

        var result = await UseAsync(Promise("2027-01-28"),
            (_, _, replies) => replies.ReadAsync(action.Id, Reply, default), limits: TestDatabase.Limits(runsPerSession: 1));

        Assert.Equal(429, result.StatusCode);
        Assert.Equal(0, await UseAsync(new FakeLlm(), (db, _, _) => db.InboundMessages.CountAsync()));
    }
}
