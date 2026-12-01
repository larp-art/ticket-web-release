using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GroupsAndCampGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CampGroupId",
                table: "Registrations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CampGroups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Color = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Symbol = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ImageUrl = table.Column<string>(type: "text", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampGroups_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DistributionMarkers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PositionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    X = table.Column<double>(type: "double precision", nullable: false),
                    Y = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionMarkers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DistributionMarkers_DistributionPositions_PositionId",
                        column: x => x.PositionId,
                        principalTable: "DistributionPositions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DistributionMarkers_Registrations_RegistrationId",
                        column: x => x.RegistrationId,
                        principalTable: "Registrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlayerGroups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NameKey = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CampGroupMembers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    CampGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    NameKey = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampGroupMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampGroupMembers_CampGroups_CampGroupId",
                        column: x => x.CampGroupId,
                        principalTable: "CampGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Registrations_CampGroupId",
                table: "Registrations",
                column: "CampGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_CampGroupMembers_CampGroupId",
                table: "CampGroupMembers",
                column: "CampGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_CampGroupMembers_EventId_NameKey",
                table: "CampGroupMembers",
                columns: new[] { "EventId", "NameKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CampGroups_EventId",
                table: "CampGroups",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_DistributionMarkers_PositionId",
                table: "DistributionMarkers",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_DistributionMarkers_RegistrationId",
                table: "DistributionMarkers",
                column: "RegistrationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerGroups_NameKey",
                table: "PlayerGroups",
                column: "NameKey",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Registrations_CampGroups_CampGroupId",
                table: "Registrations",
                column: "CampGroupId",
                principalTable: "CampGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Gruppenliste mit den bisher eingetragenen Namen füllen. NameKey bleibt leer: Die Vergleichsregeln stehen in C#
            // (PlayerGroup.Key), PlayerGroupList.CompleteImportAsync trägt ihn gleich nach der Migration ein und fasst
            // Schreibweisen zusammen. CreatedAt = erste Anmeldung mit dem Namen, die früheste Schreibweise gewinnt.
            migrationBuilder.Sql("""
                INSERT INTO "PlayerGroups" ("Id", "Name", "NameKey", "CreatedAt")
                SELECT gen_random_uuid(), n.name, NULL, min(n.created)
                FROM (
                    SELECT btrim("CharacterGroup") AS name, "CreatedAt" AS created FROM "Registrations" WHERE NOT "IsDeleted"
                    UNION ALL
                    SELECT btrim("AssignedGroup"), "CreatedAt" FROM "Registrations" WHERE NOT "IsDeleted"
                ) n
                WHERE n.name <> '' AND length(n.name) <= 120
                GROUP BY n.name;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Registrations_CampGroups_CampGroupId",
                table: "Registrations");

            migrationBuilder.DropTable(
                name: "CampGroupMembers");

            migrationBuilder.DropTable(
                name: "DistributionMarkers");

            migrationBuilder.DropTable(
                name: "PlayerGroups");

            migrationBuilder.DropTable(
                name: "CampGroups");

            migrationBuilder.DropIndex(
                name: "IX_Registrations_CampGroupId",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CampGroupId",
                table: "Registrations");
        }
    }
}
