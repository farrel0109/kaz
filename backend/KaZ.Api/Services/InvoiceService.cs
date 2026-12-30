using KaZ.Api.Contracts;
using KaZ.Api.Repositories;

namespace KaZ.Api.Services;

public class InvoiceService(InvoiceRepository repository)
{
    public async Task<List<InvoiceResponse>> GetAllAsync(CancellationToken cancellationToken) =>
        (await repository.GetAllAsync(cancellationToken)).ConvertAll(ToResponse);

    public static InvoiceResponse ToResponse(InvoiceWithCustomer row)
    {
        var i = row.Invoice;
        return new InvoiceResponse(
            i.Id, i.CustomerId, row.CustomerName, i.Amount, i.PaidAmount, i.Amount - i.PaidAmount,
            i.DueDate, i.PromisedDate, i.Status);
    }
}
