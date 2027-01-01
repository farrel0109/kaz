using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;

namespace KaZ.Api.Services;

public class PurchaseOrderService(PurchaseOrderRepository repository, CashDataRepository cashData)
{
    public async Task<List<PurchaseOrderResponse>> GetAllAsync(CancellationToken cancellationToken)
    {
        var today = await cashData.GetTodayAsync(cancellationToken);
        return (await repository.GetAllAsync(cancellationToken)).ConvertAll(row => ToResponse(row, today));
    }

    /// <param name="today">Null hanya jika datanya belum lengkap. Sisa stok lalu ditampilkan seperti saat diisi.</param>
    public static PurchaseOrderResponse ToResponse(PurchaseOrderWithSupplier row, DateOnly? today)
    {
        var p = row.PurchaseOrder;
        // Penundaan hanya untuk PO yang belum dibayar, barangnya belum dikirim, dan jadwalnya belum pernah disepakati ulang.
        var canPostpone = p.Status == PurchaseOrderStatus.Open && !p.IsShipped && !p.IsScheduleAgreed;
        return new PurchaseOrderResponse(
            p.Id, p.SupplierId, row.SupplierName, p.Amount, p.PaidAmount, p.RemainingAmount,
            [.. CashEngine.ScheduleOf(p).Select(s => new PaymentDueResponse(s.Date, s.Amount))], p.IsScheduleAgreed,
            p.StockDaysLeftOn(today ?? p.StockCountedOn), p.IsBestSeller, p.IsShipped, canPostpone,
            row.Request is { } request && p.Status == PurchaseOrderStatus.Open && !p.IsScheduleAgreed
                ? new(request.Id, request.ActionType, ActionContent.ReadPayload(request).Date) : null,
            p.Status);
    }
}
