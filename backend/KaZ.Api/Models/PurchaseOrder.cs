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
    public decimal PaidAmount { get; set; }
    public DateOnly PayDate { get; set; }

    /// <summary>Jadwal bayar kedua jika supplier setuju dibayar separuh: bagian pertama pada PayDate, sisanya pada tanggal ini.</summary>
    public DateOnly? RemainderPayDate { get; set; }

    /// <summary>Supplier sudah menyetujui jadwal ini, jadi agen tidak boleh memintanya berubah lagi, juga untuk target berikutnya.</summary>
    public bool IsScheduleAgreed { get; set; }

    /// <summary>Sisa stok pada StockCountedOn. Untuk hari lain pakai StockDaysLeftOn.</summary>
    public int StockDaysLeft { get; set; }
    public DateOnly StockCountedOn { get; set; }
    public bool IsBestSeller { get; set; }

    /// <summary>Terpisah dari Status: barang bisa sudah dikirim tetapi belum dibayar. Hanya PO yang belum dikirim boleh ditunda.</summary>
    public bool IsShipped { get; set; }
    public PurchaseOrderStatus Status { get; set; }

    public decimal RemainingAmount => Amount - PaidAmount;
    public DateOnly StockEnd => StockCountedOn.AddDays(StockDaysLeft);
    public int StockDaysLeftOn(DateOnly today) => Math.Clamp(StockEnd.DayNumber - today.DayNumber, 0, StockDaysLeft);
}
