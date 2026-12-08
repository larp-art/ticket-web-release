using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocationHubVariants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Release",
                table: "LocationHubLinks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "VariantsCheckedAt",
                table: "LocationHubLinks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VariantsHandledJson",
                table: "LocationHubLinks",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VariantsJson",
                table: "LocationHubLinks",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Release",
                table: "LocationHubLinks");

            migrationBuilder.DropColumn(
                name: "VariantsCheckedAt",
                table: "LocationHubLinks");

            migrationBuilder.DropColumn(
                name: "VariantsHandledJson",
                table: "LocationHubLinks");

            migrationBuilder.DropColumn(
                name: "VariantsJson",
                table: "LocationHubLinks");
        }
    }
}
