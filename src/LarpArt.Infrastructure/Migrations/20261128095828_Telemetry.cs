using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Telemetry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TelemetryCounters",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    HourStartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Count = table.Column<long>(type: "bigint", nullable: false),
                    SumSeconds = table.Column<double>(type: "double precision", nullable: true),
                    MinSeconds = table.Column<double>(type: "double precision", nullable: true),
                    MaxSeconds = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TelemetryCounters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TelemetryPackages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    HourStartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TelemetryPackages", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TelemetryCounters_HourStartUtc_Key",
                table: "TelemetryCounters",
                columns: new[] { "HourStartUtc", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TelemetryPackages_HourStartUtc",
                table: "TelemetryPackages",
                column: "HourStartUtc",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TelemetryPackages_Status",
                table: "TelemetryPackages",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TelemetryCounters");

            migrationBuilder.DropTable(
                name: "TelemetryPackages");
        }
    }
}
