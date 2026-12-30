using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KaZ.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RestrictParentDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cash_entries_businesses_business_id",
                table: "cash_entries");

            migrationBuilder.DropForeignKey(
                name: "fk_cash_goals_businesses_business_id",
                table: "cash_goals");

            migrationBuilder.DropForeignKey(
                name: "fk_customers_businesses_business_id",
                table: "customers");

            migrationBuilder.DropForeignKey(
                name: "fk_invoices_businesses_business_id",
                table: "invoices");

            migrationBuilder.DropForeignKey(
                name: "fk_invoices_customers_business_id_customer_id",
                table: "invoices");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_orders_businesses_business_id",
                table: "purchase_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_orders_suppliers_business_id_supplier_id",
                table: "purchase_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_suppliers_businesses_business_id",
                table: "suppliers");

            migrationBuilder.AddForeignKey(
                name: "fk_cash_entries_businesses_business_id",
                table: "cash_entries",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_cash_goals_businesses_business_id",
                table: "cash_goals",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_customers_businesses_business_id",
                table: "customers",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_businesses_business_id",
                table: "invoices",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_customers_business_id_customer_id",
                table: "invoices",
                columns: new[] { "business_id", "customer_id" },
                principalTable: "customers",
                principalColumns: new[] { "business_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_orders_businesses_business_id",
                table: "purchase_orders",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_orders_suppliers_business_id_supplier_id",
                table: "purchase_orders",
                columns: new[] { "business_id", "supplier_id" },
                principalTable: "suppliers",
                principalColumns: new[] { "business_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_suppliers_businesses_business_id",
                table: "suppliers",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cash_entries_businesses_business_id",
                table: "cash_entries");

            migrationBuilder.DropForeignKey(
                name: "fk_cash_goals_businesses_business_id",
                table: "cash_goals");

            migrationBuilder.DropForeignKey(
                name: "fk_customers_businesses_business_id",
                table: "customers");

            migrationBuilder.DropForeignKey(
                name: "fk_invoices_businesses_business_id",
                table: "invoices");

            migrationBuilder.DropForeignKey(
                name: "fk_invoices_customers_business_id_customer_id",
                table: "invoices");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_orders_businesses_business_id",
                table: "purchase_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_orders_suppliers_business_id_supplier_id",
                table: "purchase_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_suppliers_businesses_business_id",
                table: "suppliers");

            migrationBuilder.AddForeignKey(
                name: "fk_cash_entries_businesses_business_id",
                table: "cash_entries",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_cash_goals_businesses_business_id",
                table: "cash_goals",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_customers_businesses_business_id",
                table: "customers",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_businesses_business_id",
                table: "invoices",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_customers_business_id_customer_id",
                table: "invoices",
                columns: new[] { "business_id", "customer_id" },
                principalTable: "customers",
                principalColumns: new[] { "business_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_orders_businesses_business_id",
                table: "purchase_orders",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_orders_suppliers_business_id_supplier_id",
                table: "purchase_orders",
                columns: new[] { "business_id", "supplier_id" },
                principalTable: "suppliers",
                principalColumns: new[] { "business_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "fk_suppliers_businesses_business_id",
                table: "suppliers",
                column: "business_id",
                principalTable: "businesses",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
