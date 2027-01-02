using System.Security.Claims;
using KaZ.Api.Data;
using KaZ.Api.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Tests;

public class AppDbContextTests
{
    private sealed record FakeBusiness(Guid? BusinessId) : ICurrentBusiness;

    // ToQueryString hanya menyusun SQL, jadi test ini tidak membutuhkan database.
    private static AppDbContext CreateContext(Guid? businessId)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        AppDbContext.Configure(options, "Host=localhost;Database=unused");
        return new AppDbContext(options.Options, new FakeBusiness(businessId));
    }

    [Fact]
    public void Business_memakai_nama_snake_case()
    {
        using var db = CreateContext(Guid.NewGuid());
        var entity = db.Model.FindEntityType(typeof(Business))!;

        Assert.Equal("businesses", entity.GetTableName());
        Assert.Equal("is_demo", entity.FindProperty(nameof(Business.IsDemo))!.GetColumnName());
        Assert.Equal("expires_at", entity.FindProperty(nameof(Business.ExpiresAt))!.GetColumnName());
    }

    [Fact]
    public void Filter_mengikuti_usaha_pada_setiap_context()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        using var firstDb = CreateContext(first);
        using var secondDb = CreateContext(second);

        var firstSql = firstDb.Businesses.ToQueryString();
        var secondSql = secondDb.Businesses.ToQueryString();

        Assert.Contains("WHERE", firstSql);
        Assert.Contains(first.ToString(), firstSql);
        Assert.Contains(second.ToString(), secondSql);
        Assert.DoesNotContain(first.ToString(), secondSql);
    }

    [Fact]
    public void Tanpa_token_filter_memakai_id_kosong()
    {
        using var db = CreateContext(null);

        Assert.Contains(Guid.Empty.ToString(), db.Businesses.ToQueryString());
    }

    [Fact]
    public void Business_id_diambil_dari_claim_token()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id, ReadFromClaim(id.ToString(), authenticated: true));
        Assert.Null(ReadFromClaim(id.ToString(), authenticated: false));
        Assert.Null(ReadFromClaim("bukan-guid", authenticated: true));
    }

    [Fact]
    public void Semua_data_usaha_disaring_dan_terhubung_ke_business()
    {
        using var db = CreateContext(Guid.NewGuid());
        var owned = db.Model.GetEntityTypes()
            .Where(e => typeof(IBusinessOwned).IsAssignableFrom(e.ClrType)).ToList();

        Assert.Equal(
            ["agent_runs", "agent_steps", "approvals", "cash_entries", "cash_goals", "chat_messages", "customers", "inbound_messages", "invoices",
             "outbound_messages", "owner_rules", "plan_actions", "plans", "purchase_orders", "suppliers"],
            owned.Select(e => e.GetTableName()!).Order(StringComparer.Ordinal));
        Assert.All(owned, e =>
        {
            Assert.NotEmpty(e.GetDeclaredQueryFilters());
            Assert.Contains(e.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(Business));
        });
    }

    [Fact]
    public void Kueri_invoice_po_dan_kas_disaring_dengan_business_id()
    {
        var id = Guid.NewGuid();
        using var db = CreateContext(id);

        foreach (var sql in new[] { db.Invoices.ToQueryString(), db.PurchaseOrders.ToQueryString(), db.CashEntries.ToQueryString() })
        {
            Assert.Contains("business_id = @", sql);
            Assert.Contains(id.ToString(), sql);
        }
    }

    [Fact]
    public void Semua_nominal_memakai_numeric_18_2()
    {
        using var db = CreateContext(Guid.NewGuid());
        var money = db.Model.GetEntityTypes().SelectMany(e => e.GetProperties())
            .Where(p => p.ClrType == typeof(decimal)).ToList();

        Assert.Equal(8, money.Count);
        Assert.All(money, p => Assert.Equal("numeric(18,2)", p.GetColumnType()));
    }

    [Fact]
    public void Po_punya_is_shipped_dan_status_disimpan_sebagai_teks()
    {
        using var db = CreateContext(Guid.NewGuid());
        var po = db.Model.FindEntityType(typeof(PurchaseOrder))!;

        Assert.Equal("is_shipped", po.FindProperty(nameof(PurchaseOrder.IsShipped))!.GetColumnName());
        Assert.Equal("character varying(20)", po.FindProperty(nameof(PurchaseOrder.Status))!.GetColumnType());
        Assert.Equal("date", po.FindProperty(nameof(PurchaseOrder.PayDate))!.GetColumnType());
    }

    [Theory]
    [InlineData(typeof(Invoice), typeof(Customer), "customer_id")]
    [InlineData(typeof(PurchaseOrder), typeof(Supplier), "supplier_id")]
    public void Relasi_wajib_dalam_usaha_yang_sama(Type child, Type parent, string column)
    {
        using var db = CreateContext(Guid.NewGuid());
        var fk = Assert.Single(db.Model.FindEntityType(child)!.GetForeignKeys(),
            f => f.PrincipalEntityType.ClrType == parent);

        Assert.Equal(["business_id", column], fk.Properties.Select(p => p.GetColumnName()));
    }

    [Fact]
    public void Menghapus_data_induk_yang_masih_dipakai_ditolak()
    {
        using var db = CreateContext(Guid.NewGuid());
        var foreignKeys = db.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()).ToList();

        Assert.Equal(26, foreignKeys.Count);
        Assert.All(foreignKeys, fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
    }

    private static Guid? ReadFromClaim(string value, bool authenticated)
    {
        var identity = new ClaimsIdentity(
            [new Claim(TokenCurrentBusiness.ClaimType, value)],
            authenticated ? "Test" : null);
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        return new TokenCurrentBusiness(new HttpContextAccessor { HttpContext = http }).BusinessId;
    }
}
