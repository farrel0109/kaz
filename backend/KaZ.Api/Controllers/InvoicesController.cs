using KaZ.Api.Contracts;
using KaZ.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

[ApiController]
[Route("api/invoices")]
public class InvoicesController(InvoiceService service) : ControllerBase
{
    [HttpGet]
    public Task<List<InvoiceResponse>> GetAll(CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken);
}
