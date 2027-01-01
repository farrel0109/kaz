using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services;

/// <summary>Invoice, PO, dan perkiraan kas yang diisi pemilik. Agen tidak punya jalan ke sini.</summary>
public class DataEntryService(
    DataEntryRepository repository, CashDataRepository cashData, IOptions<DemoOptions> demo, IOptions<BusinessOptions> real,
    RecheckQueue rechecks)
{
    public async Task<ServiceResult<CreatedResponse>> AddInvoiceAsync(AddInvoiceRequest request, CancellationToken cancellationToken) =>
        await AddAsync(DataChange.InvoiceAdded,
            today => InputRules.Amount(request.Amount) ?? InputRules.Date(request.DueDate, today, "Jatuh tempo")
                ?? PartyError(request.CustomerId is not null, request.NewCustomer is not null, request.NewCustomer?.Name, "pelanggan")
                ?? InputRules.Days(request.NewCustomer?.AvgDaysLate ?? 0, "Rata-rata telat bayar"),
            async (businessId, _) =>
            {
                var customerId = request.CustomerId ?? Guid.NewGuid();
                if (request.NewCustomer is { } customer)
                {
                    var name = Clean(customer.Name)!;
                    if (await repository.IsNameUsedAsync(name, cancellationToken)) return (Guid.Empty, NameUsed(name));
                    repository.Add(new Customer { Id = customerId, BusinessId = businessId, Name = name, AvgDaysLate = customer.AvgDaysLate });
                }
                else if (!await repository.CustomerExistsAsync(customerId, cancellationToken)) return (Guid.Empty, "Pelanggan tidak ditemukan.");

                var invoice = new Invoice
                {
                    Id = Guid.NewGuid(), BusinessId = businessId, CustomerId = customerId, Amount = request.Amount, DueDate = request.DueDate
                };
                repository.Add(invoice);
                return (invoice.Id, null);
            }, cancellationToken);

    public async Task<ServiceResult<CreatedResponse>> AddPurchaseOrderAsync(AddPurchaseOrderRequest request, CancellationToken cancellationToken) =>
        await AddAsync(DataChange.PurchaseOrderAdded,
            today => InputRules.Amount(request.Amount) ?? InputRules.Date(request.PayDate, today, "Tanggal bayar")
                ?? PartyError(request.SupplierId is not null, request.NewSupplier is not null, request.NewSupplier?.Name, "supplier")
                ?? InputRules.Days(request.StockDaysLeft, "Sisa hari stok"),
            async (businessId, today) =>
            {
                var supplierId = request.SupplierId ?? Guid.NewGuid();
                if (request.NewSupplier is { } supplier)
                {
                    var name = Clean(supplier.Name)!;
                    if (await repository.IsNameUsedAsync(name, cancellationToken)) return (Guid.Empty, NameUsed(name));
                    repository.Add(new Supplier
                    {
                        Id = supplierId, BusinessId = businessId, Name = name, AllowsPartialPayment = supplier.AllowsPartialPayment
                    });
                }
                else if (!await repository.SupplierExistsAsync(supplierId, cancellationToken)) return (Guid.Empty, "Supplier tidak ditemukan.");

                var po = new PurchaseOrder
                {
                    Id = Guid.NewGuid(), BusinessId = businessId, SupplierId = supplierId, Amount = request.Amount, PayDate = request.PayDate,
                    StockDaysLeft = request.StockDaysLeft, StockCountedOn = today, IsBestSeller = request.IsBestSeller, IsShipped = request.IsShipped
                };
                repository.Add(po);
                return (po.Id, null);
            }, cancellationToken);

    public async Task<ServiceResult<CreatedResponse>> AddCashForecastAsync(AddCashForecastRequest request, CancellationToken cancellationToken) =>
        await AddAsync(DataChange.CashAdded,
            today => InputRules.Amount(request.Amount) ?? InputRules.Date(request.EntryDate, today, "Tanggal")
                // Mesin kas mengabaikan perkiraan sebelum hari ini, jadi lebih baik ditolak daripada diam-diam tidak dihitung.
                ?? (request.EntryDate < today ? $"Perkiraan kas tidak boleh sebelum {PlanExplanation.Date(today)}." : null)
                ?? InputRules.Text(request.Category, "Kategori")
                ?? (!Enum.IsDefined(request.Direction) || !Enum.IsDefined(request.Certainty) ? "Jenis kas atau kepastiannya tidak dikenal." : null)
                ?? (request is { Direction: CashDirection.Out, Certainty: not CashCertainty.Certain } ? "Kas keluar selalu dihitung pasti." : null),
            (businessId, _) =>
            {
                var entry = new CashEntry
                {
                    Id = Guid.NewGuid(), BusinessId = businessId, EntryDate = request.EntryDate, Amount = request.Amount,
                    Direction = request.Direction, Category = Clean(request.Category)!, IsForecast = true, Certainty = request.Certainty
                };
                repository.Add(entry);
                return Task.FromResult<(Guid, string?)>((entry.Id, null));
            }, cancellationToken);

    private async Task<ServiceResult<CreatedResponse>> AddAsync(
        DataChange change, Func<DateOnly, string?> validate, Func<Guid, DateOnly, Task<(Guid Id, string? Error)>> add, CancellationToken cancellationToken)
    {
        if (await cashData.GetTodayAsync(cancellationToken) is not { } today)
            return ServiceResult<CreatedResponse>.Conflict(AgentService.NoContext);
        if (validate(today) is { } error) return ServiceResult<CreatedResponse>.Invalid(error);

        await using var transaction = await repository.BeginAsync(cancellationToken);
        if (await repository.LockBusinessAsync(cancellationToken) is not { } business)
            return ServiceResult<CreatedResponse>.NotFound("Usaha tidak ditemukan.");
        var (limit, full) = business.IsDemo
            ? (demo.Value.RowsPerSession, $"Sesi demo ini sudah berisi {demo.Value.RowsPerSession} data tambahan. Keluar, lalu mulai sesi baru.")
            : (real.Value.RowsPerBusiness, $"Usaha ini sudah berisi {real.Value.RowsPerBusiness} invoice, PO, dan perkiraan kas. Itu batasnya.");
        if (await repository.CountAddedAsync(business.IsDemo, cancellationToken) >= limit) return ServiceResult<CreatedResponse>.TooMany(full);
        var (id, addError) = await add(business.Id, today);
        if (addError is not null) return ServiceResult<CreatedResponse>.Invalid(addError);
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        rechecks.Add(business.Id, change);
        return new(new CreatedResponse(id));
    }

    private static string? PartyError(bool hasId, bool hasNew, string? newName, string party) =>
        hasId == hasNew ? $"Pilih {party} yang sudah ada, atau isi {party} baru." : hasNew ? InputRules.Text(newName, $"Nama {party}") : null;

    private static string? Clean(string? text) => text?.Trim();

    private static string NameUsed(string name) => $"Nama {name} sudah dipakai. Pilih dari daftar, atau pakai nama lain.";
}
