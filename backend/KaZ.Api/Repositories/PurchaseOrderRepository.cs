using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public record PurchaseOrderWithSupplier(PurchaseOrder PurchaseOrder, string SupplierName);

public class PurchaseOrderRepository(AppDbContext db)
{
    public Task<List<PurchaseOrderWithSupplier>> GetAllAsync(CancellationToken cancellationToken) =>
        (from po in db.PurchaseOrders.AsNoTracking()
         join supplier in db.Suppliers on po.SupplierId equals supplier.Id
         orderby po.PayDate, po.Id
         select new PurchaseOrderWithSupplier(po, supplier.Name)).ToListAsync(cancellationToken);
}
