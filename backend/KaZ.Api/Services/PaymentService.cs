using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

/// <summary>
/// Tombol "Sudah dibayar", lunas atau sebagian. Hanya lewat permintaan pemilik, agen tidak punya tool untuk ini.
/// Sisa tagihan dan kas nyata disimpan dalam satu transaksi, supaya uangnya tidak hilang dan tidak terhitung dua kali.
/// </summary>
public class PaymentService(
    PaymentRepository repository, CashDataRepository cashData, ICurrentBusiness business, RecheckQueue rechecks)
{
    /// <summary>Setelah ini hanya pelunasan yang diterima, supaya satu tagihan tidak bisa dipecah menjadi baris kas tanpa batas.</summary>
    public const int MaxRealCashRows = 2_000;

    public Task<ServiceResult<PaymentResponse>> PayInvoiceAsync(Guid id, PaymentRequest request, CancellationToken cancellationToken) =>
        PayAsync(id, request, CashDirection.In, DataChange.InvoicePaid, "Invoice", "Pelunasan piutang", "Pembayaran sebagian piutang",
            repository.TryPayInvoiceAsync, repository.IsInvoicePaidAsync, cancellationToken);

    public Task<ServiceResult<PaymentResponse>> PayPurchaseOrderAsync(Guid id, PaymentRequest request, CancellationToken cancellationToken) =>
        PayAsync(id, request, CashDirection.Out, DataChange.PurchaseOrderPaid, "PO", "Pembayaran PO", "Pembayaran sebagian PO",
            repository.TryPayPurchaseOrderAsync, repository.IsPurchaseOrderPaidAsync, cancellationToken);

    private async Task<ServiceResult<PaymentResponse>> PayAsync(
        Guid id, PaymentRequest request, CashDirection direction, DataChange change, string label, string category, string partialCategory,
        Func<Guid, decimal, decimal, CancellationToken, Task<bool>> tryPay, Func<Guid, CancellationToken, Task<bool?>> isPaid,
        CancellationToken cancellationToken)
    {
        var (amount, remaining) = request;
        var isFull = amount == remaining;
        if (!isFull && InputRules.Amount(amount) is { } invalid) return ServiceResult<PaymentResponse>.Invalid(invalid);
        if (amount < 0 || amount > remaining)
            return ServiceResult<PaymentResponse>.Invalid($"Pembayaran tidak boleh lebih dari sisanya, {PlanExplanation.Rupiah(remaining)}.");

        await using var transaction = await repository.BeginAsync(cancellationToken);
        await repository.LockProposedPlansAsync(cancellationToken);
        // Hari ini menurut data, bukan jam server. Tanggal lain akan menggeser awal proyeksi, dan perkiraan sebelum tanggal itu hilang dari hitungan.
        if (await cashData.GetTodayAsync(cancellationToken) is not { } today)
            return ServiceResult<PaymentResponse>.Conflict(AgentService.NoContext);
        if (!isFull && await repository.CountRealCashAsync(cancellationToken) >= MaxRealCashRows)
            return ServiceResult<PaymentResponse>.TooMany("Catatan kas sudah penuh. Hanya pelunasan yang masih bisa dicatat.");
        if (!await tryPay(id, amount, remaining, cancellationToken))
            return await isPaid(id, cancellationToken) switch
            {
                null => ServiceResult<PaymentResponse>.NotFound($"{label} tidak ditemukan."),
                true => ServiceResult<PaymentResponse>.Conflict($"{label} ini sudah dicatat dibayar. Kas tidak dicatat dua kali."),
                _ => ServiceResult<PaymentResponse>.Conflict($"Sisa {label} ini sudah berubah. Kas tidak dicatat. Periksa sisanya, lalu catat lagi.")
            };

        // Invoice terbuka yang sisanya sudah nol hanya berubah status.
        if (amount > 0)
            repository.Add(new CashEntry
            {
                Id = Guid.NewGuid(), BusinessId = business.BusinessId!.Value, EntryDate = today, Amount = amount,
                Direction = direction, Category = isFull ? category : partialCategory, IsForecast = false, Certainty = CashCertainty.Certain
            });
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        rechecks.Add(business.BusinessId!.Value, isFull ? change : DataChange.PartlyPaid);
        return new(new PaymentResponse(id, amount, remaining - amount, today));
    }
}
