using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEventDiscount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "Registrations",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DiscountLabel",
                table: "Registrations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "Events",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DiscountEnabled",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DiscountLabel",
                table: "Events",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "DiscountLabel",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "DiscountEnabled",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "DiscountLabel",
                table: "Events");
        }
    }
}
