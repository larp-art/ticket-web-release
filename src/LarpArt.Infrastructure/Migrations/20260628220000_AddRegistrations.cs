using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(LarpArt.Infrastructure.Data.AppDbContext))]
    [Migration("20260628220000_AddRegistrations")]
    public partial class AddRegistrations : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Registrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "text", nullable: false),
                    LastName = table.Column<string>(type: "text", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: false),
                    Address = table.Column<string>(type: "text", nullable: false),
                    BirthDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ParticipantCategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgbAccepted = table.Column<bool>(type: "boolean", nullable: false),
                    ImportantInfo = table.Column<string>(type: "text", nullable: true),
                    AdditionalBookingIdsJson = table.Column<string>(type: "text", nullable: true),
                    CharacterName = table.Column<string>(type: "text", nullable: true),
                    CharacterGroup = table.Column<string>(type: "text", nullable: true),
                    CharacterDescription = table.Column<string>(type: "text", nullable: true),
                    CharacterType = table.Column<string>(type: "text", nullable: true),
                    CharacterImageUrl = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false, defaultValue: "Pending"),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Registrations", x => x.Id);
                    table.ForeignKey("FK_Registrations_Events_EventId", x => x.EventId, "Events", "Id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex("IX_Registrations_EventId", "Registrations", "EventId");
            migrationBuilder.CreateIndex("IX_Registrations_Email", "Registrations", "Email");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "Registrations");
        }
    }
}
