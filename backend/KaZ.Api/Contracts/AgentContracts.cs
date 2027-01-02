using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using KaZ.Api.Models;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Contracts;

/// <param name="Message">Pesan yang akan dikirim, atau yang sudah masuk kotak uji jika aksinya sudah dijalankan.</param>
/// <param name="ContentHash">Dikirim balik saat menyetujui. Null jika aksi tidak bisa disetujui.</param>
/// <param name="PromisedDate">Janji pelanggan yang sudah dikonfirmasi pemilik setelah pesannya dikirim.</param>
/// <param name="Date">Tanggal terbaru: yang disepakati supplier, yang dijanjikan pelanggan, atau yang direncanakan.</param>
/// <param name="SupplierAnswer">Jawaban supplier yang dicatat pemilik. Null jika belum ada.</param>
/// <param name="IsExpected">Aksinya sudah dijalankan dan masih dihitung di kas.</param>
/// <param name="StockWarning">Hanya untuk PO barang terlaris yang disentuh rencana.</param>
public record PlanActionResponse(
    Guid Id, PlanActionType Type, Guid TargetId, string TargetName, DateOnly Date,
    decimal CashImpact, CashCertainty Certainty, PlanActionStatus Status,
    string Reason, DateOnly? PromisedDate, bool IsOptional, int? StockDaysLeft, string? StockWarning,
    string? Message, string? ContentHash, SupplierAnswer? SupplierAnswer, bool IsExpected);

/// <summary>Keadaan kas satu proyeksi. Semua kalimatnya dibuat kode.</summary>
public record CashSummaryResponse(
    decimal AtTarget, CashStatus Status, string StatusText,
    decimal LowestAfterTarget, DateOnly LowestAfterTargetDate, bool IsLowestAfterTargetBelowMinimum,
    IReadOnlyList<string> Warnings);

/// <param name="Cash">Untuk rencana Infeasible, isinya kas terbaik yang mungkin.</param>
/// <param name="BreaksRule">Rencana yang sedang diajukan melanggar aturan yang disimpan sesudahnya, jadi tidak bisa disetujui lagi.</param>
/// <param name="CashBefore">Kas target dari pesan rencana sebelumnya yang sudah dikirim. Null jika belum ada.</param>
public record PlanResponse(
    Guid Id, int Version, PlanStatus Status, decimal ProjectedCash, string Explanation, CashSummaryResponse? Cash,
    decimal? CashBefore, IReadOnlyList<PlanActionResponse> Actions, bool BreaksRule);

public record AgentRunStartedResponse(Guid RunId);

public record AgentStepResponse(
    int StepNo, string Summary, string ToolName, JsonElement Input, JsonElement Output, int DurationMs, int TokenCount, string? Model);

/// <summary>Message diisi jika agen berhenti tanpa rencana. CanRetry true berarti agen bisa langsung dijalankan lagi.</summary>
public record AgentRunResponse(
    Guid Id, AgentRunTrigger Trigger, AgentRunStatus Status, string? Message, bool CanRetry, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    int TotalTokens, IReadOnlyList<AgentStepResponse> Steps);

public record GoalResponse(string Description, DateOnly TargetDate, decimal MinimumCash);

/// <summary>Isi halaman utama. Plans diurutkan dari versi terbaru. LatestRun dipakai untuk menampilkan log setelah halaman dibuka ulang.</summary>
/// <param name="IsRecheckPending">Data baru berubah dan pemeriksaan otomatisnya belum selesai, jadi halaman perlu membaca ulang.</param>
/// <param name="LimitWarning">Peringatan kas saat rencana baru diperlukan, tetapi jatah agen habis. Dihitung tanpa LLM.</param>
/// <param name="ReplacedNotice">Diisi jika rencana terbaru membatalkan persetujuan yang sudah diberikan.</param>
public record DashboardResponse(
    string BusinessName, GoalResponse Goal, DateOnly Today, decimal CurrentCash, CashSummaryResponse WithoutAction,
    IReadOnlyList<PlanResponse> Plans, AgentRunRefResponse? LatestRun,
    bool IsRecheckPending, string? LimitWarning, string? ReplacedNotice);

public record AgentRunRefResponse(Guid Id, AgentRunStatus Status);

public record RejectActionRequest([Required, StringLength(500)] string Reason);

public record ApproveActionRequest([Required, StringLength(64)] string ContentHash);

public record ApprovalResponse(Guid ActionId, DateTimeOffset DecidedAt);

public record ExecutionResponse(Guid PlanId, int MessageCount);

/// <summary>Usulan aturan untuk pemilik. FromLlm false berarti LLM gagal dan nilainya adalah usulan bawaan.</summary>
public record RuleProposalResponse(OwnerRuleType RuleType, DateOnly ValidUntil, string Reason, bool FromLlm);

public record CustomerReplyRequest([Required, StringLength(1000)] string Text);

/// <summary>Usulan tanggal janji. PromisedDate null berarti pemilik harus mengisinya sendiri.</summary>
public record ReplyProposalResponse(Guid Id, DateOnly? PromisedDate, bool FromLlm);

/// <param name="Date">Tanggal bayar yang disepakati. Untuk bayar separuh, ini tanggal sisanya.</param>
public record SupplierAgreedRequest([property: JsonRequired] DateOnly Date);

public record SupplierAnswerResponse(Guid ActionId, SupplierAnswer Answer, DateOnly? AgreedDate);

public record ConfirmPromiseRequest
{
    public required DateOnly PromisedDate { get; init; }
}

/// <param name="RunId">Null jika rencana lanjutan tidak dimulai. Alasannya ada di Message.</param>
public record PromiseResponse(DateOnly PromisedDate, Guid? RunId, string? Message);

public record ConfirmRuleRequest
{
    public required OwnerRuleType RuleType { get; init; }
    public required DateOnly ValidUntil { get; init; }
    [Required, StringLength(500)] public required string Reason { get; init; }
}
