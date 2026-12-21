using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260718120000_AddDepositAndCheckInPermissions")]
    public partial class AddDepositAndCheckInPermissions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasDeposit",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "UniformDepositAmount",
                table: "Events",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CheckInCanCreateTickets",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CheckInCanEditTickets",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DepositAmount",
                table: "EventParticipantCategories",
                type: "numeric",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "HasDeposit", table: "Events");
            migrationBuilder.DropColumn(name: "UniformDepositAmount", table: "Events");
            migrationBuilder.DropColumn(name: "CheckInCanCreateTickets", table: "Events");
            migrationBuilder.DropColumn(name: "CheckInCanEditTickets", table: "Events");
            migrationBuilder.DropColumn(name: "DepositAmount", table: "EventParticipantCategories");
        }
    }
}
