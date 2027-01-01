using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using KaZ.Api.Models;

namespace KaZ.Api.Contracts;

public record BusinessOptionsResponse(bool IsCreationOpen);

/// <param name="UsesAliases">Pemilik menyatakan memakai nama samaran, bukan data pribadi asli.</param>
public record CreateBusinessRequest(
    string? Name, [property: JsonRequired] BusinessTimeZone TimeZone, [property: JsonRequired] decimal CurrentCash,
    GoalRequest? Goal, bool UsesAliases);

public record GoalRequest(string? Description, [property: JsonRequired] DateOnly TargetDate, [property: JsonRequired] decimal MinimumCash);

/// <param name="AccessCode">Hanya ada di jawaban ini. Database hanya menyimpan hash-nya.</param>
public record NewBusinessResponse(string AccessCode);

/// <summary>Keadaan usaha yang membuka halaman, dibaca sebelum kas dihitung.</summary>
/// <param name="Today">Hari ini menurut usaha itu. Null hanya jika datanya belum lengkap.</param>
/// <param name="PastForecasts">Perkiraan kas yang tanggalnya sudah lewat dan perlu dijawab pemilik. Selalu kosong di demo.</param>
/// <param name="NeedsGoal">Target terakhir sudah selesai, jadi pemilik perlu mengisi target baru.</param>
/// <param name="IsGoalWaiting">Tanggal target sudah lewat, tetapi hasilnya menunggu jawaban atas PastForecasts.</param>
public record BusinessStatusResponse(
    string Name, bool IsDemo, BusinessTimeZone? TimeZone, DateOnly? Today, IReadOnlyList<CashEntryResponse> PastForecasts,
    bool NeedsGoal, bool IsGoalWaiting, ClosedGoalResponse? LastGoal);

/// <param name="FinalCash">Kas nyata sampai tanggal target, tanpa perkiraan.</param>
public record ClosedGoalResponse(string Description, DateOnly TargetDate, decimal MinimumCash, decimal FinalCash, bool IsAchieved);

/// <param name="Date">Tanggal uangnya benar-benar masuk atau keluar.</param>
public record ForecastHappenedRequest([property: JsonRequired] decimal Amount, [property: JsonRequired] DateOnly Date);

public record MoveForecastRequest([property: JsonRequired] DateOnly Date);

public record LoginRequest([Required, StringLength(100)] string Code);

/// <param name="Name">Nama usaha yang diketik ulang sebagai konfirmasi.</param>
public record DeleteBusinessRequest([Required, StringLength(100)] string Name);
