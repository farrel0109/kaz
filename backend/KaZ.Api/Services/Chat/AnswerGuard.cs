using System.Globalization;
using System.Text.RegularExpressions;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services.Chat;

/// <summary>Memeriksa teks LLM sebelum sampai ke pemilik. Jika ada yang tidak lolos, pemanggil memakai ringkasan dari kode.</summary>
public static partial class AnswerGuard
{
    public const int MaxLength = 700;

    /// <summary>Kutipan instruksi sepanjang ini tidak mungkin kebetulan.</summary>
    private const int LeakWords = 7;

    /// <summary>Tanpa huruf awal yang luluh, misalnya "menandai" dan "mengirim".</summary>
    private const string ChangeStem = "etuju|bayar|hapus|ubah|irim|jalan|catat|andai|lunas|impan|batal|transfer";

    /// <returns>Jawaban dengan nama asli, atau null beserta alasannya jika tidak boleh ditampilkan.</returns>
    public static (string? Text, string? Problem) Check(string raw, AnswerFacts facts, CodeNames codes, string systemInstruction)
    {
        var text = Spaces().Replace(ListMark().Replace(Markdown().Replace(raw, ""), ""), " ").Trim();
        if (text.Length == 0) return (null, "kosong");
        if (text.Length > MaxLength) return (null, "terlalu panjang");
        if (Html().IsMatch(text)) return (null, "berisi HTML");
        if (Link().IsMatch(text)) return (null, "berisi tautan");
        if (text.Any(c => char.IsControl(c) && c != '\n')) return (null, "berisi karakter kontrol");
        if (ActionClaim().IsMatch(text)) return (null, "mengaku mengubah data");
        if (Quotes(text, systemInstruction)) return (null, "mengutip instruksi sistem");

        // Kode yang dikenal diganti nama. Yang tersisa berarti kode karangan, nama tool, atau kode yang ditulis dengan cara lain.
        var withoutCodes = CodeNames.CodePattern().Replace(text, m => codes.Unmask(m.Value) == m.Value ? m.Value : " ");
        if (InternalName().IsMatch(withoutCodes)) return (null, "berisi kode internal");
        // Angka diperiksa sebelum kode diganti nama, karena nama pelanggan boleh berisi angka.
        if (facts.FindMismatch(text) is { } wrong) return (null, $"angka tidak cocok: {wrong}");
        var readable = IsoDate().Replace(text, m => DateOnly.TryParse(m.Value, CultureInfo.InvariantCulture, out var date) ? PlanExplanation.Date(date) : m.Value);
        return (codes.Unmask(readable), null);
    }

    private static bool Quotes(string text, string systemInstruction)
    {
        var source = $" {string.Join(' ', Words(systemInstruction))} ";
        var words = Words(text);
        return Enumerable.Range(0, Math.Max(0, words.Length - LeakWords + 1))
            .Any(i => source.Contains($" {string.Join(' ', words[i..(i + LeakWords)])} ", StringComparison.Ordinal));
    }

    private static string[] Words(string text) => [.. Word().Matches(text.ToLowerInvariant()).Select(m => m.Value)];

    [GeneratedRegex(@"[*`#]|^\s*>+", RegexOptions.Multiline)]
    private static partial Regex Markdown();

    [GeneratedRegex(@"^\s*(?:[-•]|\d{1,2}[.)])\s+", RegexOptions.Multiline)]
    private static partial Regex ListMark();

    [GeneratedRegex(@"[^\S\n]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[<>]|&(?:#\w+|[a-z]{2,8});", RegexOptions.IgnoreCase)]
    private static partial Regex Html();

    [GeneratedRegex(@"://|\bwww\.|\]\s*\(|\b(?:javascript|data|mailto|tel)\s*:\S|@\w|\b[\w-]+\.(?:com|net|org|id|io|me|app|dev|co|xyz|info|link|site|online|ly)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Link();

    /// <summary>Chat tidak punya cara mengubah apa pun, jadi pengakuan seperti ini selalu salah.</summary>
    [GeneratedRegex($@"\b(?:saya|aku|kami|kaz)\s+(?:sudah|telah|berhasil|baru saja)\s+(?:berhasil\s+)?\w*(?:{ChangeStem})"
        + $@"|\b(?:sudah|telah|berhasil)\s+(?:saya|aku|kami)\s+\w*(?:{ChangeStem})"
        + $@"|\bberhasil\s+\w*(?:{ChangeStem})|\b(?:saya|aku|kami)\s+(?:setuju|bayar|hapus|ubah|kirim|jalan|catat|tandai|lunas|simpan|batal)(?:i|kan)?\b"
        + @"|\bi(?:'ve|\s+have)?\s+(?:just\s+|successfully\s+)*(?:approved|paid|deleted|changed|sent|executed|marked|recorded|saved|cancell?ed)", RegexOptions.IgnoreCase)]
    private static partial Regex ActionClaim();

    [GeneratedRegex(@"\w_\w|\b(?:PELANGGAN|SUPPLIER|INV)[\s-]*\d", RegexOptions.IgnoreCase)]
    private static partial Regex InternalName();

    [GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}\b")]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"\w+")]
    private static partial Regex Word();
}
