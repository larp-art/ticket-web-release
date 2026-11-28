using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DiscountCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "RegistrationDiscounts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "EventDiscountOptions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CodeValidUntil",
                table: "EventDiscountOptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxRedemptions",
                table: "EventDiscountOptions",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Code",
                table: "RegistrationDiscounts");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "EventDiscountOptions");

            migrationBuilder.DropColumn(
                name: "CodeValidUntil",
                table: "EventDiscountOptions");

            migrationBuilder.DropColumn(
                name: "MaxRedemptions",
                table: "EventDiscountOptions");
        }
    }
}
