using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StripePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "StripeEnabled",
                table: "SiteSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "StripeSecretKeyEncrypted",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StripeWebhookSecretEncrypted",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "PaymentOperations",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowStripe",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StripeEnabled",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StripeSecretKeyEncrypted",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StripeWebhookSecretEncrypted",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "PaymentOperations");

            migrationBuilder.DropColumn(
                name: "AllowStripe",
                table: "Events");
        }
    }
}
