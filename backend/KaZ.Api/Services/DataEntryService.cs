using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services;

/// <summary>Invoice, PO, dan perkiraan kas yang diisi pemilik. Agen tidak punya jalan ke sini.</summary>
public class DataEntryService(
    DataEntryRepository repository, CashDataRepository cashData, IOptions<DemoOptions> options, RecheckQueue rechecks)
{
    public const decimal MaxAmount = 10_000_000_000m;
    public const int MaxDays = 365;
    private const int MaxText = 60;

    public async Task<ServiceResult<CreatedResponse>> AddInvoiceAsync(AddInvoiceRequest request, CancellationToken cancellationToken) =>
        await AddAsync(DataChange.InvoiceAdded,
            today => AmountError(request.Amount) ?? DateError(request.DueDate, today, "Jatuh tempo")
                ?? PartyError(request.CustomerId is not null, request.NewCustomer is not null, request.NewCustomer?.Name, "pelanggan")
                ?? DaysError(request.NewCustomer?.AvgDaysLate ?? 0, "Rata-rata telat bayar"),
            async businessId =>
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
            today => AmountError(request.Amount) ?? DateError(request.PayDate, today, "Tanggal bayar")
                ?? PartyError(request.SupplierId is not null, request.NewSupplier is not null, request.NewSupplier?.Name, "supplier")
                ?? DaysError(request.StockDaysLeft, "Sisa hari stok"),
            async businessId =>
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
                    StockDaysLeft = request.StockDaysLeft, IsBestSeller = request.IsBestSeller, IsShipped = request.IsShipped
                };
                repository.Add(po);
                return (po.Id, null);
            }, cancellationToken);

    public async Task<ServiceResult<CreatedResponse>> AddCashForecastAsync(AddCashForecastRequest request, CancellationToken cancellationToken) =>
        await AddAsync(DataChange.CashAdded,
            today => AmountError(request.Amount) ?? DateError(request.EntryDate, today, "Tanggal")
                // Mesin kas mengabaikan perkiraan sebelum hari ini, jadi lebih baik ditolak daripada diam-diam tidak dihitung.
                ?? (request.EntryDate < today ? $"Perkiraan kas tidak boleh sebelum {PlanExplanation.Date(today)}." : null)
                ?? TextError(request.Category, "Kategori")
                ?? (!Enum.IsDefined(request.Direction) || !Enum.IsDefined(request.Certainty) ? "Jenis kas atau kepastiannya tidak dikenal." : null)
                ?? (request is { Direction: CashDirection.Out, Certainty: not CashCertainty.Certain } ? "Kas keluar selalu dihitung pasti." : null),
            businessId =>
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
        DataChange change, Func<DateOnly, string?> validate, Func<Guid, Task<(Guid Id, string? Error)>> add, CancellationToken cancellationToken)
    {
        if (await cashData.GetTodayAsync(cancellationToken) is not { } today)
            return ServiceResult<CreatedResponse>.Conflict(AgentService.NoContext);
        if (validate(today) is { } error) return ServiceResult<CreatedResponse>.Invalid(error);

        await using var transaction = await repository.BeginAsync(cancellationToken);
        if (await repository.LockBusinessAsync(cancellationToken) is not { } businessId)
            return ServiceResult<CreatedResponse>.NotFound("Usaha tidak ditemukan.");
        var limit = options.Value.RowsPerSession;
        if (await repository.CountAddedAsync(cancellationToken) >= limit)
            return ServiceResult<CreatedResponse>.TooMany($"Sesi demo ini sudah berisi {limit} data tambahan. Keluar, lalu mulai sesi baru.");
        var (id, addError) = await add(businessId);
        if (addError is not null) return ServiceResult<CreatedResponse>.Invalid(addError);
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        rechecks.Add(businessId, change);
        return new(new CreatedResponse(id));
    }

    private static string? AmountError(decimal amount) =>
        amount is <= 0 or > MaxAmount || decimal.Truncate(amount) != amount
            ? $"Nominal harus angka bulat dari Rp1 sampai {PlanExplanation.Rupiah(MaxAmount)}." : null;

    private static string? DateError(DateOnly date, DateOnly today, string label) =>
        Math.Abs(date.DayNumber - today.DayNumber) > MaxDays
            ? $"{label} harus antara {PlanExplanation.Date(today.AddDays(-MaxDays))} dan {PlanExplanation.Date(today.AddDays(MaxDays))}." : null;

    private static string? DaysError(int days, string label) =>
        days is < 0 or > MaxDays ? $"{label} harus antara 0 dan {MaxDays} hari." : null;

    private static string? PartyError(bool hasId, bool hasNew, string? newName, string party) =>
        hasId == hasNew ? $"Pilih {party} yang sudah ada, atau isi {party} baru." : hasNew ? TextError(newName, $"Nama {party}") : null;

    private static string? TextError(string? text, string label) =>
        Clean(text) is not { } clean || clean.Length > MaxText || clean.Any(char.IsControl) || !clean.Any(char.IsLetterOrDigit)
            ? $"{label} wajib diisi, paling panjang {MaxText} karakter." : null;

    private static string? Clean(string? text) => text?.Trim();

    private static string NameUsed(string name) => $"Nama {name} sudah dipakai. Pilih dari daftar, atau pakai nama lain.";
}
