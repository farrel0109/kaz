using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KaZ.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RealBusinesses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "closed_at",
                table: "cash_goals",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "final_cash",
                table: "cash_goals",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "access_code_hash",
                table: "businesses",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "time_zone",
                table: "businesses",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "business_run_count",
                table: "agent_usage",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "ix_businesses_access_code_hash",
                table: "businesses",
                column: "access_code_hash",
                unique: true);

            // Sebelum migration ini, semua usaha dibuat sebagai demo atau oleh test. Tidak ada yang punya kode akses.
            migrationBuilder.Sql("UPDATE businesses SET is_demo = TRUE, expires_at = NULL WHERE NOT is_demo");

            migrationBuilder.AddCheckConstraint(
                name: "ck_businesses_kind",
                table: "businesses",
                sql: "CASE WHEN is_demo THEN time_zone IS NULL AND access_code_hash IS NULL ELSE time_zone IS NOT NULL AND access_code_hash IS NOT NULL AND expires_at IS NULL END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_businesses_access_code_hash",
                table: "businesses");

            migrationBuilder.DropCheckConstraint(
                name: "ck_businesses_kind",
                table: "businesses");

            migrationBuilder.DropColumn(
                name: "closed_at",
                table: "cash_goals");

            migrationBuilder.DropColumn(
                name: "final_cash",
                table: "cash_goals");

            migrationBuilder.DropColumn(
                name: "access_code_hash",
                table: "businesses");

            migrationBuilder.DropColumn(
                name: "time_zone",
                table: "businesses");

            migrationBuilder.DropColumn(
                name: "business_run_count",
                table: "agent_usage");
        }
    }
}
