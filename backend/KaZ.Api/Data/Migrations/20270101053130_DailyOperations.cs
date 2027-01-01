using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KaZ.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DailyOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_orders_amount",
                table: "purchase_orders");

            migrationBuilder.AddColumn<bool>(
                name: "is_schedule_agreed",
                table: "purchase_orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "paid_amount",
                table: "purchase_orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "remainder_pay_date",
                table: "purchase_orders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "stock_counted_on",
                table: "purchase_orders",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateOnly>(
                name: "agreed_date",
                table: "plan_actions",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "supplier_answer",
                table: "plan_actions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "last_morning_check_on",
                table: "businesses",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_opened_at",
                table: "businesses",
                type: "timestamp with time zone",
                nullable: true);

            // Data lama: PO yang lunas sudah dibayar penuh. Sisa stok lama dianggap dihitung hari ini, atau pada tanggal data untuk demo.
            migrationBuilder.Sql("UPDATE purchase_orders SET paid_amount = amount WHERE status = 'Paid'");
            migrationBuilder.Sql("""
                UPDATE purchase_orders p SET stock_counted_on = COALESCE(
                    (SELECT max(c.entry_date) FROM cash_entries c JOIN businesses b ON b.id = c.business_id
                     WHERE c.business_id = p.business_id AND b.is_demo AND NOT c.is_forecast), current_date)
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_orders_amount",
                table: "purchase_orders",
                sql: "amount > 0 AND paid_amount >= 0 AND paid_amount <= amount");

            migrationBuilder.AddCheckConstraint(
                name: "ck_plan_actions_agreed_date",
                table: "plan_actions",
                sql: "(agreed_date IS NOT NULL) = (supplier_answer IS NOT DISTINCT FROM 'Agreed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_orders_amount",
                table: "purchase_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_plan_actions_agreed_date",
                table: "plan_actions");

            migrationBuilder.DropColumn(
                name: "is_schedule_agreed",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "paid_amount",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "remainder_pay_date",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "stock_counted_on",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "agreed_date",
                table: "plan_actions");

            migrationBuilder.DropColumn(
                name: "supplier_answer",
                table: "plan_actions");

            migrationBuilder.DropColumn(
                name: "last_morning_check_on",
                table: "businesses");

            migrationBuilder.DropColumn(
                name: "last_opened_at",
                table: "businesses");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_orders_amount",
                table: "purchase_orders",
                sql: "amount > 0");
        }
    }
}
