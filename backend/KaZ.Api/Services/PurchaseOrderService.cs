using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;

namespace KaZ.Api.Services;

public class PurchaseOrderService(PurchaseOrderRepository repository)
{
    public async Task<List<PurchaseOrderResponse>> GetAllAsync(CancellationToken cancellationToken) =>
        (await repository.GetAllAsync(cancellationToken)).ConvertAll(ToResponse);

    public static PurchaseOrderResponse ToResponse(PurchaseOrderWithSupplier row)
    {
        var p = row.PurchaseOrder;
        // Penundaan hanya untuk PO yang belum dibayar dan barangnya belum dikirim.
        var canPostpone = p.Status == PurchaseOrderStatus.Open && !p.IsShipped;
        return new PurchaseOrderResponse(
            p.Id, p.SupplierId, row.SupplierName, p.Amount, p.PayDate, p.StockDaysLeft,
            p.IsBestSeller, p.IsShipped, canPostpone, row.IsPartialPaymentPlanned, p.Status);
    }
}
