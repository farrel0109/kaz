using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

/// <summary>
/// Tombol "Sudah dibayar". Hanya lewat permintaan pemilik, agen tidak punya tool untuk ini.
/// Status lunas dan kas nyata disimpan dalam satu transaksi, supaya uangnya tidak hilang dan tidak terhitung dua kali.
/// </summary>
public class PaymentService(
    PaymentRepository repository, CashDataRepository cashData, ICurrentBusiness business, RecheckQueue rechecks)
{
    public const string PartialPaymentPlanned = "PO ini direncanakan dibayar separuh. Pencatatan pembayaran sebagian belum tersedia.";

    public Task<ServiceResult<PaymentResponse>> PayInvoiceAsync(Guid id, CancellationToken cancellationToken) =>
        PayAsync(id, CashDirection.In, "Pelunasan piutang", "Invoice",
            repository.TryPayInvoiceAsync, repository.InvoiceExistsAsync, cancellationToken);

    public Task<ServiceResult<PaymentResponse>> PayPurchaseOrderAsync(Guid id, CancellationToken cancellationToken) =>
        PayAsync(id, CashDirection.Out, "Pembayaran PO", "PO",
            repository.TryPayPurchaseOrderAsync, repository.PurchaseOrderExistsAsync, cancellationToken);

    private async Task<ServiceResult<PaymentResponse>> PayAsync(
        Guid id, CashDirection direction, string category, string label,
        Func<Guid, CancellationToken, Task<decimal?>> tryPay, Func<Guid, CancellationToken, Task<bool>> exists,
        CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginAsync(cancellationToken);
        await repository.LockProposedPlansAsync(cancellationToken);
        // Mencatat nominal penuh akan salah, karena pemilik hanya membayar separuh. Id invoice tidak pernah cocok di sini.
        if (await repository.IsPartialPaymentPlannedAsync(id, cancellationToken))
            return ServiceResult<PaymentResponse>.Conflict(PartialPaymentPlanned);
        // Hari ini menurut data, bukan jam server. Tanggal lain akan menggeser awal proyeksi, dan perkiraan sebelum tanggal itu hilang dari hitungan.
        if (await cashData.GetTodayAsync(cancellationToken) is not { } today)
            return ServiceResult<PaymentResponse>.Conflict(AgentService.NoContext);
        if (await tryPay(id, cancellationToken) is not { } amount)
            return await exists(id, cancellationToken)
                ? ServiceResult<PaymentResponse>.Conflict($"{label} ini sudah dicatat dibayar. Kas tidak dicatat dua kali.")
                : ServiceResult<PaymentResponse>.NotFound($"{label} tidak ditemukan.");

        // Invoice terbuka yang sisanya sudah nol hanya berubah status.
        if (amount > 0)
            repository.Add(new CashEntry
            {
                Id = Guid.NewGuid(), BusinessId = business.BusinessId!.Value, EntryDate = today, Amount = amount,
                Direction = direction, Category = category, IsForecast = false, Certainty = CashCertainty.Certain
            });
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        rechecks.Add(business.BusinessId!.Value, direction == CashDirection.In ? DataChange.InvoicePaid : DataChange.PurchaseOrderPaid);
        return new(new PaymentResponse(id, amount, today));
    }
}
