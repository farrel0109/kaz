using System.Text.Json.Serialization;

namespace KaZ.Api.Models;

public enum PlanStatus
{
    Proposed,
    Rejected,
    Infeasible,
    Superseded,
    Executed
}

public class Plan : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid GoalId { get; set; }
    public int Version { get; set; }
    public decimal ProjectedCash { get; set; }
    public required string Explanation { get; set; }
    public PlanStatus Status { get; set; }
}

public enum PlanActionType
{
    [JsonStringEnumMemberName("COLLECT_INVOICE")] CollectInvoice,
    [JsonStringEnumMemberName("POSTPONE_PO")] PostponePo,
    [JsonStringEnumMemberName("PARTIAL_PAY_PO")] PartialPayPo
}

public enum PlanActionStatus
{
    [JsonStringEnumMemberName("PENDING")] Pending,
    [JsonStringEnumMemberName("APPROVED")] Approved,
    [JsonStringEnumMemberName("REJECTED")] Rejected,
    [JsonStringEnumMemberName("EXECUTED")] Executed,
    [JsonStringEnumMemberName("FAILED")] Failed
}

public class PlanAction : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid PlanId { get; set; }
    public PlanActionType ActionType { get; set; }

    /// <summary>ID invoice atau PO, tergantung ActionType.</summary>
    public Guid TargetId { get; set; }

    /// <summary>Pengaruh aksi ini terhadap kas pada tanggal target.</summary>
    public decimal CashImpact { get; set; }
    public CashCertainty Certainty { get; set; }

    /// <summary>JSON berisi tanggal aksi.</summary>
    public required string Payload { get; set; }
    public PlanActionStatus Status { get; set; }
    public required string IdempotencyKey { get; set; }
}
