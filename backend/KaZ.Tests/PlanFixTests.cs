using System.Text.Json;
using KaZ.Api.Models;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Rencana yang mencapai target tetap ditolak jika kode tahu perbaikan yang wajib: tanggal PO lain, atau bayar separuh.</summary>
public class PlanFixTests
{
    private const decimal Million = 1_000_000m;
    private static readonly DateOnly Jan23 = new(2027, 1, 23), Jan26 = new(2027, 1, 26), Feb1 = new(2027, 2, 1), Feb24 = new(2027, 2, 24);

    private readonly AgentContext _context = AgentTestData.Context();
    private readonly List<StepRecord> _steps = [];

    private Task<AgentOutcome> RunAsync(params Func<IReadOnlyList<LlmMessage>, LlmResponse>[] script) =>
        new AgentRunner(new FakeLlm([Call("cari_piutang"), Call("cari_po"), .. script])).RunAsync(
            _context, AgentRunTrigger.Manual, step => { _steps.Add(step); return Task.CompletedTask; }, default);

    private JsonElement Output(int step) => JsonSerializer.Deserialize<JsonElement>(_steps[step].Output);

    private PurchaseOrder Po(int million) => _context.Cash.PurchaseOrders.Single(p => p.Amount == million * Million);

    private CashEntry FebruaryIncome => _context.Cash.Entries.Single(e => e.EntryDate == Feb1);

    private ProposedAction Collect(int million) => new()
    {
        Type = PlanActionType.CollectInvoice, TargetId = _context.Cash.Invoices.Single(i => i.Amount == million * Million).Id, Date = Jan23
    };

    private ProposedAction Relief(PlanActionType type, int million, DateOnly date) => new() { Type = type, TargetId = Po(million).Id, Date = date };

    private static (string Type, string Date)[] Suggested(JsonElement output) =>
        [.. output.GetProperty("aksi_saran").EnumerateArray().Select(a => (a.GetProperty("jenis").GetString()!, a.GetProperty("tanggal").GetString()!))];

    [Fact]
    public async Task Tanggal_po_yang_membuat_kas_minus_ditolak_dan_tanggal_yang_cukup_disarankan()
    {
        (string, int, string)[] early = [("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-01-26")];

        var outcome = await RunAsync(Simulate(early), Submit(early), Submit(early[0], ("POSTPONE_PO", 6, "2027-02-01")));

        Assert.StartsWith("perbaiki: Tanggal bayar baru PO", Output(2).GetProperty("saran").GetString());
        Assert.Equal("error", Output(3).GetProperty("status").GetString());
        Assert.Contains("tanggal lain bisa mencegahnya", Output(3).GetProperty("masalah").GetString());
        foreach (var step in new[] { 2, 3 })
            Assert.Equal([("COLLECT_INVOICE", "2027-01-23"), ("POSTPONE_PO", "2027-02-01")], Suggested(Output(step)));
        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.DoesNotContain(CashWarning.LowestBelowMinimum, outcome.Draft!.Projection.Warnings);
    }

    [Fact]
    public void Semua_tanggal_diperiksa_dan_hanya_yang_membuat_kas_minus_ditolak()
    {
        for (var date = Jan26; date <= Feb24; date = date.AddDays(1))
        {
            var fix = PlanPolicy.FindFix(_context, [Collect(7), Relief(PlanActionType.PostponePo, 6, date)]);
            Assert.Equal(date < Feb1 ? Feb1 : null, fix?.Actions[1].Date);
        }
    }

    [Fact]
    public async Task Jika_semua_tanggal_tetap_minus_rencana_diterima_dengan_peringatan()
    {
        FebruaryIncome.Amount = 4 * Million;

        var outcome = await RunAsync(Submit(("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-01-26")));

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Contains("Peringatan: Kas turun sampai -Rp5.000.000 pada 26 Jan 2027", outcome.Message);
    }

