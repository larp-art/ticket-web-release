using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddonCancellationMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancellationMode",
                table: "EventAdditionalBookings",
                type: "text",
                nullable: false,
                // Bestehende Zusatzbuchungen: Storno wie das Ticket (Storno-Staffel)
                defaultValue: "AsTicket");

            migrationBuilder.AddColumn<string>(
                name: "CancellationTerms",
                table: "EventAdditionalBookings",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CancellationMode",
                table: "EventAdditionalBookings");

            migrationBuilder.DropColumn(
                name: "CancellationTerms",
                table: "EventAdditionalBookings");
        }
    }
}
