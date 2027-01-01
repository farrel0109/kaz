using KaZ.Api.Contracts;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

/// <summary>Pemeriksaan isian pemilik yang dipakai beberapa form. Hasilnya pesan kesalahan, atau null jika isinya benar.</summary>
public static class InputRules
{
    public const decimal MaxAmount = 10_000_000_000m;
    public const int MaxDays = 365;
    private const int MaxText = 60;

    public static string? Amount(decimal amount) =>
        amount is <= 0 or > MaxAmount || decimal.Truncate(amount) != amount
            ? $"Nominal harus angka bulat dari Rp1 sampai {PlanExplanation.Rupiah(MaxAmount)}." : null;

    public static string? AmountOrZero(decimal amount, string label) =>
        amount is < 0 or > MaxAmount || decimal.Truncate(amount) != amount
            ? $"{label} harus angka bulat dari Rp0 sampai {PlanExplanation.Rupiah(MaxAmount)}." : null;

    public static string? Date(DateOnly date, DateOnly today, string label) =>
        Math.Abs(date.DayNumber - today.DayNumber) > MaxDays
            ? $"{label} harus antara {PlanExplanation.Date(today.AddDays(-MaxDays))} dan {PlanExplanation.Date(today.AddDays(MaxDays))}." : null;

    public static string? Days(int days, string label) =>
        days is < 0 or > MaxDays ? $"{label} harus antara 0 dan {MaxDays} hari." : null;

    public static string? Text(string? text, string label) =>
        text?.Trim() is not { } clean || clean.Length > MaxText || clean.Any(char.IsControl) || !clean.Any(char.IsLetterOrDigit)
            ? $"{label} wajib diisi, paling panjang {MaxText} karakter." : null;

    public static string? Goal(GoalRequest? goal, DateOnly today) =>
        goal is null ? "Target wajib diisi."
            : Text(goal.Description, "Target") ?? Date(goal.TargetDate, today, "Tanggal target")
                ?? (goal.TargetDate < today ? $"Tanggal target tidak boleh sebelum {PlanExplanation.Date(today)}." : null)
                ?? AmountOrZero(goal.MinimumCash, "Batas minimum kas");
}