    [Fact]
    public void Batas_minimum_pemilik_ikut_dipakai_setelah_target()
    {
        // Kas target 1 juta. Setelah PO B dibayar, sisanya 3 juta dengan pemasukan 8 juta, dan 0 dengan pemasukan 5 juta.
        _context.Cash.Goal.MinimumCash = 1 * Million;
        Assert.Equal(Feb1, PlanPolicy.FindFix(_context, [Collect(7), Relief(PlanActionType.PostponePo, 6, Jan26)])!.Actions[1].Date);

        FebruaryIncome.Amount = 5 * Million;
        Assert.Null(PlanPolicy.FindFix(_context, [Collect(7), Relief(PlanActionType.PostponePo, 6, Jan26)]));
    }

    [Fact]
    public void Dua_po_mendapat_tanggal_yang_sama_sama_cukup()
    {
        // Kas target 4 juta. Pemasukan 4 juta pada 1 Februari hanya cukup untuk satu PO, jadi yang kedua menunggu 6 juta pada 10 Februari.
        _context.Cash.Entries.Single(e => e.Category == "Gaji").Amount = 21 * Million;
        FebruaryIncome.Amount = 4 * Million;
        var later = new DateOnly(2027, 2, 10);
        AgentContext context = _context with
        {
            Cash = _context.Cash with
            {
                Entries = [.. _context.Cash.Entries, new CashEntry { EntryDate = later, Amount = 6 * Million, Direction = CashDirection.In, Category = "Uji", IsForecast = true }]
            }
        };
        List<ProposedAction> actions = [Collect(7), Relief(PlanActionType.PostponePo, 6, Jan26), Relief(PlanActionType.PartialPayPo, 12, Jan26)];
        Assert.Equal(4 * Million, PlanPolicy.Evaluate(context, actions).Projection!.AtTarget.Cash);

        var fix = PlanPolicy.FindFix(context, actions)!;

        Assert.Equal([Feb1, later], fix.Actions.Skip(1).Select(a => a.Date));
        Assert.Equal([Po(6).Id, Po(12).Id], fix.Moved);
        Assert.Null(PlanPolicy.FindFix(context, fix.Actions));
    }

