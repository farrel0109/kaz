namespace KaZ.Api.Models;

public enum CashDirection
{
    In,
    Out
}

public enum CashCertainty
{
    Certain,
    Promised,
    Uncertain
}

/// <summary>Kas di luar invoice dan PO. Invoice dan PO tidak dicatat lagi di sini supaya tidak terhitung dua kali.</summary>
public class CashEntry : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public DateOnly EntryDate { get; set; }

    /// <summary>Selalu positif. Arah uang ditentukan Direction.</summary>
    public decimal Amount { get; set; }
    public CashDirection Direction { get; set; }
    public required string Category { get; set; }
    public bool IsForecast { get; set; }
    public CashCertainty Certainty { get; set; }
}
