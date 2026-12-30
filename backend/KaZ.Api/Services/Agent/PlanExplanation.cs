using System.Globalization;
using System.Text.RegularExpressions;
using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

/// <summary>LLM hanya menulis kalimat dengan penanda. Semua angka diisi kode dari hasil simulasi.</summary>
public static partial class PlanExplanation
{
    public const string Placeholders = "{kas_target}, {kas_terendah}, {tanggal_terendah}, {kas_minimum}, {tanggal_target}";
    private static readonly string[] Months =
        ["Jan", "Feb", "Mar", "Apr", "Mei", "Jun", "Jul", "Agu", "Sep", "Okt", "Nov", "Des"];

    /// <summary>Mengembalikan pesan kesalahan jika LLM menulis angka sendiri atau memakai penanda yang tidak dikenal.</summary>
    public static string? Validate(string template)
    {
        if (string.IsNullOrWhiteSpace(template)) return "Penjelasan wajib diisi.";
        var text = CodeNames.CodePattern().Replace(PlaceholderPattern().Replace(template, ""), "");
        return NumberPattern().IsMatch(text) || text.Contains('{')
            ? $"Jangan menulis angka, tanggal, atau penanda lain. Pakai penanda ini: {Placeholders}."
            : null;
    }

    public static string Build(string template, CashGoal goal, CashProjection projection, bool infeasible)
    {
        var text = PlaceholderPattern().Replace(template, m => m.Groups[1].Value switch
        {
            "kas_target" => Rupiah(projection.AtTarget.Cash),
            "kas_terendah" => Rupiah(projection.Lowest.Cash),
            "tanggal_terendah" => Date(projection.Lowest.Date),
            "kas_minimum" => Rupiah(goal.MinimumCash),
            _ => Date(goal.TargetDate)
        });

        List<string> sentences = [];
        if (infeasible)
        {
            sentences.Add($"Target tidak bisa tercapai. Kas terbaik yang mungkin pada {Date(goal.TargetDate)} adalah "
                + $"{Rupiah(projection.AtTarget.Cash)}, kurang {Rupiah(goal.MinimumCash - projection.AtTarget.Cash)} dari batas minimum.");
        }
        sentences.Add(text.Trim());
        sentences.AddRange(projection.Warnings.Select(w => Warning(w, goal, projection)).OfType<string>());
        return string.Join(" ", sentences);
    }

    private static string? Warning(CashWarning warning, CashGoal goal, CashProjection projection) => warning switch
    {
        CashWarning.LowestBelowMinimum =>
            $"Peringatan: kas turun sampai {Rupiah(projection.Lowest.Cash)} pada {Date(projection.Lowest.Date)}, di bawah batas minimum {Rupiah(goal.MinimumCash)}.",
        CashWarning.NoReserve => "Peringatan: tanpa cadangan, kas sempat tersisa Rp0.",
        CashWarning.DependsOnUncertainCash =>
            $"Peringatan: hasil ini bergantung pada kas yang belum pasti. Kas pasti pada {Date(goal.TargetDate)} hanya {Rupiah(projection.AtTarget.CertainCash)}.",
        _ => null
    };

    public static string Rupiah(decimal amount) =>
        (amount < 0 ? "-Rp" : "Rp") + Math.Abs(amount).ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');

    private static string Date(DateOnly date) => $"{date.Day} {Months[date.Month - 1]} {date.Year}";

    [GeneratedRegex(@"\{(kas_target|kas_terendah|tanggal_terendah|kas_minimum|tanggal_target)\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"\d|\b(ribu|juta|miliar|triliun)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberPattern();
}
