using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services.Chat;

/// <summary>
/// Angka dan tanggal yang boleh muncul di jawaban, diambil dari hasil tool untuk pertanyaan ini saja.
/// Setiap angka diingat bersama tanggal, pihak, dan keadaannya. Jadi kas hari ini tidak bisa ditulis sebagai kas tanggal target, dan tagihan Toko X tidak bisa ditulis sebagai tagihan Toko Y.
/// Teks bebas dari pemilik atau pelanggan tidak ikut, jadi "kas Rp500 juta" di balasan pelanggan tidak membuat angka itu sah.
/// </summary>
public sealed partial class AnswerFacts(DateOnly today, DateOnly target)
{
    /// <summary>Penanda teks bebas di hasil tool.</summary>
    public const string FreeText = "teks_data";

    private const string WithoutPlan = "tanpa_rencana", WithPlan = "dengan_rencana";

    /// <summary>Keterangan kosong berarti angkanya berlaku umum, misalnya jumlah semua tagihan.</summary>
    private sealed record Place(HashSet<DateOnly> Dates, HashSet<string> Parties, string? Plan);

    private readonly List<(decimal Value, Place Place)> _numbers = [];
    private readonly List<(DateOnly Date, Place Place)> _dates = [(today, new([], [], null)), (target, new([], [], null))];

    public void Add(JsonObject output) => Add(output, new([], [], null), isShortage: false);

    private void Add(JsonNode? node, Place place, bool isShortage)
    {
        switch (node)
        {
            case JsonObject row:
                var texts = row.Where(p => p.Key != FreeText && p.Value is JsonValue v && v.GetValueKind() == JsonValueKind.String).Select(p => p.Value!.ToString()).ToList();
                var parties = texts.Where(t => PartyCode().Match(t).Length == t.Length).ToHashSet();
                // Tanggal hanya berlaku untuk angka di baris yang sama. Pihak dan keadaan berlaku juga untuk rincian di dalamnya.
                var inner = new Place([.. texts.Select(ReadIso).OfType<DateOnly>()], parties.Count > 0 ? parties : place.Parties, place.Plan);
                foreach (var (key, value) in row)
                    if (key != FreeText)
                        Add(value, key is WithoutPlan or WithPlan ? inner with { Plan = key } : inner, key.StartsWith("kekurangan", StringComparison.Ordinal));
                break;
            case JsonArray list:
                foreach (var item in list) Add(item, place, isShortage);
                break;
            case JsonValue value when value.GetValueKind() == JsonValueKind.Number:
                var number = decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
                _numbers.Add((isShortage ? -number : number, place));
                break;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                AddText(value.ToString(), place, isShortage);
                break;
        }
    }

    private void AddText(string text, Place place, bool isShortage)
    {
        if (ReadIso(text) is { } date)
        {
            _dates.Add((date, place));
            return;
        }
        foreach (var sentence in SentenceEnd().Split(text))
        {
            var mentions = Mentions.Read(CodeNames.CodePattern().Replace(sentence, " "));
            var dates = mentions.Select(ToDate).OfType<DateOnly>().ToHashSet();
            var parties = PartyCode().Matches(sentence).Select(m => m.Value).ToHashSet();
            var own = new Place(dates.Count > 0 ? dates : place.Dates, parties.Count > 0 ? parties : place.Parties, place.Plan);
            _dates.AddRange(dates.Select(d => (d, own)));
            // Kekurangan disimpan negatif, supaya "kas Anda Rp12.000.000" tidak dianggap benar saat kasnya kurang Rp12.000.000.
            _numbers.AddRange(mentions.Where(m => m.Kind is MentionKind.Money or MentionKind.Count)
                .Select(m => (m.IsNegative || m.IsShortage || isShortage ? -m.Value : m.Value, own)));
        }
    }

