using System.Text.Json;
using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace KaZ.Tests;

/// <summary>Form data pemilik: pemeriksaan di server, batas per sesi, dan pemisahan antar sesi.</summary>
public class DataEntryTests
{
    private static readonly DateOnly Jan10 = new(2027, 1, 10), Jan20 = new(2027, 1, 20);

    private static async Task<T> UseAsync<T>(Guid business, Func<AppDbContext, Task<T>> work)
    {
        await using var db = TestDatabase.Create(business);
        return await work(db);
    }

    private static Task<ServiceResult<CreatedResponse>> AddAsync(
        Guid business, Func<DataEntryService, Task<ServiceResult<CreatedResponse>>> add, int limit = 50) =>
        UseAsync(business, db => add(new DataEntryService(
            new DataEntryRepository(db), new CashDataRepository(db, TimeProvider.System), Options.Create(TestDatabase.Limits(rowsPerSession: limit)),
            Options.Create(TestDatabase.RealLimits(rows: limit)), TestDatabase.Rechecks())));

    private static AddInvoiceRequest Invoice(string? name = "Toko Z", decimal amount = 3_000_000m, DateOnly? due = null, int late = 4) =>
        new(null, new NewCustomerRequest(name, late), amount, due ?? Jan20);

    private static AddPurchaseOrderRequest Po(string? name = "Supplier C", decimal amount = 2_000_000m, DateOnly? pay = null, int stock = 9) =>
        new(null, new NewSupplierRequest(name, AllowsPartialPayment: true), amount, pay ?? Jan20, stock, IsBestSeller: true, IsShipped: false);

    private static AddCashForecastRequest Cash(
        CashDirection direction = CashDirection.Out, decimal amount = 1_000_000m, DateOnly? date = null, string? category = "Sewa",
        CashCertainty certainty = CashCertainty.Certain) => new(direction, amount, date ?? Jan20, category, certainty);

    private static async Task<(DateOnly Start, decimal AtTarget)> ProjectionAsync(Guid business)
    {
        var projection = (await UseAsync(business, db => new CashPlanService(new CashDataRepository(db, TimeProvider.System)).SimulateAsync([], default))).Projection!;
        return (projection.Days[0].Date, projection.AtTarget.Cash);
    }

    private static Task<int> RowsAsync(Guid business) => UseAsync(business, async db =>
        await db.Customers.CountAsync() + await db.Suppliers.CountAsync() + await db.Invoices.CountAsync()
        + await db.PurchaseOrders.CountAsync() + await db.CashEntries.CountAsync());

    [DatabaseFact]
    public async Task Invoice_untuk_pelanggan_baru_dan_lama_tersimpan_terbuka()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        Assert.Null((await AddAsync(business, s => s.AddInvoiceAsync(Invoice("  Toko Z "), default))).Error);
        var customer = await UseAsync(business, db => db.Customers.SingleAsync(c => c.Name == "Toko Z"));
        Assert.Equal(4, customer.AvgDaysLate);

        var added = await AddAsync(business, s => s.AddInvoiceAsync(new(customer.Id, null, 500_000m, new DateOnly(2027, 1, 2)), default));

