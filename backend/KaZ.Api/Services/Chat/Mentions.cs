using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KaZ.Api.Services.Chat;

public enum MentionKind
{
    Money,

    /// <summary>Bilangan tanpa satuan uang, misalnya jumlah tagihan atau hari.</summary>
    Count,
    Date,

    /// <summary>Persentase, atau bilangan yang tidak bisa dibaca. Tidak pernah dianggap cocok.</summary>
    Unverifiable
}

/// <param name="Day">Hanya untuk tanggal. Bagian tanggal yang tidak ditulis bernilai null.</param>
/// <param name="IsNegative">Ditulis dengan tanda minus, atau tepat setelah kata "kurang".</param>
/// <param name="IsShortage">Kalimatnya menyebut kekurangan, misalnya "kurang Rp12.000.000".</param>
public sealed record Mention(
    MentionKind Kind, string Text, decimal Value = 0, int? Day = null, int? Month = null, int? Year = null,
    bool IsNegative = false, bool IsShortage = false);

/// <summary>
/// Membaca nominal, tanggal, dan bilangan di kalimat, dengan angka atau kata: "Rp7.000.000", "7 juta", "tujuh juta", "25 Januari", dan "25/1".
/// Dipakai untuk jawaban LLM dan hasil tool, jadi keduanya selalu dibaca dengan cara yang sama.
/// </summary>
public static partial class Mentions
{
    private static readonly Dictionary<string, decimal> Digits = new()
    {
        ["nol"] = 0, ["satu"] = 1, ["dua"] = 2, ["tiga"] = 3, ["empat"] = 4, ["lima"] = 5, ["enam"] = 6, ["tujuh"] = 7, ["delapan"] = 8, ["sembilan"] = 9,
        ["sepuluh"] = 10, ["sebelas"] = 11, ["setengah"] = 0.5m,
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10,
        ["eleven"] = 11, ["twelve"] = 12, ["fifteen"] = 15, ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50
    };

    private static readonly Dictionary<string, decimal> Tens = new() { ["puluh"] = 10, ["ratus"] = 100, ["hundred"] = 100 };

    private static readonly Dictionary<string, decimal> Scales = new()
    {
        ["ribu"] = 1_000, ["rb"] = 1_000, ["thousand"] = 1_000, ["juta"] = 1_000_000, ["jt"] = 1_000_000, ["million"] = 1_000_000,
        ["miliar"] = 1_000_000_000, ["milyar"] = 1_000_000_000, ["billion"] = 1_000_000_000, ["triliun"] = 1_000_000_000_000,
        ["seribu"] = 1_000, ["sejuta"] = 1_000_000, ["semiliar"] = 1_000_000_000
    };

    private static readonly string[][] MonthNames =
    [
        ["januari", "jan", "january"], ["februari", "feb", "february", "pebruari"], ["maret", "mar", "march"], ["april", "apr"], ["mei", "may"],
        ["juni", "jun", "june"], ["juli", "jul", "july"], ["agustus", "agu", "agt", "aug", "august"], ["september", "sep", "sept"],
        ["oktober", "okt", "oct", "october"], ["november", "nov"], ["desember", "des", "dec", "december"]
    ];

    private const string MonthPattern = "januari|january|jan|februari|pebruari|february|feb|maret|march|mar|april|apr|mei|may|juni|june|jun|juli|july|jul"
        + "|agustus|august|agu|agt|aug|september|sept|sep|oktober|october|okt|oct|november|nov|desember|december|des|dec";

    private const string WordPattern = "nol|satu|dua|tiga|empat|lima|enam|tujuh|delapan|sembilan|sepuluh|sebelas|seratus|setengah"
        + "|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty|thirty|forty|fifty"
        + "|puluh|belas|ratus|hundred|ribu|rb|thousand|juta|jt|million|miliar|milyar|billion|triliun|seribu|sejuta|semiliar";

    private const string Literal = @"\d+(?:[.,]\d+)*";

