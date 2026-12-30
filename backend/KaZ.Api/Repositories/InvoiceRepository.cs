using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public record InvoiceWithCustomer(Invoice Invoice, string CustomerName);

public class InvoiceRepository(AppDbContext db)
{
    public Task<List<InvoiceWithCustomer>> GetAllAsync(CancellationToken cancellationToken) =>
        (from invoice in db.Invoices.AsNoTracking()
         join customer in db.Customers on invoice.CustomerId equals customer.Id
         orderby invoice.DueDate, invoice.Id
         select new InvoiceWithCustomer(invoice, customer.Name)).ToListAsync(cancellationToken);
}
