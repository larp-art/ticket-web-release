using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEventModuleConfigAndCategoryPaymentRecipient : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ModuleConfigJson",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaymentRecipientId",
                table: "EventParticipantCategories",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ModuleConfigJson",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PaymentRecipientId",
                table: "EventParticipantCategories");
        }
    }
}
