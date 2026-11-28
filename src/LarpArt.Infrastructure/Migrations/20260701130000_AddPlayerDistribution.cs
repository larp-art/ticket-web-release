using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260701130000_AddPlayerDistribution")]
    public partial class AddPlayerDistribution : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DistributionPositions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    BackgroundImageUrl = table.Column<string>(type: "text", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionPositions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DistributionPositions_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DistributionRooms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    PositionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "text", nullable: false),
                    BedCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 2),
                    PositionDetail = table.Column<string>(type: "text", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionRooms", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DistributionRooms_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DistributionRooms_DistributionPositions_PositionId",
                        column: x => x.PositionId,
                        principalTable: "DistributionPositions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "DistributionAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    SlotIndex = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DistributionAssignments_DistributionRooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "DistributionRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DistributionAssignments_Registrations_RegistrationId",
                        column: x => x.RegistrationId,
                        principalTable: "Registrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DistributionPositions_EventId",
                table: "DistributionPositions",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_DistributionRooms_EventId",
                table: "DistributionRooms",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_DistributionRooms_PositionId",
                table: "DistributionRooms",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_DistributionAssignments_RoomId_SlotIndex",
                table: "DistributionAssignments",
                columns: new[] { "RoomId", "SlotIndex" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DistributionAssignments_RegistrationId",
                table: "DistributionAssignments",
                column: "RegistrationId",
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DistributionAssignments");
            migrationBuilder.DropTable(name: "DistributionRooms");
            migrationBuilder.DropTable(name: "DistributionPositions");
        }
    }
}
