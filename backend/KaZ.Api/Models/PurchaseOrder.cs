namespace KaZ.Api.Models;

public enum PurchaseOrderStatus
{
    Open,
    Paid
}

public class PurchaseOrder : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid SupplierId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PayDate { get; set; }
    public int StockDaysLeft { get; set; }
    public bool IsBestSeller { get; set; }

    /// <summary>Terpisah dari Status: barang bisa sudah dikirim tetapi belum dibayar. Hanya PO yang belum dikirim boleh ditunda.</summary>
    public bool IsShipped { get; set; }
    public PurchaseOrderStatus Status { get; set; }
}
