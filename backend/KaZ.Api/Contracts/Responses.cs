using KaZ.Api.Models;

namespace KaZ.Api.Contracts;

public record InvoiceResponse(
    Guid Id, Guid CustomerId, string CustomerName, decimal Amount, decimal PaidAmount, decimal RemainingAmount,
    DateOnly DueDate, DateOnly? PromisedDate, InvoiceStatus Status);

/// <param name="Schedule">Sisa yang belum dibayar menurut jadwal terbaru. Dua baris jika supplier setuju dibayar separuh, kosong jika lunas.</param>
/// <param name="StockDaysLeft">Sisa stok hari ini, sudah dikurangi hari yang lewat sejak diisi.</param>
/// <param name="SupplierRequest">Permintaan yang sudah dijalankan dan belum dijawab supplier, juga dari target sebelumnya.</param>
public record PurchaseOrderResponse(
    Guid Id, Guid SupplierId, string SupplierName, decimal Amount, decimal PaidAmount, decimal RemainingAmount,
    IReadOnlyList<PaymentDueResponse> Schedule, bool IsScheduleAgreed, int StockDaysLeft,
    bool IsBestSeller, bool IsShipped, bool CanPostpone, SupplierRequestResponse? SupplierRequest, PurchaseOrderStatus Status);

public record PaymentDueResponse(DateOnly Date, decimal Amount);

public record SupplierRequestResponse(Guid ActionId, PlanActionType Type, DateOnly Date);

public record CashEntryResponse(
    Guid Id, DateOnly EntryDate, decimal Amount, CashDirection Direction, string Category,
    bool IsForecast, CashCertainty Certainty);
