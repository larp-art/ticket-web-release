using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TicketTransferRequest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TransferRequestEmail",
                table: "Registrations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TransferRequestName",
                table: "Registrations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TransferRequestedAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TransferTokenHash",
                table: "Registrations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TransferredFromId",
                table: "Registrations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TransferredToId",
                table: "Registrations",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TransferRequestEmail",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "TransferRequestName",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "TransferRequestedAt",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "TransferTokenHash",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "TransferredFromId",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "TransferredToId",
                table: "Registrations");
        }
    }
}
