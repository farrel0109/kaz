using System.Text.Json;
using KaZ.Api.Models;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

/// <summary>Kode alasan diperiksa ke data, dan PO barang terlaris tidak disentuh tanpa perlu.</summary>
public class ActionReasonTests
{
    private readonly AgentContext _context = AgentTestData.Context();
    private readonly List<StepRecord> _steps = [];

    private Task<AgentOutcome> RunAsync(params Func<IReadOnlyList<LlmMessage>, LlmResponse>[] script) =>
        new AgentRunner(new FakeLlm([Call("cari_piutang"), Call("cari_po"), .. script])).RunAsync(
            _context, AgentRunTrigger.Manual, step => { _steps.Add(step); return Task.CompletedTask; }, default);

    private JsonElement LastOutput => JsonSerializer.Deserialize<JsonElement>(_steps.Last(s => s.ToolName == "ajukan_rencana").Output);

    private ProposedAction Action(PlanActionType type, int million, string date) => new()
    {
        Type = type, Date = DateOnly.Parse(date),
        TargetId = _context.Cash.Invoices.FirstOrDefault(i => i.Amount == million * 1_000_000m)?.Id
            ?? _context.Cash.PurchaseOrders.Single(p => p.Amount == million * 1_000_000m).Id
    };

    private string? Describe(ActionReason reason, PlanActionType type, int million, string date = "2027-01-26")
    {
        var action = Action(type, million, date);
        return ActionReasons.Describe(_context, [action], action, reason);
    }

    [Theory]
    [InlineData(ActionReason.LewatJatuhTempo, 7, "Sudah lewat jatuh tempo 5 hari.")]
    [InlineData(ActionReason.NominalTerbesar, 7, "Tagihan terbesar yang belum dibayar, Rp7.000.000.")]
    [InlineData(ActionReason.NominalTerbesar, 5, null)]
    [InlineData(ActionReason.SeringTelat, 5, "Pelanggan ini rata-rata telat bayar 10 hari.")]
    [InlineData(ActionReason.RiwayatTepatWaktu, 7, null)]
    [InlineData(ActionReason.StokMasihCukup, 7, null)]
    [InlineData(ActionReason.BukanTerlaris, 7, null)]
    public void Alasan_tagihan_diperiksa_ke_data(ActionReason reason, int million, string? expected) =>
        Assert.Equal(expected, Describe(reason, PlanActionType.CollectInvoice, million));

