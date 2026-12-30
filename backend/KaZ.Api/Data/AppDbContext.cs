using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentBusiness currentBusiness)
    : DbContext(options)
{
    public DbSet<Business> Businesses => Set<Business>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<CashEntry> CashEntries => Set<CashEntry>();
    public DbSet<CashGoal> CashGoals => Set<CashGoal>();

    // Tanpa token nilainya Guid.Empty, sehingga kueri mengembalikan nol baris, bukan semua data.
    private Guid CurrentBusinessId => currentBusiness.BusinessId ?? Guid.Empty;

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Business>().HasQueryFilter(b => b.Id == CurrentBusinessId);

        // Foreign key ikut membawa business_id, sehingga invoice atau PO tidak bisa menunjuk data usaha lain.
        // Restrict: data induk yang masih dipakai tidak bisa dihapus. Pembersihan sesi demo harus menghapus isinya dulu.
        modelBuilder.Entity<Invoice>(invoice =>
        {
            invoice.HasOne<Customer>().WithMany()
                .HasForeignKey(i => new { i.BusinessId, i.CustomerId })
                .HasPrincipalKey(c => new { c.BusinessId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            invoice.ToTable(t => t.HasCheckConstraint(
                "ck_invoices_amount", "amount > 0 AND paid_amount >= 0 AND paid_amount <= amount"));
        });
        modelBuilder.Entity<PurchaseOrder>(po =>
        {
            po.HasOne<Supplier>().WithMany()
                .HasForeignKey(p => new { p.BusinessId, p.SupplierId })
                .HasPrincipalKey(s => new { s.BusinessId, s.Id })
                .OnDelete(DeleteBehavior.Restrict);
            po.ToTable(t => t.HasCheckConstraint("ck_purchase_orders_amount", "amount > 0"));
        });
        modelBuilder.Entity<CashEntry>().ToTable(t => t.HasCheckConstraint("ck_cash_entries_amount", "amount > 0"));
        modelBuilder.Entity<CashGoal>().ToTable(t => t.HasCheckConstraint("ck_cash_goals_minimum_cash", "minimum_cash >= 0"));

        var configureOwned = typeof(AppDbContext).GetMethod(
            nameof(ConfigureOwned),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(e => e.ClrType).ToList())
        {
            if (typeof(IBusinessOwned).IsAssignableFrom(type))
                configureOwned.MakeGenericMethod(type).Invoke(this, [modelBuilder]);
        }
    }

    private void ConfigureOwned<T>(ModelBuilder modelBuilder) where T : class, IBusinessOwned
    {
        modelBuilder.Entity<T>().HasQueryFilter(e => e.BusinessId == CurrentBusinessId);
        modelBuilder.Entity<T>().HasOne<Business>().WithMany().HasForeignKey(e => e.BusinessId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
