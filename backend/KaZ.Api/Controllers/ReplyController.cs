using KaZ.Api.Contracts;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
public class ReplyController(ReplyService service, SupplierAnswerService supplierAnswers) : ControllerBase
{
    /// <summary>Membaca balasan pelanggan. Jawabannya usulan tanggal yang belum berlaku sampai dikonfirmasi pemilik.</summary>
    [HttpPost("api/plan-actions/{id:guid}/reply")]
    public async Task<ActionResult<ReplyProposalResponse>> Read(
        Guid id, CustomerReplyRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.ReadAsync(id, request.Text, cancellationToken));

    /// <summary>Menyimpan janji, lalu meminta agen menyusun rencana lanjutan jika target tidak lagi tercapai.</summary>
    [HttpPost("api/inbound-messages/{id:guid}/confirm")]
    public async Task<ActionResult<PromiseResponse>> Confirm(
        Guid id, ConfirmPromiseRequest request, CancellationToken cancellationToken) =>
        ToResult(await service.ConfirmAsync(id, request.PromisedDate, cancellationToken));

    /// <summary>Supplier setuju. Jadwal bayar PO berubah ke tanggal ini dan dihitung sebagai kas pasti.</summary>
    [HttpPost("api/plan-actions/{id:guid}/supplier-agreed")]
    public async Task<ActionResult<SupplierAnswerResponse>> SupplierAgreed(
        Guid id, SupplierAgreedRequest request, CancellationToken cancellationToken) =>
        ToResult(await supplierAnswers.AnswerAsync(id, request.Date, cancellationToken));

    /// <summary>Supplier menolak. Aksinya tidak dihitung lagi dan tidak diajukan ulang untuk target yang sama.</summary>
    [HttpPost("api/plan-actions/{id:guid}/supplier-refused")]
    public async Task<ActionResult<SupplierAnswerResponse>> SupplierRefused(Guid id, CancellationToken cancellationToken) =>
        ToResult(await supplierAnswers.AnswerAsync(id, null, cancellationToken));

    private ActionResult<T> ToResult<T>(ServiceResult<T> result) where T : class =>
        result.Value is { } value ? value : Problem(result.Error, statusCode: result.StatusCode);
}
