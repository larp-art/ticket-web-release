using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocationHubUpdates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "HubCheckedAt",
                table: "Locations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HubSkippedRevision",
                table: "Locations",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HubUpdateRevision",
                table: "Locations",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HubCheckedAt",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "HubSkippedRevision",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "HubUpdateRevision",
                table: "Locations");
        }
    }
}
