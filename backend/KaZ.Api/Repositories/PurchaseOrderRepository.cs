using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

/// <param name="Request">Aksi terakhir untuk PO ini yang sudah dijalankan dan belum dijawab supplier.</param>
public record PurchaseOrderWithSupplier(PurchaseOrder PurchaseOrder, string SupplierName, PlanAction? Request);

public class PurchaseOrderRepository(AppDbContext db)
{
    public async Task<List<PurchaseOrderWithSupplier>> GetAllAsync(CancellationToken cancellationToken)
    {
        var requests = (await (
            from action in db.PlanActions.AsNoTracking()
            join message in db.OutboundMessages on action.Id equals message.ActionId
            where action.Status == PlanActionStatus.Executed && action.SupplierAnswer == null && action.ActionType != PlanActionType.CollectInvoice
            orderby message.SentAt descending
            select action).ToListAsync(cancellationToken)).DistinctBy(a => a.TargetId).ToDictionary(a => a.TargetId);
        var rows = await (
            from po in db.PurchaseOrders.AsNoTracking()
            join supplier in db.Suppliers on po.SupplierId equals supplier.Id
            orderby po.PayDate, po.Id
            select new { Po = po, supplier.Name }).ToListAsync(cancellationToken);
        return rows.ConvertAll(r => new PurchaseOrderWithSupplier(r.Po, r.Name, requests.GetValueOrDefault(r.Po.Id)));
    }
}
