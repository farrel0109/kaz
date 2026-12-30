using KaZ.Api.Contracts;
using KaZ.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
[Route("api/purchase-orders")]
public class PurchaseOrdersController(PurchaseOrderService service) : ControllerBase
{
    [HttpGet]
    public Task<List<PurchaseOrderResponse>> GetAll(CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken);
}
