using System.Text.Json;
using KaZ.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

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
    public DbSet<OwnerRule> OwnerRules => Set<OwnerRule>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<PlanAction> PlanActions => Set<PlanAction>();
    public DbSet<Approval> Approvals => Set<Approval>();
    public DbSet<OutboundMessage> OutboundMessages => Set<OutboundMessage>();
    public DbSet<InboundMessage> InboundMessages => Set<InboundMessage>();
    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();
    public DbSet<AgentStep> AgentSteps => Set<AgentStep>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<AgentUsage> AgentUsage => Set<AgentUsage>();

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
        modelBuilder.Entity<Business>(business =>
        {
            business.HasQueryFilter(b => b.Id == CurrentBusinessId);
            business.HasIndex(b => b.AccessCodeHash).IsUnique();
            // Usaha nyata tidak punya masa berlaku, jadi pembersih sesi demo tidak bisa mengenainya.
            business.ToTable(t => t.HasCheckConstraint("ck_businesses_kind", "CASE WHEN is_demo THEN time_zone IS NULL AND access_code_hash IS NULL "
                + "ELSE time_zone IS NOT NULL AND access_code_hash IS NOT NULL AND expires_at IS NULL END"));
        });

        // Foreign key ikut membawa business_id, sehingga invoice atau PO tidak bisa menunjuk data usaha lain.
        // Restrict: data induk yang masih dipakai tidak bisa dihapus. Pembersihan sesi demo harus menghapus isinya dulu.
        Reference<Invoice, Customer>(modelBuilder, nameof(Invoice.CustomerId));
        Reference<PurchaseOrder, Supplier>(modelBuilder, nameof(PurchaseOrder.SupplierId));
        Reference<OwnerRule, Customer>(modelBuilder, nameof(OwnerRule.CustomerId));
        Reference<OwnerRule, Supplier>(modelBuilder, nameof(OwnerRule.SupplierId));
        Reference<Plan, CashGoal>(modelBuilder, nameof(Plan.GoalId));
        Reference<PlanAction, Plan>(modelBuilder, nameof(PlanAction.PlanId));
        Reference<Approval, PlanAction>(modelBuilder, nameof(Approval.ActionId));
        Reference<OutboundMessage, PlanAction>(modelBuilder, nameof(OutboundMessage.ActionId));
        Reference<InboundMessage, Invoice>(modelBuilder, nameof(InboundMessage.InvoiceId));
        Reference<AgentRun, CashGoal>(modelBuilder, nameof(AgentRun.GoalId));
        Reference<AgentStep, AgentRun>(modelBuilder, nameof(AgentStep.RunId));

        modelBuilder.Entity<Invoice>().ToTable(t => t.HasCheckConstraint(
            "ck_invoices_amount", "amount > 0 AND paid_amount >= 0 AND paid_amount <= amount"));
        modelBuilder.Entity<PurchaseOrder>().ToTable(t => t.HasCheckConstraint(
            "ck_purchase_orders_amount", "amount > 0 AND paid_amount >= 0 AND paid_amount <= amount"));
        modelBuilder.Entity<CashEntry>().ToTable(t => t.HasCheckConstraint("ck_cash_entries_amount", "amount > 0"));
        modelBuilder.Entity<CashGoal>().ToTable(t => t.HasCheckConstraint("ck_cash_goals_minimum_cash", "minimum_cash >= 0"));

        modelBuilder.Entity<OwnerRule>().ToTable(t => t.HasCheckConstraint(
            "ck_owner_rules_target", "num_nonnulls(customer_id, supplier_id) = 1"));
        modelBuilder.Entity<OutboundMessage>().HasIndex(m => m.ActionId).IsUnique();
        modelBuilder.Entity<Plan>().HasIndex(p => new { p.GoalId, p.Version }).IsUnique();
        modelBuilder.Entity<PlanAction>(action =>
        {
            action.Property(a => a.ActionType).HasConversion(new UpperSnakeConverter<PlanActionType>());
            action.Property(a => a.Status).HasConversion(new UpperSnakeConverter<PlanActionStatus>());
            action.Property(a => a.Payload).HasColumnType("jsonb");
            action.HasIndex(a => a.IdempotencyKey).IsUnique();
            action.ToTable(t => t.HasCheckConstraint(
                "ck_plan_actions_agreed_date", "(agreed_date IS NOT NULL) = (supplier_answer IS NOT DISTINCT FROM 'Agreed')"));
        });
        modelBuilder.Entity<AgentUsage>().HasKey(u => u.Day);
        modelBuilder.Entity<ChatMessage>().HasIndex(m => new { m.BusinessId, m.SentAt });
        // Satu target hanya boleh punya satu agen yang berjalan, supaya versi rencana tidak bertabrakan.
        modelBuilder.Entity<AgentRun>().HasIndex(r => r.GoalId).IsUnique().HasFilter("status = 'Running'");
        modelBuilder.Entity<AgentStep>(step =>
        {
            step.Property(s => s.Input).HasColumnType("jsonb");
            step.Property(s => s.Output).HasColumnType("jsonb");
            step.HasIndex(s => new { s.RunId, s.StepNo }).IsUnique();
        });

        var configureOwned = typeof(AppDbContext).GetMethod(
            nameof(ConfigureOwned),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(e => e.ClrType).ToList())
        {
            if (typeof(IBusinessOwned).IsAssignableFrom(type))
                configureOwned.MakeGenericMethod(type).Invoke(this, [modelBuilder]);
        }
    }

    private static void Reference<TChild, TParent>(ModelBuilder modelBuilder, string foreignKey)
        where TChild : class, IBusinessOwned
        where TParent : class, IBusinessOwned =>
        modelBuilder.Entity<TChild>().HasOne<TParent>().WithMany()
            .HasForeignKey(nameof(IBusinessOwned.BusinessId), foreignKey)
            .HasPrincipalKey(nameof(IBusinessOwned.BusinessId), "Id")
            .OnDelete(DeleteBehavior.Restrict);

    /// <summary>Menyimpan enum seperti di rancangan, misalnya COLLECT_INVOICE.</summary>
    private sealed class UpperSnakeConverter<T>() : ValueConverter<T, string>(
        value => JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString()),
        text => Enum.Parse<T>(text.Replace("_", ""), true))
        where T : struct, Enum;

    private void ConfigureOwned<T>(ModelBuilder modelBuilder) where T : class, IBusinessOwned
    {
        modelBuilder.Entity<T>().HasQueryFilter(e => e.BusinessId == CurrentBusinessId);
        modelBuilder.Entity<T>().HasOne<Business>().WithMany().HasForeignKey(e => e.BusinessId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