    [Fact]
    public async Task Po_terlaris_tidak_boleh_ditunda_penuh_jika_bayar_separuh_sudah_cukup()
    {
        (string, int, string)[] full = [("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 12, "2027-01-26")];

        var outcome = await RunAsync(Submit(full), Submit(full[0], ("PARTIAL_PAY_PO", 12, "2027-02-01")));

        Assert.Contains("cukup dibayar separuh", Output(2).GetProperty("masalah").GetString());
        // Kedua perbaikan diberikan sekaligus, supaya agen tidak ditolak dua kali.
        Assert.Equal([("COLLECT_INVOICE", "2027-01-23"), ("PARTIAL_PAY_PO", "2027-02-01")], Suggested(Output(2)));
        Assert.Equal(PlanActionType.PartialPayPo, outcome.Draft!.Actions[1].Type);
    }

    private static Func<IReadOnlyList<LlmMessage>, LlmResponse> SubmitSuggestion => history => Call("ajukan_rencana", new
    {
        aksi = history.OfType<ToolResultMessage>().Last(m => m.Result["aksi_saran"] is not null).Result["aksi_saran"], target_mustahil = false
    })(history);

    /// <summary>Meniru percobaan Gemini asli yang gagal: Toko X dan PO B sudah dikirimi pesan, dan Toko Y tidak boleh ditagih.</summary>
    private AgentContext AfterTokoXMoved()
    {
        var context = _context.ForbidCollecting("Toko Y", new DateOnly(2027, 1, 31));
        context.Cash.Invoices.Single(i => i.Amount == 7 * Million).PromisedDate = new DateOnly(2027, 1, 28);
        return context with { Sent = [Collect(7) with { Date = new DateOnly(2027, 1, 28) }, Relief(PlanActionType.PostponePo, 6, Feb1)] };
    }

    [Fact]
    public void Penolakan_menyebut_aksi_yang_masih_berguna()
    {
        var context = AfterTokoXMoved();
        var codes = new CodeNames(context);
        JsonElement Run(string tool, object arguments) =>
            JsonSerializer.SerializeToElement(new AgentTools(context).Execute(tool, JsonSerializer.SerializeToElement(arguments)).Output);
        object[] sent = [new { jenis = "POSTPONE_PO", id = codes.CodeOf(Po(6).Id), tanggal = "2027-01-28" }];

        foreach (var output in new[]
        {
            Run("simulasi_rencana", new { aksi = sent }), Run("ajukan_rencana", new { aksi = sent, target_mustahil = false }),
            Run("ajukan_rencana", new { aksi = Array.Empty<object>(), target_mustahil = true })
        })
        {
            Assert.Equal("error", output.GetProperty("status").GetString());
            Assert.Equal([("POSTPONE_PO", codes.CodeOf(Po(12).Id)), ("PARTIAL_PAY_PO", codes.CodeOf(Po(12).Id))],
                output.GetProperty("masih_bisa_dipakai").EnumerateArray().Select(a => (a.GetProperty("jenis").GetString()!, a.GetProperty("id").GetString()!)));
        }
    }

    [Fact]
    public async Task Aksi_saran_bisa_diajukan_apa_adanya()
    {
        var outcome = await RunAsync(Simulate(("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 12, "2027-01-26")), SubmitSuggestion);

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal((PlanActionType.PartialPayPo, Feb1), (outcome.Draft!.Actions[1].Type, outcome.Draft.Actions[1].Date));
    }

    [Theory]
    [InlineData("2027-01-26")]
    [InlineData("2027-02-01")]
    public async Task Simulasi_di_jatah_terakhir_mengingatkan_rencana_yang_sudah_lolos(string date)
    {
        // Delapan langkah habis untuk membaca dan simulasi. Langkah ke-9 salah pakai, dan langkah ke-10 mengajukan saran dari kode.
        var simulate = Simulate(("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, date));
        var outcome = await RunAsync([.. Enumerable.Repeat(simulate, 7), SubmitSuggestion]);

        Assert.Equal(10, _steps.Count);
        Assert.Contains("hanya untuk ajukan_rencana", Output(8).GetProperty("masalah").GetString());
        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal(Feb1, outcome.Draft!.Actions[1].Date);
    }

    [Theory]
    [InlineData("supplier")]
    [InlineData("aturan")]
    [InlineData("pernah ditolak")]
    [InlineData("separuh sudah dibayar")]
    [InlineData("separuh tidak cukup")]
    [InlineData("bukan terlaris")]
    public void Penundaan_penuh_tetap_boleh_jika_bayar_separuh_tidak_bisa_dipakai(string why)
    {
        var context = _context;
        var po = Po(12);
        var collect = Collect(why == "separuh tidak cukup" ? 5 : 7);
        switch (why)
        {
            case "supplier": context = _context with { Cash = _context.Cash with { PartialPaymentSupplierIds = new HashSet<Guid>() } }; break;
            case "aturan":
                context = _context with { Rules = [new OwnerRule { SupplierId = po.SupplierId, RuleType = OwnerRuleType.NoPartialPay, Reason = "uji", ValidUntil = Feb24 }] };
                break;
            case "pernah ditolak": context = _context with { Rejected = new HashSet<RejectedAction> { new(PlanActionType.PartialPayPo, po.Id) } }; break;
            case "separuh sudah dibayar": po.PaidAmount = 6 * Million; break;
            case "bukan terlaris": po.IsBestSeller = false; break;
        }
        List<ProposedAction> actions = [collect, new() { Type = PlanActionType.PostponePo, TargetId = po.Id, Date = Feb24 }];

        Assert.True(PlanPolicy.Evaluate(context, actions).Projection!.TargetMet);
        Assert.Null(PlanPolicy.FindFix(context, actions));
    }
}
