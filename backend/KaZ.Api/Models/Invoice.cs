namespace KaZ.Api.Models;

public enum InvoiceStatus
{
    Open,
    Paid
}

public class Invoice : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid CustomerId { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public DateOnly DueDate { get; set; }
    public DateOnly? PromisedDate { get; set; }
    public InvoiceStatus Status { get; set; }

    public decimal RemainingAmount => Amount - PaidAmount;
}
