using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KaZ.Api.Models;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

/// <param name="Reason">Kosong untuk rencana yang dibuat sebelum alasan per aksi disimpan.</param>
public sealed record ActionPayload(DateOnly Date, string? Reason = null);

/// <param name="Hash">Berubah jika jenis, sasaran, tanggal, penerima, atau isi pesannya berubah.</param>
public sealed record ActionContent(string Recipient, string Body, string Hash)
{
    public static ActionPayload ReadPayload(PlanAction action) => JsonSerializer.Deserialize<ActionPayload>(action.Payload)!;

    public static ProposedAction ToProposed(PlanAction action) => new()
    {
        Type = action.ActionType, TargetId = action.TargetId, Date = ReadPayload(action).Date
    };

    /// <summary>Pesan ditulis kode dari data terbaru. Null jika invoice sudah lunas atau PO sudah dibayar.</summary>
    public static ActionContent? Of(AgentContext context, ProposedAction action)
    {
        var date = PlanExplanation.Date(action.Date);
        string recipient, body;
        if (action.Type == PlanActionType.CollectInvoice)
        {
            if (context.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId && i.Status == InvoiceStatus.Open)
                is not { } invoice) return null;
            recipient = context.Customers.Single(c => c.Id == invoice.CustomerId).Name;
            body = $"Halo {recipient}, kami mengingatkan tagihan {PlanExplanation.Rupiah(invoice.Amount - invoice.PaidAmount)} "
                + $"dengan jatuh tempo {PlanExplanation.Date(invoice.DueDate)}. "
                + $"Apakah pembayarannya bisa kami terima paling lambat {date}? Terima kasih.";
        }
        else
        {
            if (context.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId && p.Status == PurchaseOrderStatus.Open)
                is not { } po) return null;
            recipient = context.Suppliers.Single(s => s.Id == po.SupplierId).Name;
            var payDate = PlanExplanation.Date(po.PayDate);
            var half = CashEngine.FirstHalf(po.Amount);
            body = $"Halo {recipient}, untuk PO {PlanExplanation.Rupiah(po.Amount)} dengan jadwal bayar {payDate}, "
                + (action.Type == PlanActionType.PostponePo
                    ? $"apakah pembayarannya bisa diundur ke {date}? "
                    : $"apakah kami bisa membayar {PlanExplanation.Rupiah(half)} pada {payDate} dan sisanya {PlanExplanation.Rupiah(po.Amount - half)} pada {date}? ")
                + "Mohon kabari kami. Terima kasih.";
        }

        var source = JsonSerializer.Serialize(new { action.Type, action.TargetId, action.Date, recipient, body });
        return new ActionContent(recipient, body, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))));
    }
}
