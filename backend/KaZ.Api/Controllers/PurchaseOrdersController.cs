using KaZ.Api.Contracts;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
[Route("api/purchase-orders")]
public class PurchaseOrdersController(PurchaseOrderService service, DataEntryService entries, PaymentService payments) : ControllerBase
{
    [HttpGet]
    public Task<List<PurchaseOrderResponse>> GetAll(CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken);

    [HttpPost]
    public async Task<ActionResult<CreatedResponse>> Add(AddPurchaseOrderRequest request, CancellationToken cancellationToken) =>
        ToResult(await entries.AddPurchaseOrderAsync(request, cancellationToken));

    /// <summary>Mencatat pembayaran penuh atau sebagian sebagai kas keluar nyata. Permintaan yang diulang dijawab 409.</summary>
    [HttpPost("{id:guid}/paid")]
    public async Task<ActionResult<PaymentResponse>> MarkPaid(Guid id, PaymentRequest request, CancellationToken cancellationToken) =>
        ToResult(await payments.PayPurchaseOrderAsync(id, request, cancellationToken));

    private ActionResult<T> ToResult<T>(ServiceResult<T> result) where T : class =>
        result.Value is { } value ? value : Problem(result.Error, statusCode: result.StatusCode);
}