    /// <summary>Angka atau tanggal pertama yang tidak cocok dengan hasil tool. Null jika semuanya cocok.</summary>
    /// <param name="text">Jawaban yang masih memakai kode pihak.</param>
    public string? FindMismatch(string text)
    {
        foreach (var sentence in SentenceEnd().Split(text))
        {
            var isShortage = Mentions.SaysShortage(sentence);
            var open = new Place([], [], null);
            foreach (var clause in ClauseEnd().Split(sentence))
            {
                var mentions = Mentions.Read(CodeNames.CodePattern().Replace(clause, " ")).ConvertAll(m => m with { IsShortage = isShortage });
                var parties = PartyCode().Matches(clause).Select(m => m.Value).ToHashSet();
                // Keterangan di potongan sebelumnya masih berlaku jika potongan itu belum menyebut angka: "Pada 25 Januari, kasnya Rp1.000.000".
                var place = new Place(DatesOf(clause, mentions) is { Count: > 0 } dates ? dates : open.Dates, parties.Count > 0 ? parties : open.Parties, PlanOf(clause) ?? open.Plan);
                if (mentions.Find(m => !Supports(m, place)) is { } wrong) return wrong.Text;
                open = mentions.Exists(m => m.Kind != MentionKind.Date) ? new([], [], null) : place;
            }
        }
        return null;
    }

    private bool Supports(Mention mention, Place place) => mention.Kind switch
    {
        MentionKind.Date => _dates.Exists(d => IsSame(mention, d.Date) && Fits(d.Place.Parties, place.Parties)),
        MentionKind.Count => _numbers.Exists(n => HasValue(mention, n.Value) && Fits(n.Place.Parties, place.Parties)),
        // "Tanpa rencana" harus memakai angka tanpa rencana, sedangkan angka umum tidak cukup.
        MentionKind.Money => _numbers.Exists(n => HasValue(mention, n.Value) && Fits(n.Place.Parties, place.Parties)
            && Fits(n.Place.Dates, place.Dates) && (place.Plan is null || n.Place.Plan == place.Plan)),
        _ => false
    };

    private static bool Fits<T>(HashSet<T> fact, HashSet<T> said) => fact.Count == 0 || said.Count == 0 || fact.Overlaps(said);

    private static bool HasValue(Mention mention, decimal value) =>
        mention.IsNegative ? value == -mention.Value : value == mention.Value || (mention.IsShortage && value == -mention.Value);

    private static bool IsSame(Mention mention, DateOnly date) =>
        (mention.Day is null || date.Day == mention.Day) && (mention.Month is null || date.Month == mention.Month) && (mention.Year is null || date.Year == mention.Year);

    /// <summary>Tanggal yang diterangkan potongan kalimat. "Sebelum" dan "sampai" adalah rentang, jadi angkanya boleh dari tanggal lain.</summary>
    private HashSet<DateOnly> DatesOf(string clause, List<Mention> mentions)
    {
        if (Range().IsMatch(clause)) return [];
        HashSet<DateOnly> dates = [.. _dates.Select(d => d.Date).Where(d => mentions.Exists(m => m.Kind == MentionKind.Date && IsSame(m, d)))];
        if (Now().IsMatch(clause)) dates.Add(today);
        if (TargetDay().IsMatch(clause)) dates.Add(target);
        return dates;
    }

    private static string? PlanOf(string clause) => (SaysWithout().IsMatch(clause), SaysWith().IsMatch(clause)) switch
    {
        (true, false) => WithoutPlan,
        (false, true) => WithPlan,
        _ => null
    };

    private static DateOnly? ReadIso(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static DateOnly? ToDate(Mention mention) => mention is { Kind: MentionKind.Date, Day: { } day, Month: { } month, Year: { } year }
        && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;

    [GeneratedRegex(@"\b(?:PELANGGAN|SUPPLIER)_\d+\b")]
    private static partial Regex PartyCode();

    [GeneratedRegex(@"(?<=[.!?;])\s+|\n")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"[:(]\s|,\s(?!\d{4}\b)|\s(?:dan|serta|sedangkan|sementara|tetapi|tapi|namun|lalu|kemudian|karena|sehingga|and|but|while)\s", RegexOptions.IgnoreCase)]
    private static partial Regex ClauseEnd();

    [GeneratedRegex(@"\b(?:sebelum|sampai|hingga|menjelang|setelah|sejak|antara|before|until|after)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Range();

    [GeneratedRegex(@"\b(?:hari ini|saat ini|(?<!rencana\s)sekarang|today|now)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Now();

    [GeneratedRegex(@"\btanggal target\b|\b(?:pada|saat|di) target\b", RegexOptions.IgnoreCase)]
    private static partial Regex TargetDay();

    [GeneratedRegex(@"\btanpa (?:rencana|tindakan|aksi)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SaysWithout();

    [GeneratedRegex(@"\b(?:dengan|jika|kalau|bila|setelah) (?:menjalankan |mengikuti |ada )?rencana\b", RegexOptions.IgnoreCase)]
    private static partial Regex SaysWith();
}
