using System.Text.Json;
using KaZ.Api.Models;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using static KaZ.Tests.FakeLlm;

namespace KaZ.Tests;

public class AgentRunnerTests
{
    private static readonly DateOnly Jan31 = new(2027, 1, 31);
    private readonly List<StepRecord> _steps = [];

    private Task<AgentOutcome> RunAsync(FakeLlm llm, AgentContext context) =>
        new AgentRunner(llm).RunAsync(context, AgentRunTrigger.Manual, step =>
        {
            _steps.Add(step);
            return Task.CompletedTask;
        }, default);

    [Fact]
    public async Task Rencana_yang_lolos_diterima_dan_setiap_langkah_dicatat()
    {
        var llm = new FakeLlm(Call("cari_piutang"), Submit("Paling mudah ditagih.",
            ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal(2, outcome.Draft!.Actions.Count);
        Assert.Equal(["cari_piutang", "ajukan_rencana"], _steps.Select(s => s.ToolName));
        Assert.Equal(200, _steps.Sum(s => s.TokenCount));
        Assert.All(_steps, s => Assert.Equal("llm-palsu", s.Model));
    }

    [Fact]
    public async Task Angka_dan_peringatan_kas_negatif_setelah_target_diisi_kode()
    {
        var llm = new FakeLlm(Call("cari_piutang"), Call("cari_po"), Submit("Tidak mengganggu stok.",
            ("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-02-01")));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.StartsWith("Kas pada 25 Jan 2027 cukup, sisanya Rp1.000.000.", outcome.Message);
        Assert.Contains("Kas turun sampai -Rp5.000.000 pada 1 Feb 2027", outcome.Message);
    }

    [Fact]
    public async Task Nama_pelanggan_dan_supplier_tidak_pernah_dikirim_ke_llm()
    {
        var context = AgentTestData.Context().ForbidCollecting("Toko Y", Jan31);
        context.Cash.Goal.Description = "bayar supplier a, bukan toko x";
        var llm = new FakeLlm(
            Call("proyeksi_kas"), Call("cari_piutang"), Call("cari_po"), Call("baca_aturan_pemilik"),
            history => Submit($"Tagih {((ToolResultMessage)history[4]).Result["invoice"]![0]!["pelanggan"]}.",
                ("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-02-01"))(history));

        var outcome = await RunAsync(llm, context);

        Assert.All(llm.Sent, sent =>
        {
            foreach (var name in new[] { "Toko X", "Toko Y", "Supplier A", "Supplier B" })
                Assert.DoesNotContain(name, sent, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(outcome.Draft!.Reasons, reason => Assert.StartsWith("Tagih Toko", reason));
    }

    [Fact]
    public async Task Rencana_yang_melanggar_aturan_pemilik_ditolak()
    {
        var llm = new FakeLlm(Call("cari_piutang"), Submit("Tagih semua.",
            ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")), Text("selesai"));

        var outcome = await RunAsync(llm, AgentTestData.Context().ForbidCollecting("Toko Y", Jan31));

        Assert.Null(outcome.Draft);
        Assert.Contains("melanggar aturan pemilik", _steps[1].Output);
    }

    [Fact]
    public void Aturan_yang_sudah_lewat_masa_berlakunya_tidak_melarang()
    {
        var context = AgentTestData.Context().ForbidCollecting("Toko Y", new DateOnly(2027, 1, 20));

        Assert.Equal(18_000_000m, PlanPolicy.BestCase(context).AtTarget.Cash);
        Assert.Equal(13_000_000m,
            PlanPolicy.BestCase(AgentTestData.Context().ForbidCollecting("Toko Y", Jan31)).AtTarget.Cash);
    }

    [Fact]
    public async Task Rencana_yang_belum_mencapai_target_ditolak()
    {
        var llm = new FakeLlm(Call("cari_piutang"), Submit("Tagih satu.", ("COLLECT_INVOICE", 7, "2027-01-23")), Text("selesai"));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Null(outcome.Draft);
        Assert.Contains("belum lolos", _steps[1].Output);
    }

    [Theory]
    [InlineData("INV_99")]
    [InlineData("11111111-1111-1111-1111-111111111111")]
    public async Task Id_yang_tidak_ada_ditolak(string id)
    {
        var llm = new FakeLlm(Call("ajukan_rencana", new
        {
            aksi = new[] { new { jenis = "COLLECT_INVOICE", id, tanggal = "2027-01-23", alasan = "Tagih." } },
            target_mustahil = false
        }), Text("selesai"));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Null(outcome.Draft);
        Assert.Contains("tidak ada", _steps[0].Output);
    }

    [Fact]
    public async Task Agen_berhenti_setelah_10_pemanggilan_tool()
    {
        var llm = new FakeLlm(Call("proyeksi_kas"));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Equal(AgentRunStatus.LimitReached, outcome.Status);
        Assert.Equal(10, _steps.Count);
        Assert.Equal(10, llm.Sent.Count);
    }

    [Fact]
    public async Task Panggilan_paralel_juga_dibatasi_10()
    {
        var call = new LlmToolCall("c", "proyeksi_kas", JsonSerializer.SerializeToElement(new { }));
        var llm = new FakeLlm(_ => new LlmResponse(Enumerable.Repeat(call, 25).ToList(), "", 100, []));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Equal(AgentRunStatus.LimitReached, outcome.Status);
        Assert.Equal(10, _steps.Count);
        Assert.Equal(3, llm.Sent.Count);
        Assert.Equal(300, _steps.Sum(s => s.TokenCount));
    }

    [Fact]
    public async Task Target_mustahil_diakui_dengan_angka_dari_kode()
    {
        var context = AgentTestData.Context();
        context.Cash.Entries.Single(e => e.Category == "Gaji").Amount = 40_000_000m;
        var llm = new FakeLlm(Call("ajukan_rencana", new { aksi = Array.Empty<object>(), target_mustahil = true }));

        var outcome = await RunAsync(llm, context);

        Assert.Equal(AgentRunStatus.Infeasible, outcome.Status);
        Assert.Empty(outcome.Draft!.Actions);
        Assert.StartsWith("Target tidak bisa tercapai. Kas terbaik yang mungkin pada 25 Jan 2027 adalah -Rp4.000.000, kurang Rp4.000.000", outcome.Message);
    }

    [Fact]
    public async Task Klaim_mustahil_ditolak_jika_target_masih_bisa_dicapai()
    {
        var llm = new FakeLlm(
            Call("ajukan_rencana", new { aksi = Array.Empty<object>(), target_mustahil = true }), Text("selesai"));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Null(outcome.Draft);
        Assert.Contains("masih bisa dicapai", _steps[0].Output);
    }

    [Theory]
    [InlineData("Tagihannya 5 juta.")]
    [InlineData("Tagihannya lima juta.")]
    [InlineData("Supaya kas tetap cukup.")]
    [InlineData("Menjaga kas pada tanggal target di atas batas minimum.")]
    [InlineData("Dengan ini saldo tidak kurang.")]
    [InlineData("")]
    public void Alasan_llm_tidak_boleh_memuat_angka_atau_menilai_kas(string reason) =>
        Assert.NotNull(PlanExplanation.ValidateReason(reason));

    [Theory]
    [InlineData("INV_1 paling cepat dibayar dibanding pelanggan lain.")]
    [InlineData("Stok barang PO_2 masih cukup lama, jadi bisa ditunda untuk menambah kas.")]
    public void Alasan_tentang_invoice_dan_stok_diterima(string reason) => Assert.Null(PlanExplanation.ValidateReason(reason));

    [Theory]
    [InlineData(18, 0, CashStatus.Short, "Kas pada 25 Jan 2027 kurang Rp12.000.000.")]
    [InlineData(18, 3, CashStatus.Short, "Kas pada 25 Jan 2027 kurang Rp15.000.000 dari batas minimum Rp3.000.000.")]
    [InlineData(6, 0, CashStatus.Enough, "Kas pada 25 Jan 2027 cukup, sisanya Rp0.")]
    [InlineData(4, 2, CashStatus.Enough, "Kas pada 25 Jan 2027 cukup, tepat di batas minimum Rp2.000.000.")]
    [InlineData(5, 0, CashStatus.Enough, "Kas pada 25 Jan 2027 cukup, sisanya Rp1.000.000.")]
    [InlineData(1, 2, CashStatus.Enough, "Kas pada 25 Jan 2027 cukup, Rp3.000.000 di atas batas minimum Rp2.000.000.")]
    [InlineData(5, 3, CashStatus.BelowMinimum, "Kas pada 25 Jan 2027 di bawah batas minimum Rp3.000.000, selisihnya Rp2.000.000.")]
    public void Kalimat_status_kas_mengikuti_hasil_simulasi(int salaryMillion, int minimumMillion, CashStatus status, string text)
    {
        var context = AgentTestData.Context();
        context.Cash.Entries.Single(e => e.Category == "Gaji").Amount = salaryMillion * 1_000_000m;
        context.Cash.Goal.MinimumCash = minimumMillion * 1_000_000m;

        var projection = PlanPolicy.Evaluate(context, []).Projection!;

        Assert.Equal((status, text), (PlanExplanation.StatusOf(projection), PlanExplanation.StatusText(projection)));
    }

    [Fact]
    public void Aksi_opsional_jika_target_tercapai_tanpanya()
    {
        var context = AgentTestData.Context();
        ProposedAction Action(PlanActionType type, decimal amount, int day) => new()
        {
            Type = type, Date = new DateOnly(2027, 1, day),
            TargetId = context.Cash.Invoices.FirstOrDefault(i => i.Amount == amount)?.Id
                ?? context.Cash.PurchaseOrders.Single(p => p.Amount == amount).Id
        };
        List<ProposedAction> actions =
        [
            Action(PlanActionType.CollectInvoice, 7_000_000m, 13), Action(PlanActionType.CollectInvoice, 5_000_000m, 13),
            Action(PlanActionType.PostponePo, 6_000_000m, 26)
        ];

        // 7 + 5 + 6 - 12 = 6. Tanpa 7 kas -1, tanpa 5 kas 1, tanpa 6 kas 0.
        Assert.Equal([false, true, true], actions.Select(a => PlanPolicy.IsOptional(context, actions, a)));
        Assert.All(actions.Take(2), a => Assert.False(PlanPolicy.IsOptional(context, actions[..2], a)));
    }

    [Fact]
    public async Task Langkah_ditulis_untuk_pemilik_tanpa_nama_tool_dan_kode()
    {
        var context = AgentTestData.Context();
        var llm = new FakeLlm(Call("proyeksi_kas"), Call("cari_piutang"), Call("cari_po"), Call("baca_aturan_pemilik"),
            Simulate(("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-02-01")),
            Submit("Tidak mengganggu stok.", ("COLLECT_INVOICE", 7, "2027-01-23"), ("POSTPONE_PO", 6, "2027-02-01")));
        await RunAsync(llm, context);

        var texts = _steps.Select(s => StepSummary.Of(s.ToolName, JsonSerializer.Deserialize<JsonElement>(s.Input),
            JsonSerializer.Deserialize<JsonElement>(s.Output), new CodeNames(context))).ToList();

        Assert.Equal(
        [
            "Menghitung kas harian tanpa tindakan. Kas pada tanggal target -Rp12.000.000.",
            "Memeriksa piutang. 2 tagihan belum dibayar.",
            "Memeriksa PO ke supplier. 2 PO belum dibayar.",
            "Membaca aturan Anda. Tidak ada larangan berlaku, 0 aksi pernah ditolak.",
            "Mencoba menagih Toko X dan menunda PO Supplier B. Kas pada tanggal target menjadi Rp1.000.000, target tercapai.",
            "Rencana lolos pemeriksaan dan diajukan kepada Anda."
        ], texts);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"aksi":[null,{"id":5}]}""")]
    public void Langkah_dengan_masukan_rusak_tetap_bisa_ditampilkan(string input) => Assert.Equal(
        "Mencoba satu kombinasi. Cara ini tidak bisa dipakai, jadi agen mencari cara lain.",
        StepSummary.Of("simulasi_rencana", JsonSerializer.Deserialize<JsonElement>(input),
            JsonSerializer.Deserialize<JsonElement>("""{"status":"error"}"""), null));

    [Fact]
    public async Task Jawaban_teks_diingatkan_sekali_lalu_gagal()
    {
        var llm = new FakeLlm(Text("Saya sarankan menagih."));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Equal(AgentRunStatus.Failed, outcome.Status);
        Assert.Equal(2, llm.Sent.Count);
    }

    [Fact]
    public async Task Kegagalan_llm_dicatat_dan_dilaporkan()
    {
        var outcome = await RunAsync(new FakeLlm(Fail("Batas pemakaian tercapai.")), AgentTestData.Context());

        Assert.Equal(AgentRunStatus.Failed, outcome.Status);
        Assert.Contains("Batas pemakaian tercapai.", outcome.Message);
        Assert.Contains("coba lagi", outcome.Message);
        Assert.True(outcome.CanRetry);
        Assert.Equal("llm_error", Assert.Single(_steps).ToolName);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"aksi":"salah"}""")]
    [InlineData("""{"aksi":[null]}""")]
    [InlineData("""{"aksi":[{"jenis":"HAPUS_PO","id":"PO_1","tanggal":"2027-02-01"}]}""")]
    [InlineData("""{"aksi":[{"jenis":"POSTPONE_PO","id":"PO_1","tanggal":"besok"}]}""")]
    public void Argumen_rusak_menjadi_pesan_kesalahan(string json)
    {
        var tools = new AgentTools(AgentTestData.Context());

        Assert.True(tools.Execute("simulasi_rencana", JsonSerializer.Deserialize<JsonElement>(json)).IsError);
        Assert.True(tools.Execute("ajukan_rencana", JsonSerializer.Deserialize<JsonElement>(json)).IsError);
        Assert.True(tools.Execute("hapus_data", default).IsError);
    }

    [Fact]
    public async Task Usulan_aturan_memakai_masa_berlaku_dari_llm_dan_menyamarkan_nama()
    {
        var llm = new FakeLlm(Call("usulkan_aturan", new { jenis = "NO_COLLECT", berlaku_sampai = "2027-01-31" }));

        var context = AgentTestData.Context();
        var (proposal, _) = await ProposeAsync(llm, context, "Toko Y", "Toko Y pelanggan lama");

        Assert.Equal(new RuleProposal(OwnerRuleType.NoCollect, Jan31, "Toko Y pelanggan lama", true), proposal);
        Assert.DoesNotContain("Toko Y", llm.Sent[0]);
    }

    [Theory]
    [InlineData("si Y itu pelanggan lama")]
    [InlineData("jangan dulu, dia pelanggan lama")]
    public async Task Penolakan_selalu_menyebut_kode_pelanggan_dari_aksi(string reason)
    {
        var context = AgentTestData.Context();
        var llm = new FakeLlm(Call("usulkan_aturan", new { jenis = "NO_COLLECT", berlaku_sampai = "2027-01-31" }));

        var (_, step) = await ProposeAsync(llm, context, "Toko Y", reason);

        var input = JsonSerializer.Deserialize<JsonElement>(step.Input);
        var code = new CodeNames(context).CodeOf(context.Customers.Single(c => c.Name == "Toko Y").Id);
        Assert.Equal(code, input.GetProperty("pihak").GetString());
        Assert.Equal(reason.Replace("Y", code), input.GetProperty("alasan_pemilik").GetString());
    }

    [Theory]
    [InlineData("NO_COLLECT", "2020-01-01")]
    [InlineData("NO_POSTPONE", "2027-01-31")]
    public async Task Usulan_aturan_yang_tidak_wajar_diganti_usulan_bawaan(string type, string validUntil)
    {
        var llm = new FakeLlm(Call("usulkan_aturan", new { jenis = type, berlaku_sampai = validUntil }));

        var (proposal, _) = await ProposeAsync(llm, AgentTestData.Context(), "Toko Y", "jangan dulu");

        Assert.Equal(new RuleProposal(OwnerRuleType.NoCollect, new DateOnly(2027, 1, 25), "jangan dulu", false), proposal);
    }

    private static Task<(RuleProposal Proposal, StepRecord Step)> ProposeAsync(
        FakeLlm llm, AgentContext context, string customerName, string reason)
    {
        return new RuleProposer(llm).ProposeAsync(context, CollectAction(context, customerName), reason, default);
    }

    private static PlanAction CollectAction(AgentContext context, string customerName)
    {
        var customer = context.Customers.Single(c => c.Name == customerName);
        return new PlanAction
        {
            ActionType = PlanActionType.CollectInvoice,
            TargetId = context.Cash.Invoices.Single(i => i.CustomerId == customer.Id).Id,
            Payload = "{}",
            IdempotencyKey = "uji"
        };
    }

    [Fact]
    public async Task Aksi_yang_sudah_ditolak_dilarang_walaupun_tanpa_aturan()
    {
        var context = AgentTestData.Context();
        var tokoY = context.Cash.Invoices.Single(i => i.Amount == 5_000_000m);
        context = context with
        {
            Rejected = new HashSet<RejectedAction> { new(PlanActionType.CollectInvoice, tokoY.Id) }
        };
        var llm = new FakeLlm(Call("cari_piutang"), Call("baca_aturan_pemilik"), Submit("Tagih semua.",
            ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-02-20")), Text("selesai"));

        var outcome = await RunAsync(llm, context);

        Assert.Null(outcome.Draft);
        Assert.Contains(new CodeNames(context).CodeOf(tokoY.Id), _steps[1].Output);
        Assert.Contains("sudah ditolak pemilik", _steps[2].Output);
        Assert.Equal(13_000_000m, PlanPolicy.BestCase(context).AtTarget.Cash);
    }

    [Fact]
    public async Task Beberapa_tool_baca_dijalankan_dalam_satu_giliran()
    {
        string[] names = ["proyeksi_kas", "cari_piutang", "cari_po", "baca_aturan_pemilik"];
        var empty = JsonSerializer.SerializeToElement(new { });
        var llm = new FakeLlm(
            _ => new LlmResponse([.. names.Select(n => new LlmToolCall(n, n, empty))], "", 100, []),
            Submit("Tagih keduanya.", ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal(2, llm.Sent.Count);
        Assert.Equal([.. names, "ajukan_rencana"], _steps.Select(s => s.ToolName));
    }

    [Fact]
    public async Task Batas_total_memotong_panggilan_llm_dan_langkah_yang_selesai_tetap_ada()
    {
        var runner = new AgentRunner(new HangingLlm(new FakeLlm(Call("cari_piutang")))) { MaxDuration = TimeSpan.FromMilliseconds(300) };

        var outcome = await runner.RunAsync(AgentTestData.Context(), AgentRunTrigger.Manual, step =>
        {
            _steps.Add(step);
            return Task.CompletedTask;
        }, default).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((AgentRunStatus.Failed, true), (outcome.Status, outcome.CanRetry));
        Assert.Equal(["cari_piutang", "llm_error"], _steps.Select(s => s.ToolName));
        Assert.Contains("sudah tersimpan: 1", outcome.Message);
    }

    [Fact]
    public async Task Batas_total_juga_berlaku_untuk_usulan_aturan()
    {
        var context = AgentTestData.Context();
        var proposer = new RuleProposer(new HangingLlm()) { MaxDuration = TimeSpan.FromMilliseconds(200) };

        var (proposal, step) = await proposer.ProposeAsync(context, CollectAction(context, "Toko Y"), "jangan", default)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(proposal.FromLlm);
        Assert.Contains("Batas waktu", step.Output);
    }

    [Fact]
    public async Task Pembatalan_oleh_pengguna_tidak_dianggap_batas_waktu()
    {
        using var request = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AgentRunner(new HangingLlm())
            .RunAsync(AgentTestData.Context(), AgentRunTrigger.Manual, _ => Task.CompletedTask, request.Token));
    }

    [Fact]
    public async Task Menunggu_429_tidak_mengurangi_batas_waktu()
    {
        using var budget = new TimeBudget(TimeSpan.FromMilliseconds(400), default);

        Assert.True(await budget.TryWaitAsync(TimeSpan.FromMilliseconds(700)));
        Assert.False(budget.IsExpired);
        Assert.False(await budget.TryWaitAsync(TimeSpan.FromMinutes(6)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(TimeSpan.FromSeconds(10), budget.Token));
        Assert.True(budget.IsExpired);
    }

    [Fact]
    public async Task Dua_pemanggilan_terakhir_hanya_untuk_mengajukan_rencana()
    {
        var search = Call("proyeksi_kas");
        var llm = new FakeLlm(Call("cari_piutang"), search, search, search, search, search, search, search, search,
            Submit("Tagih keduanya.", ("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")));

        var outcome = await RunAsync(llm, AgentTestData.Context());

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal(10, _steps.Count);
        Assert.Contains("\"sisa_pemanggilan\": 2", Spaced(_steps[7].Output));
        Assert.Contains("hanya untuk ajukan_rencana", _steps[8].Output);
        Assert.Equal([6, 6, 6, 6, 6, 6, 6, 6, 1, 1], llm.ToolCounts);
    }

    [Fact]
    public async Task Simulasi_memberi_status_saran_sisa_dan_tanggal_sah()
    {
        var llm = new FakeLlm(Call("cari_piutang"),
            Simulate(("COLLECT_INVOICE", 7, "2027-01-23")),
            Simulate(("COLLECT_INVOICE", 7, "2027-01-23"), ("COLLECT_INVOICE", 5, "2027-01-23")),
            Simulate(("COLLECT_INVOICE", 7, "2027-01-08")), Text("selesai"));

        await RunAsync(llm, AgentTestData.Context());

        var results = _steps.Skip(1).Take(3).Select(s => JsonSerializer.Deserialize<JsonElement>(s.Output)).ToList();
        Assert.Equal([false, true, false], results.Select(r => r.GetProperty("memenuhi_target").GetBoolean()));
        Assert.Equal(["lanjut_mencari", "ajukan", "lanjut_mencari"], results.Select(r => r.GetProperty("saran").GetString()!.Split(':')[0]));
        Assert.Equal([8, 7, 6], results.Select(r => r.GetProperty("sisa_pemanggilan").GetInt32()));
        var dates = results[2].GetProperty("tanggal_sah").EnumerateObject().Single().Value;
        Assert.Equal(("2027-01-10", "2027-02-24"), (dates.GetProperty("dari").GetString(), dates.GetProperty("sampai").GetString()));
    }

    [Fact]
    public void Tanggal_sah_mengikuti_tanggal_bayar_aturan_dan_penolakan()
    {
        var context = AgentTestData.Context().ForbidCollecting("Toko Y", Jan31);
        var tokoY = context.Cash.Invoices.Single(i => i.Amount == 5_000_000m).Id;
        var po = context.Cash.PurchaseOrders.Single(p => p.Amount == 6_000_000m).Id;
        var end = new DateOnly(2027, 2, 24);

        Assert.Equal((new DateOnly(2027, 1, 26), end), PlanPolicy.ValidDates(context, po));
        Assert.Equal((new DateOnly(2027, 2, 1), end), PlanPolicy.ValidDates(context, tokoY));
        Assert.Null(PlanPolicy.ValidDates(
            context with { Rejected = new HashSet<RejectedAction> { new(PlanActionType.CollectInvoice, tokoY) } }, tokoY));
    }

    [Theory]
    [InlineData("POSTPONE_PO", 6, "2027-01-25", 0)]
    [InlineData("PARTIAL_PAY_PO", 12, "2027-01-25", 0)]
    [InlineData("COLLECT_INVOICE", 5, "2027-01-26", 0)]
    [InlineData("POSTPONE_PO", 6, "2027-01-26", 6)]
    [InlineData("PARTIAL_PAY_PO", 12, "2027-01-26", 6)]
    public async Task Aksi_berpengaruh_nol_ditandai_di_simulasi_dan_ditolak_saat_diajukan(
        string type, int million, string date, int impactMillion)
    {
        // Tanpa aksi ini pun target tetap tercapai, jadi penolakannya hanya karena pengaruh Rp0.
        var context = AgentTestData.Context();
        context.Cash.Entries.Single(e => e.Category == "Gaji").Amount = 10_000_000m;
        var llm = new FakeLlm(Call("cari_piutang"), Call("cari_po"),
            Simulate((type, million, date)), Submit("Pakai aksi ini.", (type, million, date)), Text("selesai"));

        var outcome = await RunAsync(llm, context);

        var row = JsonSerializer.Deserialize<JsonElement>(_steps[2].Output).GetProperty("pengaruh_aksi")[0];
        var submitted = JsonSerializer.Deserialize<JsonElement>(_steps[3].Output);
        Assert.Equal(impactMillion * 1_000_000m, row.GetProperty("pengaruh_kas_target").GetDecimal());
        if (impactMillion > 0)
        {
            Assert.False(row.TryGetProperty("catatan", out _));
            Assert.Equal(AgentRunStatus.Completed, outcome.Status);
            return;
        }
        Assert.Equal("tidak berguna, hapus", row.GetProperty("catatan").GetString());
        Assert.Null(outcome.Draft);
        Assert.Contains($"{type} {row.GetProperty("id").GetString()}", submitted.GetProperty("masalah").GetString());
    }

    [Fact]
    public void Tanggal_sah_semua_po_dimulai_sehari_setelah_target()
    {
        var context = AgentTestData.Context();

        Assert.All(context.Cash.PurchaseOrders, p =>
            Assert.Equal((new DateOnly(2027, 1, 26), new DateOnly(2027, 2, 24)), PlanPolicy.ValidDates(context, p.Id)));
    }

    private static string Spaced(string json) => json.Replace("\":", "\": ").Replace(":  ", ": ");
}
