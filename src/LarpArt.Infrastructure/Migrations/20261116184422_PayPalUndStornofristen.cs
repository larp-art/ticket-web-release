using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PayPalUndStornofristen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SelfCancelPeriodRule",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SelfCancelPeriodValue",
                table: "SiteSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WithdrawalPeriodRule",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WithdrawalPeriodValue",
                table: "SiteSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CancelledAsWithdrawal",
                table: "Registrations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CancelledBySelf",
                table: "Registrations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ConfirmedAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowBankTransfer",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowPayPal",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "PayPalRecipientId",
                table: "Events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PayPalRecipients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    PayPalMeName = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayPalRecipients", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayPalRecipients");

            migrationBuilder.DropColumn(
                name: "SelfCancelPeriodRule",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "SelfCancelPeriodValue",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "WithdrawalPeriodRule",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "WithdrawalPeriodValue",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "CancelledAsWithdrawal",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CancelledBySelf",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "ConfirmedAt",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "PaidAt",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "AllowBankTransfer",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "AllowPayPal",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PayPalRecipientId",
                table: "Events");
        }
    }
}
