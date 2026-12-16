using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TelemetryPeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TelemetryPackages_HourStartUtc",
                table: "TelemetryPackages");

            migrationBuilder.AddColumn<DateTime>(
                name: "PeriodEndUtc",
                table: "TelemetryPackages",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "PeriodStartUtc",
                table: "TelemetryPackages",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            // Bisherige Pakete deckten immer genau ihre Stunde ab
            migrationBuilder.Sql("""
                UPDATE "TelemetryPackages"
                SET "PeriodStartUtc" = "HourStartUtc", "PeriodEndUtc" = "HourStartUtc" + interval '1 hour';
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TelemetryPackages_HourStartUtc",
                table: "TelemetryPackages",
                column: "HourStartUtc");

            migrationBuilder.CreateIndex(
                name: "IX_TelemetryPackages_PeriodStartUtc",
                table: "TelemetryPackages",
                column: "PeriodStartUtc",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TelemetryPackages_HourStartUtc",
                table: "TelemetryPackages");

            migrationBuilder.DropIndex(
                name: "IX_TelemetryPackages_PeriodStartUtc",
                table: "TelemetryPackages");

            migrationBuilder.DropColumn(
                name: "PeriodEndUtc",
                table: "TelemetryPackages");

            migrationBuilder.DropColumn(
                name: "PeriodStartUtc",
                table: "TelemetryPackages");

            migrationBuilder.CreateIndex(
                name: "IX_TelemetryPackages_HourStartUtc",
                table: "TelemetryPackages",
                column: "HourStartUtc",
                unique: true);
        }
    }
}
