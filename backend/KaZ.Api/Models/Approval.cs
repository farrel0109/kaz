namespace KaZ.Api.Models;

public enum ApprovalDecision
{
    Approved,
    Rejected
}

/// <summary>Keputusan pemilik untuk satu aksi. PayloadHash mengikat keputusan ke isi aksi yang dilihat pemilik.</summary>
public class Approval : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid ActionId { get; set; }
    public ApprovalDecision Decision { get; set; }
    public string? Reason { get; set; }
    public required string PayloadHash { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
}