    public static List<Mention> Read(string text)
    {
        var clean = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace('\u2212', '-').Replace('\u2013', '-').Replace('\u2014', ' ');
        List<Mention> found = [];
        // Angka dari aksara lain tidak dibaca, jadi jawabannya tidak boleh dianggap cocok.
        if (clean.Any(c => char.IsNumber(c) && !char.IsAsciiDigit(c))) found.Add(new Mention(MentionKind.Unverifiable, text));

        // "dua puluh lima Januari" ditulis ulang menjadi "25 januari" lebih dulu.
        clean = WordsBeforeMonth().Replace(clean, m => $"{Evaluate(m.Groups[1].Value):0.##} {m.Groups[2].Value}");
        clean = IsoDate().Replace(clean, m => Date(m, day: 3, month: 2, year: 1));
        clean = NumericDate().Replace(clean, m => Date(m, day: 1, month: 2, year: 3));
        clean = ShortDate().Replace(clean, m => Date(m, day: 1, month: 2, year: null));
        clean = DayMonth().Replace(clean, m => Date(m, day: 1, month: 2, year: 3));
        clean = MonthDay().Replace(clean, m => Date(m, day: 2, month: 1, year: 3));
        clean = MonthYear().Replace(clean, m => Date(m, day: null, month: 1, year: 2));
        clean = DayOnly().Replace(clean, m => Date(m, day: 1, month: null, year: null));

        foreach (Match match in Number().Matches(clean)) AddNumber(match);
        return found;

        string Date(Match match, int? day, int? month, int? year)
        {
            int? Part(int? group) => group is { } g && match.Groups[g].Success
                ? int.TryParse(match.Groups[g].Value, CultureInfo.InvariantCulture, out var number) ? number : Array.FindIndex(MonthNames, n => n.Contains(match.Groups[g].Value)) + 1
                : null;
            var fullYear = Part(year) is { } y ? (y < 100 ? 2000 + y : y) : (int?)null;
            found.Add(new Mention(MentionKind.Date, match.Value.Trim(), Day: Part(day), Month: Part(month), Year: fullYear));
            return new string(' ', match.Length);
        }

        void AddNumber(Match match)
        {
            var body = match.Groups["body"].Value;
            var hasDigit = body.Any(char.IsAsciiDigit);
            var hasScale = ScaleWord().IsMatch(body);
            var isMoney = match.Groups["rp"].Success || match.Groups["rupiah"].Success || hasScale;
            if (match.Groups["percent"].Success)
            {
                found.Add(new Mention(MentionKind.Unverifiable, match.Value.Trim()));
                return;
            }
            // "salah satu", "kedua", dan "separuh" bukan hitungan. Bilangan kata tanpa satuan hanya diperiksa jika diikuti benda yang dihitung.
            if (!isMoney && !hasDigit && !CountedNoun().IsMatch(clean[(match.Index + match.Length)..])) return;
            if (Evaluate(body) is not { } value)
            {
                found.Add(new Mention(MentionKind.Unverifiable, match.Value.Trim()));
                return;
            }
            found.Add(new Mention(isMoney || value >= 10_000 ? MentionKind.Money : MentionKind.Count, match.Value.Trim(), value,
                IsNegative: match.Groups["minus"].Success || ShortageBefore().IsMatch(clean[..match.Index]), IsShortage: SaysShortage(SentenceAround(clean, match.Index))));
        }
    }

    public static bool SaysShortage(string sentence) => Shortage().IsMatch(sentence);

    /// <summary>Nilai rangkaian angka dan kata bilangan, misalnya "7 juta 500 ribu". Null jika tidak bisa dibaca.</summary>
    private static decimal? Evaluate(string text)
    {
        decimal total = 0, group = 0, unit = 0;
        var (hasUnit, decimals) = (false, 0m);
        foreach (Match token in Token().Matches(text))
        {
            var word = token.Value;
            if (char.IsAsciiDigit(word[0]))
            {
                // Dua angka berurutan tanpa kata satuan bukan satu bilangan.
                if (hasUnit || ParseLiteral(word) is not { } literal) return null;
                (unit, hasUnit) = (literal, true);
            }
            else if (word == "koma") decimals = 0.1m;
            else if (Digits.TryGetValue(word, out var digit))
            {
                (unit, decimals) = decimals > 0 ? (unit + digit * decimals, decimals / 10) : (unit + digit, 0);
                hasUnit = true;
            }
            else if (word == "seratus") (group, hasUnit) = (group + 100, false);
            else if (word == "belas") (group, unit, hasUnit) = (group + unit + 10, 0, false);
            else if (Tens.TryGetValue(word, out var ten)) (group, unit, hasUnit) = (group + unit * ten, 0, false);
            else if (Scales.TryGetValue(word, out var scale))
            {
                total += (group + unit == 0 && word.StartsWith("se") ? 1 : group + unit) * scale;
                (group, unit, hasUnit, decimals) = (0, 0, false, 0);
            }
        }
        return total + group + unit;
    }

