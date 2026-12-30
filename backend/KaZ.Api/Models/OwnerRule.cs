using System.Text.Json.Serialization;

namespace KaZ.Api.Models;

public enum OwnerRuleType
{
    [JsonStringEnumMemberName("NO_COLLECT")] NoCollect,
    [JsonStringEnumMemberName("NO_POSTPONE")] NoPostpone,
    [JsonStringEnumMemberName("NO_PARTIAL_PAY")] NoPartialPay
}

/// <summary>Larangan pemilik untuk satu pelanggan atau satu supplier, berlaku sampai ValidUntil.</summary>
public class OwnerRule : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid? CustomerId { get; set; }
    public Guid? SupplierId { get; set; }
    public OwnerRuleType RuleType { get; set; }
    public required string Reason { get; set; }
    public DateOnly ValidUntil { get; set; }
}
