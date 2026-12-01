using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PaymentStages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "StageLockedId",
                table: "Registrations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StageLockedLabel",
                table: "Registrations",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StageLockedOn",
                table: "Registrations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "StagePriceLocked",
                table: "Registrations",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentPolicy",
                table: "Events",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Deadline");

            migrationBuilder.AddColumn<string>(
                name: "PriceStagesJson",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StageReminderDays",
                table: "Events",
                type: "integer",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.AddColumn<string>(
                name: "StageReminderMode",
                table: "Events",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Off");

            migrationBuilder.CreateTable(
                name: "PaymentStageReminderLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    StageId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentStageReminderLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentStageReminderLogs_RegistrationId_StageId",
                table: "PaymentStageReminderLogs",
                columns: new[] { "RegistrationId", "StageId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentStageReminderLogs");

            migrationBuilder.DropColumn(
                name: "StageLockedId",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "StageLockedLabel",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "StageLockedOn",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "StagePriceLocked",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "PaymentPolicy",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PriceStagesJson",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "StageReminderDays",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "StageReminderMode",
                table: "Events");
        }
    }
}
