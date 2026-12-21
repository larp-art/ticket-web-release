using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocationNewsHidden : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LocationNewsHiddenAt",
                table: "Events",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LocationNewsHiddenAt",
                table: "Events");
        }
    }
}