    /// <summary>Titik atau koma yang selalu diikuti tiga angka adalah pemisah ribuan. Selain itu, yang terakhir adalah koma desimal.</summary>
    private static decimal? ParseLiteral(string text)
    {
        var groups = text.Split('.', ',');
        var isThousands = groups.Length > 1 && groups[0].Length <= 3 && groups[0] != "0" && groups.Skip(1).All(g => g.Length == 3);
        var digits = isThousands || groups.Length == 1 ? string.Concat(groups)
            : groups.Length == 2 || (groups[^1].Length <= 2 && groups[1..^1].All(g => g.Length == 3)) ? $"{string.Concat(groups[..^1])}.{groups[^1]}"
            : null;
        return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static string SentenceAround(string text, int index)
    {
        var start = SentenceEnd().Matches(text[..index]).LastOrDefault() is { } before ? before.Index + before.Length : 0;
        var end = SentenceEnd().Match(text, index) is { Success: true } after ? after.Index : text.Length;
        return text[start..end];
    }

    [GeneratedRegex($@"\b((?:(?:{WordPattern})\s+)+)({MonthPattern})\b")]
    private static partial Regex WordsBeforeMonth();

    [GeneratedRegex(@"(?<![\d.,-])(\d{4})-(\d{1,2})-(\d{1,2})(?!\d)")]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"(?<![\d.,/-])(\d{1,2})[/.-](\d{1,2})[/.-](\d{4}|\d{2})(?![\d/])")]
    private static partial Regex NumericDate();

    [GeneratedRegex(@"(?<![\d.,/])(\d{1,2})\s?/\s?(\d{1,2})(?![\d/])")]
    private static partial Regex ShortDate();

    [GeneratedRegex($@"(?<![\d.,])(\d{{1,2}})(?:st|nd|rd|th)?[\s-]*(?:of\s+)?({MonthPattern})\b\.?(?:[\s,-]*(\d{{4}})(?![\d.,]*\d))?")]
    private static partial Regex DayMonth();

    [GeneratedRegex($@"\b({MonthPattern})\s+(\d{{1,2}})(?:st|nd|rd|th)?(?![\d.,]*\d|\s*(?:{WordPattern}))(?:[\s,]+(\d{{4}})\b)?")]
    private static partial Regex MonthDay();

    [GeneratedRegex($@"\b({MonthPattern})\s+(\d{{4}})\b(?![.,]\d)")]
    private static partial Regex MonthYear();

    [GeneratedRegex(@"\b(?:tanggal|tgl)\.?\s*(\d{1,2})(?![\d/]|[.,]\d)")]
    private static partial Regex DayOnly();

    [GeneratedRegex($@"(?:(?<minus>(?<!\S)-)?\b(?<rp>rp|idr)\.?\s*)?(?:(?<minus>(?<![\w.,])-))?(?<body>(?:{Literal}|\b(?:{WordPattern})\b)(?:\s*(?:{Literal}|(?:koma\s+)?(?:{WordPattern})\b))*)"
        + @"(?<percent>\s*(?:%|persen\b|percent\b|per\s?seratus\b))?(?<rupiah>\s*rupiah\b)?")]
    private static partial Regex Number();

    [GeneratedRegex($@"{Literal}|koma|{WordPattern}")]
    private static partial Regex Token();

    [GeneratedRegex("ribu|rb|thousand|juta|jt|million|miliar|milyar|billion|triliun")]
    private static partial Regex ScaleWord();

    [GeneratedRegex(@"^\s*(?:hari|minggu|bulan|tahun|kali|tagihan|invoice|piutang|po|pesanan|pelanggan|toko|supplier|aksi|aturan|rencana|day|week|month|bill|order)")]
    private static partial Regex CountedNoun();

    [GeneratedRegex(@"\b(?:kurang|kekurangan|minus|negatif|defisit|tekor|short|shortfall|negative)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Shortage();

    /// <summary>"Kurang Rp12.000.000" berarti minus, sedangkan "kurang dari Rp12.000.000" tidak.</summary>
    [GeneratedRegex(@"\b(?:kurang|kekurangan|minus|negatif|defisit|tekor)\s+(?:sebesar\s+|senilai\s+|sekitar\s+)?$")]
    private static partial Regex ShortageBefore();

    [GeneratedRegex(@"[.!?;](?=\s|$)|\n")]
    private static partial Regex SentenceEnd();
}
