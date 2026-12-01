using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260702150000_AddRegistrationAddon")]
    public partial class AddRegistrationAddon : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EventAdditionalBooking: Stack-Kapazität + Self-Service-Flag
            migrationBuilder.AddColumn<int>(
                name: "TotalCapacity",
                table: "EventAdditionalBookings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAvailableForSelfService",
                table: "EventAdditionalBookings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // RegistrationAddons: Buchung eines Add-ons durch Teilnehmer
            migrationBuilder.CreateTable(
                name: "RegistrationAddons",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AdditionalBookingId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false, defaultValue: "Booked"),
                    WaitlistPosition = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationAddons", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegistrationAddons_Registrations_RegistrationId",
                        column: x => x.RegistrationId,
                        principalTable: "Registrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RegistrationAddons_EventAdditionalBookings_AdditionalBookingId",
                        column: x => x.AdditionalBookingId,
                        principalTable: "EventAdditionalBookings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationAddons_RegistrationId_AdditionalBookingId",
                table: "RegistrationAddons",
                columns: new[] { "RegistrationId", "AdditionalBookingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationAddons_AdditionalBookingId",
                table: "RegistrationAddons",
                column: "AdditionalBookingId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "RegistrationAddons");

            migrationBuilder.DropColumn(name: "TotalCapacity", table: "EventAdditionalBookings");
            migrationBuilder.DropColumn(name: "IsAvailableForSelfService", table: "EventAdditionalBookings");
        }
    }
}
