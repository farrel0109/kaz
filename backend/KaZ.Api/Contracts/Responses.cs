using KaZ.Api.Models;

namespace KaZ.Api.Contracts;

public record InvoiceResponse(
    Guid Id, Guid CustomerId, string CustomerName, decimal Amount, decimal PaidAmount, decimal RemainingAmount,
    DateOnly DueDate, DateOnly? PromisedDate, InvoiceStatus Status);

public record PurchaseOrderResponse(
    Guid Id, Guid SupplierId, string SupplierName, decimal Amount, DateOnly PayDate, int StockDaysLeft,
    bool IsBestSeller, bool IsShipped, bool CanPostpone, bool IsPartialPaymentPlanned, PurchaseOrderStatus Status);

public record CashEntryResponse(
    Guid Id, DateOnly EntryDate, decimal Amount, CashDirection Direction, string Category,
    bool IsForecast, CashCertainty Certainty);
