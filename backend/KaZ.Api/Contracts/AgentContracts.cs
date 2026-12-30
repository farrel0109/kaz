using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using KaZ.Api.Models;

namespace KaZ.Api.Contracts;

public record PlanActionResponse(
    Guid Id, PlanActionType Type, Guid TargetId, string TargetName, DateOnly Date,
    decimal CashImpact, CashCertainty Certainty, PlanActionStatus Status);

public record PlanResponse(
    Guid Id, int Version, PlanStatus Status, decimal ProjectedCash, string Explanation,
    IReadOnlyList<PlanActionResponse> Actions);

/// <summary>CanRetry true berarti pemilik bisa langsung menjalankan agen lagi.</summary>
public record AgentRunResultResponse(
    Guid RunId, AgentRunStatus Status, string Message, bool CanRetry, PlanResponse? Plan);

public record AgentStepResponse(
    int StepNo, string ToolName, JsonElement Input, JsonElement Output, int DurationMs, int TokenCount, string? Model);

public record AgentRunResponse(
    Guid Id, AgentRunTrigger Trigger, AgentRunStatus Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    int TotalTokens, IReadOnlyList<AgentStepResponse> Steps);

public record RejectActionRequest([Required, StringLength(500)] string Reason);

/// <summary>Usulan aturan untuk pemilik. FromLlm false berarti LLM gagal dan nilainya adalah usulan bawaan.</summary>
public record RuleProposalResponse(OwnerRuleType RuleType, DateOnly ValidUntil, string Reason, bool FromLlm);

public record ConfirmRuleRequest
{
    public required OwnerRuleType RuleType { get; init; }
    public required DateOnly ValidUntil { get; init; }
    [Required, StringLength(500)] public required string Reason { get; init; }
}
