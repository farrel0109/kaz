using System.Text.Json;
using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

public enum ActionReason
{
    LewatJatuhTempo,
    NominalTerbesar,
    RiwayatTepatWaktu,
    SeringTelat,
    StokMasihCukup,
    BukanTerlaris,
    SupplierMenerimaCicilan,
    DibutuhkanUntukTarget
}

/// <summary>LLM hanya memilih kode alasan. Kebenarannya diperiksa dari data, dan kalimat beserta angkanya ditulis di sini.</summary>
public static class ActionReasons
{
    public const int MaxPerAction = 2;

    public static readonly IReadOnlyDictionary<string, ActionReason> Codes =
        Enum.GetValues<ActionReason>().ToDictionary(CodeOf);

    public static string CodeOf(ActionReason reason) => JsonNamingPolicy.SnakeCaseUpper.ConvertName(reason.ToString());

    /// <summary>Alasan yang benar untuk satu aksi di dalam rencana ini.</summary>
    public static IEnumerable<ActionReason> ValidFor(
        AgentContext context, IReadOnlyList<ProposedAction> actions, ProposedAction action) =>
        Enum.GetValues<ActionReason>().Where(r => Describe(context, actions, action, r) is not null);

    /// <summary>Kalimat untuk pemilik, atau null jika alasan itu tidak benar menurut data.</summary>
    public static string? Describe(
        AgentContext context, IReadOnlyList<ProposedAction> actions, ProposedAction action, ActionReason reason)
    {
        if (reason == ActionReason.DibutuhkanUntukTarget)
            return PlanPolicy.IsOptional(context, actions, action) ? null : "Tanpa aksi ini, rencana tidak mencapai target.";

        if (context.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId) is { } invoice)
            return DescribeInvoice(context, invoice, reason);

        var po = context.Cash.PurchaseOrders.Single(p => p.Id == action.TargetId);
        return reason switch
        {
            ActionReason.NominalTerbesar when IsLargest(po.RemainingAmount,
                context.Cash.PurchaseOrders.Where(p => p.Status == PurchaseOrderStatus.Open).Select(p => p.RemainingAmount)) =>
                $"PO terbesar yang belum dibayar, {PlanExplanation.Rupiah(po.RemainingAmount)}.",
            // Cukup berarti stok belum habis saat PO akhirnya dibayar.
            ActionReason.StokMasihCukup when po.StockEnd >= action.Date =>
                $"Stok masih cukup untuk {po.StockDaysLeftOn(context.Today)} hari, sampai sekitar {PlanExplanation.Date(po.StockEnd)}.",
            ActionReason.BukanTerlaris when !po.IsBestSeller => "Bukan barang terlaris.",
            ActionReason.SupplierMenerimaCicilan when action.Type == PlanActionType.PartialPayPo
                && context.Cash.PartialPaymentSupplierIds.Contains(po.SupplierId) => "Supplier menerima pembayaran sebagian.",
            _ => null
        };
    }

    /// <summary>Peringatan untuk PO barang terlaris yang terpaksa disentuh. Null untuk aksi lain.</summary>
    public static string? StockWarning(AgentContext context, ProposedAction action) =>
        context.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId) is { IsBestSeller: true } po
            ? (po.StockEnd < context.Today
                ? $"Barang terlaris. Stok diperkirakan sudah habis sejak {PlanExplanation.Date(po.StockEnd)}. "
                : $"Barang terlaris. Sisa stok {po.StockDaysLeftOn(context.Today)} hari, habis sekitar {PlanExplanation.Date(po.StockEnd)}. ")
                + $"PO baru lunas {PlanExplanation.Date(action.Date)}."
            : null;

    private static string? DescribeInvoice(AgentContext context, Invoice invoice, ActionReason reason)
    {
        var remaining = invoice.RemainingAmount;
        var daysLate = context.Customers.Single(c => c.Id == invoice.CustomerId).AvgDaysLate;
        return reason switch
        {
            ActionReason.LewatJatuhTempo when invoice.DueDate < context.Today =>
                $"Sudah lewat jatuh tempo {context.Today.DayNumber - invoice.DueDate.DayNumber} hari.",
            ActionReason.NominalTerbesar when IsLargest(remaining, context.Cash.Invoices
                .Where(i => i.Status == InvoiceStatus.Open).Select(i => i.RemainingAmount)) =>
                $"Tagihan terbesar yang belum dibayar, {PlanExplanation.Rupiah(remaining)}.",
            ActionReason.RiwayatTepatWaktu when daysLate == 0 => "Pelanggan ini rata-rata membayar tepat waktu.",
            ActionReason.SeringTelat when daysLate > 0 => $"Pelanggan ini rata-rata telat bayar {daysLate} hari.",
            _ => null
        };
    }

    /// <summary>"Terbesar" baru bermakna jika ada pembanding.</summary>
    private static bool IsLargest(decimal amount, IEnumerable<decimal> all) =>
        all.ToList() is { Count: > 1 } amounts && amount == amounts.Max();
}
