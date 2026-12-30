using System.Text.Json.Serialization;
using KaZ.Api.Models;

namespace KaZ.Api.Contracts;

// JsonRequired: isian yang lupa dikirim ditolak, bukan diam-diam dianggap 0, false, atau pasti.

/// <param name="CustomerId">Pelanggan lama. Null jika pelanggannya baru, dan NewCustomer wajib diisi.</param>
public record AddInvoiceRequest(Guid? CustomerId, NewCustomerRequest? NewCustomer, decimal Amount, DateOnly DueDate);

/// <param name="AvgDaysLate">Ditanyakan ke pemilik, karena 0 berarti agen boleh menyebut pelanggan ini tepat waktu.</param>
public record NewCustomerRequest(string? Name, [property: JsonRequired] int AvgDaysLate);

/// <param name="SupplierId">Supplier lama. Null jika supplier-nya baru, dan NewSupplier wajib diisi.</param>
public record AddPurchaseOrderRequest(
    Guid? SupplierId, NewSupplierRequest? NewSupplier, decimal Amount, DateOnly PayDate,
    [property: JsonRequired] int StockDaysLeft, [property: JsonRequired] bool IsBestSeller, [property: JsonRequired] bool IsShipped);

public record NewSupplierRequest(string? Name, [property: JsonRequired] bool AllowsPartialPayment);

/// <summary>Selalu disimpan sebagai perkiraan. Kas nyata hanya berasal dari saldo awal dan pembayaran yang dicatat.</summary>
public record AddCashForecastRequest(
    [property: JsonRequired] CashDirection Direction, decimal Amount, DateOnly EntryDate, string? Category,
    [property: JsonRequired] CashCertainty Certainty);

public record CreatedResponse(Guid Id);

/// <param name="Amount">Kas nyata yang dicatat, selalu positif.</param>
public record PaymentResponse(Guid Id, decimal Amount, DateOnly PaidOn);
