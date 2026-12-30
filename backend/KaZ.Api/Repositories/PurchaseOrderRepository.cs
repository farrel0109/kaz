using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

/// <param name="IsPartialPaymentPlanned">Aksi bayar separuh untuk PO ini sudah dijalankan.</param>
public record PurchaseOrderWithSupplier(PurchaseOrder PurchaseOrder, string SupplierName, bool IsPartialPaymentPlanned);

public class PurchaseOrderRepository(AppDbContext db)
{
    public Task<List<PurchaseOrderWithSupplier>> GetAllAsync(CancellationToken cancellationToken) =>
        (from po in db.PurchaseOrders.AsNoTracking()
         join supplier in db.Suppliers on po.SupplierId equals supplier.Id
         orderby po.PayDate, po.Id
         select new PurchaseOrderWithSupplier(po, supplier.Name, db.PlanActions.Any(a =>
             a.TargetId == po.Id && a.ActionType == PlanActionType.PartialPayPo && a.Status == PlanActionStatus.Executed)))
        .ToListAsync(cancellationToken);
}
