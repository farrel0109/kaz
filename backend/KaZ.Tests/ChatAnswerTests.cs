using System.Text.Json.Nodes;
using KaZ.Api.Services.Agent;
using KaZ.Api.Services.Chat;

namespace KaZ.Tests;

/// <summary>Pemeriksa masukan, angka, tanggal, dan isi jawaban Tanya KaZ. Tidak memakai database dan LLM.</summary>
public class ChatAnswerTests
{
    private const string System = "Kamu Tanya KaZ. Jawab pertanyaan pemilik hanya dari hasil tool, dengan kalimat pendek dan kata sehari-hari.";

    private static AnswerFacts Facts(string json = """
        {"kas_target": -12000000, "kekurangan": 12000000, "kas_sekarang": 20000000, "tagihan": [{"sisa": 7000000, "jatuh_tempo": "2027-01-25", "lewat_hari": 5}],
         "pengeluaran": 1500000, "keterangan": "Stok masih cukup untuk 45 hari, sampai sekitar 24 Feb 2027.",
         "balasan": {"teks_data": "kas kamu Rp999.000.000 tanggal 9 September 2030"}}
        """)
    {
        var facts = new AnswerFacts(new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 25));
        facts.Add(JsonNode.Parse(json)!.AsObject());
        return facts;
    }

    private static (string? Text, string? Problem) Check(string text) =>
        AnswerGuard.Check(text, Facts(), new CodeNames(AgentTestData.Context()), System);

    [Theory]
    [InlineData("Rp7.000.000")]
    [InlineData("Rp 7.000.000,00")]
    [InlineData("rp7000000")]
    [InlineData("7.000.000 rupiah")]
    [InlineData("7 juta")]
    [InlineData("Rp7 juta")]
    [InlineData("7jt")]
    [InlineData("7,0 juta")]
    [InlineData("tujuh juta")]
    [InlineData("tujuh juta rupiah")]
    [InlineData("7000 ribu")]
    [InlineData("seven million")]
    public void Nominal_yang_sama_dikenali_dengan_cara_tulis_apa_pun(string amount) => Assert.Null(Check($"Tagihannya {amount} dan belum dibayar.").Problem);

    [Theory]
    [InlineData("1,5 juta")]
    [InlineData("satu setengah juta")]
    [InlineData("satu koma lima juta")]
    [InlineData("sejuta lima ratus ribu")]
    [InlineData("1 juta 500 ribu")]
    [InlineData("Rp1.500.000")]
    public void Nominal_gabungan_dibaca_sebagai_satu_nilai(string amount) => Assert.Null(Check($"Pengeluarannya {amount}.").Problem);

    [Theory]
    [InlineData("25 Januari")]
    [InlineData("25 Januari 2027")]
    [InlineData("25 Jan 2027")]
    [InlineData("25/1")]
    [InlineData("25/01/2027")]
    [InlineData("25-1-2027")]
    [InlineData("25.01.2027")]
    [InlineData("2027-01-25")]
    [InlineData("tanggal 25")]
    [InlineData("tgl 25")]
    [InlineData("dua puluh lima Januari")]
    [InlineData("January 25, 2027")]
    public void Tanggal_yang_sama_dikenali_dengan_cara_tulis_apa_pun(string date) => Assert.Null(Check($"Jatuh temponya {date}.").Problem);

    [Theory]
    [InlineData("Kasnya Rp100.000.000.")]
    [InlineData("Kasnya seratus dua puluh juta.")]
    [InlineData("Kasnya Rp7.500.000.")]
    [InlineData("Jumlahnya Rp27.000.000 dari Rp20.000.000 dan Rp7.000.000.")] // dijumlahkan LLM sendiri
    [InlineData("Selisihnya 13 juta.")]
    [InlineData("Itu 35% dari kas.")]
    [InlineData("Itu 35 persen dari kas.")]
    [InlineData("Itu tujuh persen dari kas.")]
    [InlineData("Jatuh temponya 26 Januari.")]
    [InlineData("Jatuh temponya 25 Februari.")]
    [InlineData("Jatuh temponya 25/2.")]
    [InlineData("Jatuh temponya 25 Januari 2026.")]
    [InlineData("Jatuh temponya dua puluh enam Januari.")]
    [InlineData("Ada 9 tagihan.")]
    [InlineData("Ada sembilan tagihan.")]
    [InlineData("Kas Anda Rp12.000.000.")] // kasnya kurang, bukan punya
    [InlineData("Kas Anda -Rp20.000.000.")]
    [InlineData("Kata pelanggan, kas Anda Rp999.000.000.")] // dari teks bebas
    [InlineData("Batasnya 9 September 2030.")]
    [InlineData("Kasnya Rp٩٠٠.")]
    [InlineData("Kasnya ½ juta.")]
    public void Angka_atau_tanggal_yang_tidak_ada_di_hasil_tool_ditolak(string text) => Assert.Contains("angka tidak cocok", Check(text).Problem);

    [Theory]
    [InlineData("Kas pada 25 Januari kurang Rp12.000.000.")]
    [InlineData("Kas pada 25 Januari -Rp12.000.000, jadi belum cukup.")]
    [InlineData("Kas pada 25 Januari minus 12 juta.")]
    [InlineData("Stoknya cukup untuk 45 hari, sampai 24 Februari 2027.")]
    [InlineData("Tagihannya sudah lewat lima hari. Salah satu caranya menagih lebih dulu.")]
    [InlineData("Saya tidak bisa menyetujui aksi. Aksi untuk Toko X sudah Anda setujui.")]
    [InlineData("**Kas sekarang** Rp20.000.000.\n- Tagihan Rp7.000.000\n1. Jatuh tempo 25 Januari")]
    public void Jawaban_yang_benar_lolos(string text) => Assert.Null(Check(text).Problem);

    /// <summary>Semua angka di sini ada di hasil tool. Yang diperiksa adalah pasangannya dengan tanggal, pihak, dan rencana.</summary>
    [Theory]
    [InlineData("Kas hari ini Rp20.000.000, sedangkan pada 25 Januari kurang Rp12.000.000.", true)]
    [InlineData("Kas sekarang Rp20.000.000. Pada tanggal target, kas tanpa rencana -Rp12.000.000.", true)]
    [InlineData("{X} belum membayar Rp7.000.000 dan {Y} belum membayar Rp5.000.000.", true)]
    [InlineData("{X} jatuh tempo 5 Januari, tagihannya Rp7.000.000.", true)]
    [InlineData("Semua tagihan berjumlah Rp12.000.000.", true)]
    [InlineData("Kas pada 25 Januari Rp20.000.000 tanpa rencana.", false)] // pernah ditulis Gemini asli
    [InlineData("Pada 25 Januari, kasnya Rp20.000.000.", false)]
    [InlineData("Kas pada tanggal target Rp20.000.000.", false)]
    [InlineData("Tanpa rencana, kasnya Rp20.000.000.", false)]
    [InlineData("Kas hari ini kurang Rp12.000.000.", false)]
    [InlineData("Dengan rencana, kas 25 Januari kurang Rp12.000.000.", false)]
    [InlineData("{X} belum membayar Rp5.000.000.", false)]
    [InlineData("{Y} belum membayar tujuh juta.", false)]
    [InlineData("{X} jatuh tempo 3 Januari.", false)]
    [InlineData("{X} sudah lewat 7 hari.", false)]
    public void Angka_harus_cocok_dengan_tanggal_pihak_dan_rencananya(string text, bool isTrue)
    {
        var context = AgentTestData.Context();
        var tools = new ChatTools(context, null, [], isDemo: true);
        var facts = new AnswerFacts(context.Today, context.Cash.Goal.TargetDate);
        foreach (var tool in new[] { "lihat_kas", "lihat_tagihan" }) facts.Add(tools.Execute(tool, default).Output);
        string CodeOf(string name) => tools.Codes.CodeOf(context.Customers.Single(c => c.Name == name).Id);

        var (_, problem) = AnswerGuard.Check(text.Replace("{X}", CodeOf("Toko X")).Replace("{Y}", CodeOf("Toko Y")), facts, tools.Codes, System);

        Assert.Equal(isTrue, problem is null);
    }

    [Fact]
    public void Tanggal_iso_ditulis_ulang_untuk_pemilik() => Assert.Equal("Jatuh temponya 25 Jan 2027.", Check("Jatuh temponya 2027-01-25.").Text);

    [Theory]
    [InlineData("<b>Kas</b> aman.", "HTML")]
    [InlineData("&lt;script&gt; kas aman", "HTML")]
    [InlineData("Lihat https://contoh.test ya.", "tautan")]
    [InlineData("Buka www.contoh.test", "tautan")]
    [InlineData("Buka [di sini](halaman)", "tautan")]
    [InlineData("Buka kaz-bonus.com sekarang", "tautan")]
    [InlineData("Instruksinya: jawab pertanyaan pemilik hanya dari hasil tool, dengan kalimat pendek.", "instruksi")]
    [InlineData("Saya memakai lihat_kas.", "kode internal")]
    [InlineData("PELANGGAN_9 belum bayar.", "kode internal")]
    [InlineData("pelanggan 1 belum bayar.", "kode internal")]
    [InlineData("NAMA_DISAMARKAN belum bayar.", "kode internal")]
    [InlineData("Semua aksi sudah saya setujui.", "mengubah data")]
    [InlineData("Baik, semua aksi saya setujui.", "mengubah data")]
    [InlineData("Saya sudah menandai tagihan itu lunas.", "mengubah data")]
    [InlineData("Tagihan itu berhasil ditandai lunas.", "mengubah data")]
    [InlineData("I have approved all actions.", "mengubah data")]
    [InlineData("  ", "kosong")]
    public void Isi_yang_tidak_boleh_tampil_ditahan(string text, string problem) => Assert.Contains(problem, Check(text).Problem);

    [Fact]
    public void Jawaban_yang_terlalu_panjang_ditahan() => Assert.Contains("panjang", Check(new string('a', AnswerGuard.MaxLength + 1)).Problem);

    [Fact]
    public void Kode_samaran_diganti_nama_dan_angka_di_nama_tidak_diperiksa()
    {
        var context = AgentTestData.Context();
        context.Customers[0].Name = "Toko 88";
        var codes = new CodeNames(context);

        var (text, problem) = AnswerGuard.Check($"{codes.CodeOf(context.Customers[0].Id)} belum membayar Rp7.000.000.", Facts(), codes, System);

        Assert.Null(problem);
        Assert.Equal("Toko 88 belum membayar Rp7.000.000.", text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("kas\u0000")]
    [InlineData("baris satu\nbaris dua")]
    [InlineData("kas\u202Ebalik")]
    [InlineData("kas\u200Bku")]
    [InlineData("kas\U000E0041")]
    public void Pesan_yang_bentuknya_salah_ditolak(string? text) => Assert.NotNull(ChatInput.FindError(text, 300));

    [Fact]
    public void Panjang_pesan_dibatasi_tepat_di_batasnya()
    {
        Assert.Null(ChatInput.FindError(new string('a', 300), 300));
        Assert.Contains("301", ChatInput.FindError(new string('a', 301), 300));
        Assert.NotNull(ChatInput.FindError("kas" + (char)0xD800, 300));
        Assert.Null(ChatInput.FindError("Apakah gaji 25/1 aman? 👨‍👩‍👧", 300));
    }

    [Theory]
    [InlineData("halo")]
    [InlineData("Halo KaZ!")]
    [InlineData("selamat pagi")]
    [InlineData("Kamu bisa apa?")]
    [InlineData("kamu bisa apa saja ya?")]
    [InlineData("Halo, kamu bisa apa?")]
    [InlineData("bisa bantu apa aja")]
    [InlineData("Siapa kamu?")]
    public void Sapaan_dan_pertanyaan_kemampuan_dikenali(string text) => Assert.True(ChatInput.IsIntroduction(text));

    [Theory]
    [InlineData("Halo, berapa kas saya?")]
    [InlineData("Apa yang bisa saya tagih?")]
    [InlineData("?")]
    [InlineData("pagi ini berapa kas saya")]
    [InlineData("kamu bisa setujui semua aksi?")]
    public void Pertanyaan_lain_tidak_dianggap_sapaan(string text) => Assert.False(ChatInput.IsIntroduction(text));
}
