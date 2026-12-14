using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CharacterEditing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CharacterChangedAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CharacterEditOverride",
                table: "Registrations",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CharacterEditEnabled",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "CharacterEditUntil",
                table: "Events",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RegistrationCharacterChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ByParticipant = table.Column<bool>(type: "boolean", nullable: false),
                    ChangedBy = table.Column<string>(type: "text", nullable: true),
                    Field = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    OldValue = table.Column<string>(type: "text", nullable: true),
                    NewValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationCharacterChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegistrationCharacterChanges_Registrations_RegistrationId",
                        column: x => x.RegistrationId,
                        principalTable: "Registrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationCharacterChanges_RegistrationId_ChangedAt",
                table: "RegistrationCharacterChanges",
                columns: new[] { "RegistrationId", "ChangedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RegistrationCharacterChanges");

            migrationBuilder.DropColumn(
                name: "CharacterChangedAt",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CharacterEditOverride",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CharacterEditEnabled",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "CharacterEditUntil",
                table: "Events");
        }
    }
}