        var rows = await UseAsync(business, db => new InvoiceService(new InvoiceRepository(db)).GetAllAsync(default));
        Assert.Equal(4, rows.Count);
        var row = rows.Single(r => r.Id == added.Value!.Id);
        Assert.Equal(("Toko Z", 500_000m, InvoiceStatus.Open), (row.CustomerName, row.RemainingAmount, row.Status));
        // Piutang baru masuk kas setelah ditagih atau dibayar.
        Assert.Equal((Jan10, -12_000_000m), await ProjectionAsync(business));
    }

    [DatabaseFact]
    public async Task Po_dan_perkiraan_kas_langsung_mengubah_proyeksi_tanpa_menggeser_awalnya()
    {
        var business = await TestDatabase.CreateBusinessAsync();

        var po = await AddAsync(business, s => s.AddPurchaseOrderAsync(Po(), default));
        Assert.Equal((Jan10, -14_000_000m), await ProjectionAsync(business));
        Assert.Null((await AddAsync(business, s => s.AddCashForecastAsync(Cash(), default))).Error);
        Assert.Null((await AddAsync(business, s => s.AddCashForecastAsync(
            Cash(CashDirection.In, 5_000_000m, Jan10, "Pinjaman keluarga", CashCertainty.Promised), default))).Error);

        Assert.Equal((Jan10, -10_000_000m), await ProjectionAsync(business));
        Assert.True(await UseAsync(business, db => db.CashEntries.Where(e => e.Category != "Saldo awal").AllAsync(e => e.IsForecast)));
        // Pilihan "boleh bayar sebagian" di form sampai ke mesin kas.
        var half = await UseAsync(business, db => new CashPlanService(new CashDataRepository(db, TimeProvider.System)).SimulateAsync(
            [new ProposedAction { Type = PlanActionType.PartialPayPo, TargetId = po.Value!.Id, Date = new DateOnly(2027, 1, 26) }], default));
        Assert.Equal(-9_000_000m, half.Projection!.AtTarget.Cash);
    }

    public static TheoryData<string, Func<DataEntryService, Task<ServiceResult<CreatedResponse>>>> InvalidRequests => new()
    {
        { "Nominal", s => s.AddInvoiceAsync(Invoice(amount: 0), default) },
        { "Nominal", s => s.AddInvoiceAsync(Invoice(amount: -1), default) },
        { "Nominal", s => s.AddInvoiceAsync(Invoice(amount: 0.004m), default) },
        { "Nominal", s => s.AddPurchaseOrderAsync(Po(amount: InputRules.MaxAmount + 1), default) },
        { "Jatuh tempo", s => s.AddInvoiceAsync(Invoice(due: new DateOnly(2030, 1, 1)), default) },
        { "Jatuh tempo", s => s.AddInvoiceAsync(Invoice(due: default(DateOnly)), default) },
        { "Nama pelanggan", s => s.AddInvoiceAsync(Invoice("   "), default) },
        { "Nama pelanggan", s => s.AddInvoiceAsync(Invoice("Toko\nZ"), default) },
        { "Nama pelanggan", s => s.AddInvoiceAsync(Invoice(new string('a', 61)), default) },
        { "sudah dipakai", s => s.AddInvoiceAsync(Invoice("toko x"), default) },
        { "sudah dipakai", s => s.AddPurchaseOrderAsync(Po("Toko X"), default) },
        { "telat bayar", s => s.AddInvoiceAsync(Invoice(late: -1), default) },
        { "Pilih pelanggan", s => s.AddInvoiceAsync(new(null, null, 1_000m, Jan20), default) },
        { "Pilih pelanggan", s => s.AddInvoiceAsync(Invoice() with { CustomerId = Guid.NewGuid() }, default) },
        { "tidak ditemukan", s => s.AddInvoiceAsync(new(Guid.NewGuid(), null, 1_000m, Jan20), default) },
        { "tidak ditemukan", s => s.AddPurchaseOrderAsync(Po() with { NewSupplier = null, SupplierId = Guid.NewGuid() }, default) },
        { "Sisa hari stok", s => s.AddPurchaseOrderAsync(Po(stock: -1), default) },
        { "Tanggal bayar", s => s.AddPurchaseOrderAsync(Po(pay: new DateOnly(2020, 1, 1)), default) },
        { "tidak boleh sebelum", s => s.AddCashForecastAsync(Cash(date: new DateOnly(2027, 1, 9)), default) },
        { "Kategori", s => s.AddCashForecastAsync(Cash(category: null), default) },
        { "tidak dikenal", s => s.AddCashForecastAsync(Cash((CashDirection)9), default) },
        { "selalu dihitung pasti", s => s.AddCashForecastAsync(Cash(certainty: CashCertainty.Uncertain), default) }
    };

    [DatabaseTheory]
    [MemberData(nameof(InvalidRequests), DisableDiscoveryEnumeration = true)]
    public async Task Input_salah_ditolak_dengan_penjelasan(string expected, Func<DataEntryService, Task<ServiceResult<CreatedResponse>>> add)
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var before = await RowsAsync(business);

        var result = await AddAsync(business, add);

        Assert.Equal(400, result.StatusCode);
        Assert.Contains(expected, result.Error);
        Assert.Equal(before, await RowsAsync(business));
    }

    [Theory]
    [InlineData("""{"direction":"In","amount":1,"entryDate":"2027-01-20","category":"x"}""", typeof(AddCashForecastRequest))]
    [InlineData("""{"amount":1,"payDate":"2027-01-20","stockDaysLeft":3,"isBestSeller":true}""", typeof(AddPurchaseOrderRequest))]
    [InlineData("""{"name":"Toko Z"}""", typeof(NewCustomerRequest))]
    public void Isian_yang_tidak_dikirim_tidak_diberi_nilai_bawaan(string json, Type type)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, type, options));
    }

    [DatabaseFact]
    public async Task Batas_data_tambahan_tidak_terlewati_oleh_permintaan_bersamaan()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        // Kas nyata dari pembayaran tidak memakai jatah data tambahan.
        await UseAsync(business, async db =>
        {
            var invoice = await db.Invoices.AsNoTracking().FirstAsync();
            return (await TestDatabase.Payments(db, business).PayInvoiceAsync(invoice.Id, new(invoice.Amount, invoice.Amount), default)).Value!;
        });

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(n => AddAsync(business, s => (n % 3) switch
        {
            0 => s.AddInvoiceAsync(Invoice($"Toko {n}"), default),
            1 => s.AddPurchaseOrderAsync(Po($"Supplier {n}"), default),
            _ => s.AddCashForecastAsync(Cash(), default)
        }, limit: 4)));

        Assert.Equal(4, results.Count(r => r.Error is null));
        Assert.All(results.Where(r => r.Error is not null), r => Assert.Equal((429, true), (r.StatusCode, r.Error!.Contains("4 data tambahan"))));
        Assert.Null((await AddAsync(await TestDatabase.CreateBusinessAsync(), s => s.AddCashForecastAsync(Cash(), default), limit: 4)).Error);
    }

    [DatabaseFact]
    public async Task Sesi_lain_tidak_bisa_memakai_atau_mengubah_data_sesi_ini()
    {
        var business = await TestDatabase.CreateBusinessAsync();
        var other = await TestDatabase.CreateBusinessAsync();
        var customer = await UseAsync(business, db => db.Customers.Select(c => c.Id).FirstAsync());
        var supplier = await UseAsync(business, db => db.Suppliers.Select(s => s.Id).FirstAsync());
        var before = await RowsAsync(business);

        Assert.Equal(400, (await AddAsync(other, s => s.AddInvoiceAsync(new(customer, null, 1_000m, Jan20), default))).StatusCode);
        Assert.Equal(400, (await AddAsync(other, s => s.AddPurchaseOrderAsync(Po() with { NewSupplier = null, SupplierId = supplier }, default))).StatusCode);
        // Nama yang sama di sesi lain tidak bentrok, dan datanya tidak masuk ke sesi ini.
        Assert.Null((await AddAsync(other, s => s.AddInvoiceAsync(Invoice(), default))).Error);
        Assert.Null((await AddAsync(business, s => s.AddInvoiceAsync(Invoice(), default))).Error);

        Assert.Equal(before + 2, await RowsAsync(business));
    }

    [Fact]
    public void Batas_data_tambahan_wajib_diisi_di_konfigurasi()
    {
        var options = TestDatabase.Configuration.GetSection("Demo").Get<DemoOptions>()!;

        Assert.Equal((50, true), (options.RowsPerSession, options.IsValid()));
        options.RowsPerSession = 0;
        Assert.False(options.IsValid());
    }
}