    [Theory]
    [InlineData(ActionReason.StokMasihCukup, PlanActionType.PostponePo, 6, "Stok masih cukup untuk 45 hari, sampai sekitar 24 Feb 2027.")]
    [InlineData(ActionReason.StokMasihCukup, PlanActionType.PostponePo, 12, null)]
    [InlineData(ActionReason.BukanTerlaris, PlanActionType.PostponePo, 6, "Bukan barang terlaris.")]
    [InlineData(ActionReason.BukanTerlaris, PlanActionType.PostponePo, 12, null)]
    [InlineData(ActionReason.NominalTerbesar, PlanActionType.PostponePo, 12, "PO terbesar yang belum dibayar, Rp12.000.000.")]
    [InlineData(ActionReason.SupplierMenerimaCicilan, PlanActionType.PartialPayPo, 12, "Supplier menerima pembayaran sebagian.")]
    [InlineData(ActionReason.SupplierMenerimaCicilan, PlanActionType.PostponePo, 12, null)]
    [InlineData(ActionReason.LewatJatuhTempo, PlanActionType.PostponePo, 6, null)]
    public void Alasan_po_diperiksa_ke_data(ActionReason reason, PlanActionType type, int million, string? expected) =>
        Assert.Equal(expected, Describe(reason, type, million));

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, false, true)]
    [InlineData(3, false, true)]
    public void Riwayat_tepat_waktu_hanya_sah_untuk_rata_rata_telat_0_hari(int daysLate, bool isOnTime, bool isLate)
    {
        _context.Customers.Single(c => c.Name == "Toko X").AvgDaysLate = daysLate;

        Assert.Equal((isOnTime, isLate), (
            Describe(ActionReason.RiwayatTepatWaktu, PlanActionType.CollectInvoice, 7) is not null,
            Describe(ActionReason.SeringTelat, PlanActionType.CollectInvoice, 7) is not null));
    }

    [Fact]
    public void Stok_tidak_disebut_cukup_jika_habis_sebelum_po_dibayar()
    {
        _context.Cash.PurchaseOrders.Single(p => p.Amount == 6_000_000m).StockDaysLeft = 16;

        Assert.NotNull(Describe(ActionReason.StokMasihCukup, PlanActionType.PostponePo, 6, "2027-01-26"));
        Assert.Null(Describe(ActionReason.StokMasihCukup, PlanActionType.PostponePo, 6, "2027-01-27"));
    }

    [Fact]
    public async Task Alasan_salah_ditolak_beserta_pilihan_yang_benar_lalu_bisa_diperbaiki()
    {
        (string, int, string)[] actions = [("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")];

        var outcome = await RunAsync(
            SubmitWithReasons(["RIWAYAT_TEPAT_WAKTU"], actions), SubmitWithReasons(["LEWAT_JATUH_TEMPO", "SERING_TELAT"], actions));

        var rejected = JsonSerializer.Deserialize<JsonElement>(_steps[2].Output);
        Assert.Contains("tidak benar menurut data: RIWAYAT_TEPAT_WAKTU", rejected.GetProperty("masalah").GetString());
        var valid = rejected.GetProperty("alasan_sah").EnumerateObject().Select(p => p.Value.EnumerateArray().Select(v => v.GetString()).ToList());
        Assert.All(valid, codes => Assert.Contains("SERING_TELAT", codes));
        Assert.All(valid, codes => Assert.DoesNotContain("RIWAYAT_TEPAT_WAKTU", codes));
        Assert.Equal(
            ["Sudah lewat jatuh tempo 5 hari. Pelanggan ini rata-rata telat bayar 3 hari.",
             "Sudah lewat jatuh tempo 7 hari. Pelanggan ini rata-rata telat bayar 10 hari."], outcome.Draft!.Reasons);
    }

    [Theory]
    [InlineData()]
    [InlineData("LEWAT_JATUH_TEMPO", "SERING_TELAT", "DIBUTUHKAN_UNTUK_TARGET")]
    [InlineData("PELANGGAN_BAIK")]
    [InlineData("LEWAT_JATUH_TEMPO", "RIWAYAT_TEPAT_WAKTU")]
    public async Task Alasan_kosong_terlalu_banyak_atau_tidak_dikenal_ditolak(params string[] reasons)
    {
        var outcome = await RunAsync(SubmitWithReasons(reasons,
            ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")), Text("selesai"));

        Assert.Null(outcome.Draft);
        Assert.StartsWith("Alasan belum benar", LastOutput.GetProperty("masalah").GetString());
    }

    [Theory]
    [InlineData("POSTPONE_PO")]
    [InlineData("PARTIAL_PAY_PO")]
    public async Task Po_terlaris_ditolak_jika_target_tercapai_tanpanya(string type)
    {
        (string, int, string)[] actions =
            [("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-02-01"), (type, 12, "2027-02-01")];

        var outcome = await RunAsync(Simulate(actions), Submit(actions), Submit(actions[..2]));

        Assert.StartsWith("perbaiki:", JsonSerializer.Deserialize<JsonElement>(_steps[2].Output).GetProperty("saran").GetString());
        Assert.Contains($"disentuh tanpa perlu: {type}",
            JsonSerializer.Deserialize<JsonElement>(_steps[3].Output).GetProperty("masalah").GetString());
        Assert.Equal(2, outcome.Draft!.Actions.Count);
    }

    [Fact]
    public async Task Po_terlaris_diterima_jika_target_tidak_tercapai_tanpanya()
    {
        var outcome = await RunAsync(SubmitWithReasons(["DIBUTUHKAN_UNTUK_TARGET"],
            ("COLLECT_INVOICE", 7, "2027-01-23"), ("PARTIAL_PAY_PO", 12, "2027-02-01")));

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.All(outcome.Draft!.Reasons, r => Assert.Equal("Tanpa aksi ini, rencana tidak mencapai target.", r));
    }

    [Theory]
    [InlineData(18, "lanjut_mencari")]
    [InlineData(27, "ajukan")]
    public void Simulasi_menyarankan_pilihan_lain_hanya_jika_po_terlaris_bisa_dihindari(int salaryMillion, string suggestion)
    {
        _context.Cash.Entries.Single(e => e.Category == "Gaji").Amount = salaryMillion * 1_000_000m;
        var codes = new CodeNames(_context);
        object Row(string type, int million) => new
        {
            jenis = type, tanggal = type == "COLLECT_INVOICE" ? "2027-01-23" : "2027-01-26",
            id = codes.CodeOf(Action(PlanActionType.CollectInvoice, million, "2027-01-23").TargetId)
        };
        // Tanpa menyentuh PO A, kas terbaik dengan gaji 18 juta adalah 6 juta, dan dengan gaji 27 juta adalah -3 juta.
        object[] rows = salaryMillion == 18
            ? [Row("COLLECT_INVOICE", 7), Row("PARTIAL_PAY_PO", 12)]
            : [Row("COLLECT_INVOICE", 7), Row("COLLECT_INVOICE", 5), Row("POSTPONE_PO", 12)];

        var output = new AgentTools(_context).Execute("simulasi_rencana", JsonSerializer.SerializeToElement(new { aksi = rows })).Output;

        Assert.StartsWith(suggestion + ":", (string)output["saran"]!);
    }
}
