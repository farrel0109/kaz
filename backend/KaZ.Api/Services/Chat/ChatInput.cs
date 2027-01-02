using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KaZ.Api.Services.Chat;

/// <summary>
/// Pemeriksaan pesan sebelum LLM dipanggil. Yang diperiksa bentuknya, bukan kata-katanya: daftar kata terlarang mudah dihindari,
/// jadi perlindungan utamanya adalah tool yang tidak bisa mengubah data dan pemeriksaan jawaban di AnswerGuard.
/// </summary>
public static partial class ChatInput
{
    private const int ZeroWidthJoiner = 0x200D; // Bagian dari beberapa emoji.

    /// <summary>Pesan kesalahan untuk pemilik, atau null jika pesannya boleh diproses.</summary>
    public static string? FindError(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text)) return "Tulis pertanyaannya dulu.";
        if (text.Length > maxLength) return $"Pertanyaan paling panjang {maxLength} karakter. Pesan ini {text.Length} karakter.";
        return HasHiddenCharacter(text) ? "Pesan berisi karakter yang tidak bisa dibaca. Ketik ulang pertanyaannya." : null;
    }

    /// <summary>Karakter kontrol, baris baru, pengubah arah tulisan, dan karakter tak terlihat bisa menyembunyikan isi pesan dari pemilik.</summary>
    private static bool HasHiddenCharacter(string text)
    {
        for (var i = 0; i < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var length) != System.Buffers.OperationStatus.Done) return true;
            i += length;
            if (rune.Value != ZeroWidthJoiner && Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.PrivateUse or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                return true;
        }
        return false;
    }

    /// <summary>Sapaan atau pertanyaan tentang kemampuan, yang dijawab kode tanpa LLM dan tanpa memakai jatah.</summary>
    public static bool IsIntroduction(string text) =>
        IntroductionPattern().IsMatch(Spaces().Replace(NotWords().Replace(text.ToLowerInvariant(), " "), " ").Trim());

    [GeneratedRegex(@"^(?=.)((halo+|hallo|hai+|hei|hey|hi|hello|permisi|assalamualaikum|(selamat )?(pagi|siang|sore|malam))( (kaz|kak|min|bot))?)? ?"
        + @"((apa (saja )?)?(yang )?(kamu|kaz|kau|anda) (bisa|dapat) (apa( saja| aja)?|bantu apa( saja| aja)?)|(bisa|dapat) (bantu )?apa( saja| aja)?"
        + @"|apa( saja)? yang (bisa|dapat) (kamu|kaz|anda) (lakukan|bantu|jawab)|(kamu|anda) siapa|siapa (kamu|anda)|what can you do|who are you)?( ya| sih)?$")]
    private static partial Regex IntroductionPattern();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NotWords();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
