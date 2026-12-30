using System.Globalization;
using System.Text.RegularExpressions;
using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

public enum CashStatus
{
    Enough,
    BelowMinimum,
    Short
}

/// <summary>Kalimat tentang keadaan kas dibuat kode dari hasil simulasi. LLM hanya menulis alasan memilih aksi.</summary>
public static partial class PlanExplanation
{
    private static readonly string[] Months =
        ["Jan", "Feb", "Mar", "Apr", "Mei", "Jun", "Jul", "Agu", "Sep", "Okt", "Nov", "Des"];

    /// <summary>Mengembalikan pesan kesalahan jika alasan LLM kosong, memuat angka, atau menilai keadaan kas.</summary>
    public static string? ValidateReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return "Alasan setiap aksi wajib diisi.";
        if (NumberPattern().IsMatch(CodeNames.CodePattern().Replace(reason, "")))
            return "Alasan tidak boleh memuat angka, nominal, atau tanggal.";
        return CashClaimPattern().IsMatch(reason)
            ? "Alasan tidak boleh menilai kas cukup, kurang, aman, atau dibandingkan batas minimum. Kalimat itu dibuat sistem."
            : null;
    }

    public static CashStatus StatusOf(CashProjection projection) => projection.TargetMet ? CashStatus.Enough
        : projection.AtTarget.Cash < 0 ? CashStatus.Short
        : CashStatus.BelowMinimum;

    public static string StatusText(CashProjection projection)
    {
        var cash = projection.AtTarget.Cash;
        var minimum = projection.MinimumCash;
        var date = Date(projection.AtTarget.Date);
        return StatusOf(projection) switch
        {
            // Batas minimum Rp0 tidak perlu disebut, karena hanya membuat kalimatnya sulit dibaca.
            CashStatus.Enough when minimum == 0 => $"Kas pada {date} cukup, sisanya {Rupiah(cash)}.",
            CashStatus.Short when minimum == 0 => $"Kas pada {date} kurang {Rupiah(-cash)}.",
            CashStatus.Enough when cash == minimum => $"Kas pada {date} cukup, tepat di batas minimum {Rupiah(minimum)}.",
            CashStatus.Enough => $"Kas pada {date} cukup, {Rupiah(cash - minimum)} di atas batas minimum {Rupiah(minimum)}.",
            CashStatus.BelowMinimum => $"Kas pada {date} di bawah batas minimum {Rupiah(minimum)}, selisihnya {Rupiah(minimum - cash)}.",
            _ => $"Kas pada {date} kurang {Rupiah(minimum - cash)} dari batas minimum {Rupiah(minimum)}."
        };
    }

    public static string InfeasibleText(CashProjection best) =>
        $"Target tidak bisa tercapai. Kas terbaik yang mungkin pada {Date(best.AtTarget.Date)} adalah "
        + $"{Rupiah(best.AtTarget.Cash)}, kurang {Rupiah(best.MinimumCash - best.AtTarget.Cash)} dari batas minimum.";

    public static string Build(CashProjection projection, bool infeasible) => string.Join(" ",
        projection.Warnings.Select(w => Warning(w, projection)).OfType<string>().Select(w => $"Peringatan: {w}")
            .Prepend(infeasible ? InfeasibleText(projection) : StatusText(projection)));

    /// <summary>Null jika keadaannya sudah disebut di kalimat status.</summary>
    public static string? Warning(CashWarning warning, CashProjection projection) => warning switch
    {
        CashWarning.LowestBelowMinimum =>
            $"Kas turun sampai {Rupiah(projection.Lowest.Cash)} pada {Date(projection.Lowest.Date)}, di bawah batas minimum {Rupiah(projection.MinimumCash)}.",
        CashWarning.NoReserve => "Tanpa cadangan, kas sempat tersisa Rp0.",
        CashWarning.DependsOnUncertainCash =>
            $"Hasil ini bergantung pada kas yang belum pasti. Kas pasti pada {Date(projection.AtTarget.Date)} hanya {Rupiah(projection.AtTarget.CertainCash)}.",
        _ => null
    };

    public static string Rupiah(decimal amount) =>
        (amount < 0 ? "-Rp" : "Rp") + Math.Abs(amount).ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');

    public static string Date(DateOnly date) => $"{date.Day} {Months[date.Month - 1]} {date.Year}";

    [GeneratedRegex(@"\d|\b(ribu|juta|miliar|triliun)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberPattern();

    // Hanya penilaian yang mengikuti kata kas, supaya "stoknya masih cukup" tetap boleh.
    [GeneratedRegex(
        @"\b(batas|kas) minimum\b|\b(kas|saldo)\b(\W+\w+){0,4}?\W+(cukup|mencukupi|kurang|aman|negatif|minus|di atas|di bawah)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex CashClaimPattern();
}
