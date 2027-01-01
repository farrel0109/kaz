using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

/// <summary>
/// Jawaban supplier atas aksi PO yang sudah dijalankan, dicatat pemilik. Agen tidak punya jalan ke sini.
/// Kesepakatan ditulis ke jadwal PO, jadi tetap berlaku setelah target berganti.
/// </summary>
public class SupplierAnswerService(
    SupplierAnswerRepository repository, AgentRepository agentRepository, CashDataRepository cashData, RecheckQueue rechecks)
{
    /// <param name="agreedDate">Tanggal yang disepakati, atau null jika supplier menolak.</param>
    public async Task<ServiceResult<SupplierAnswerResponse>> AnswerAsync(Guid actionId, DateOnly? agreedDate, CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginAsync(cancellationToken);
        if (await agentRepository.FindActionAsync(actionId, cancellationToken) is not { Action: var action })
            return ServiceResult<SupplierAnswerResponse>.NotFound("Aksi tidak ditemukan.");
        if (action.ActionType is not (PlanActionType.PostponePo or PlanActionType.PartialPayPo) || action.Status != PlanActionStatus.Executed)
            return ServiceResult<SupplierAnswerResponse>.Conflict("Jawaban supplier hanya bisa dicatat untuk aksi PO yang sudah dijalankan.");
        if (await cashData.GetTodayAsync(cancellationToken) is not { } today)
            return ServiceResult<SupplierAnswerResponse>.Conflict(AgentService.NoContext);

        // PO dikunci sebelum diperiksa, jadi pembayaran atau jawaban lain tidak bisa menyelip.
        var po = await repository.LockPurchaseOrderAsync(action.TargetId, cancellationToken);
        if (po.Status != PurchaseOrderStatus.Open) return ServiceResult<SupplierAnswerResponse>.Conflict("PO ini sudah dibayar.");
        if (agreedDate is { } date)
        {
            if (po.IsScheduleAgreed) return ServiceResult<SupplierAnswerResponse>.Conflict("Jadwal bayar PO ini sudah disepakati.");
            if (DateError(date, today, po) is { } invalid) return ServiceResult<SupplierAnswerResponse>.Invalid(invalid);
            if (action.ActionType == PlanActionType.PostponePo) po.PayDate = date;
            else po.RemainderPayDate = date;
            po.IsScheduleAgreed = true;
        }
        var answer = agreedDate is null ? SupplierAnswer.Refused : SupplierAnswer.Agreed;
        if (!await repository.TryAnswerAsync(actionId, answer, agreedDate, cancellationToken))
            return ServiceResult<SupplierAnswerResponse>.Conflict("Jawaban supplier untuk aksi ini sudah dicatat.");

        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        rechecks.Add(action.BusinessId, DataChange.SupplierAnswered);
        return new(new SupplierAnswerResponse(actionId, answer, agreedDate));
    }

    private static string? DateError(DateOnly date, DateOnly today, PurchaseOrder po) =>
        InputRules.Date(date, today, "Tanggal yang disepakati")
        ?? (date < today ? $"Tanggal yang disepakati tidak boleh sebelum hari ini, {PlanExplanation.Date(today)}."
            : date <= po.PayDate ? $"Tanggal yang disepakati harus setelah jadwal bayar semula, {PlanExplanation.Date(po.PayDate)}." : null);
}
