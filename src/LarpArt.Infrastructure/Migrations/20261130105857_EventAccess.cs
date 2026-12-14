using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EventAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanCreateEvents",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EventScope",
                table: "RoleConfigs",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "All");

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                table: "Events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EventAccesses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RoleName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Rights = table.Column<int>(type: "integer", nullable: false),
                    GrantedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventAccesses", x => x.Id);
                    table.CheckConstraint("CK_EventAccesses_UserOrRole", "(\"UserId\" IS NULL) <> (\"RoleName\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_EventAccesses_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EventAccesses_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EventAccesses_EventId_RoleName",
                table: "EventAccesses",
                columns: new[] { "EventId", "RoleName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EventAccesses_EventId_UserId",
                table: "EventAccesses",
                columns: new[] { "EventId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EventAccesses_RoleName",
                table: "EventAccesses",
                column: "RoleName");

            migrationBuilder.CreateIndex(
                name: "IX_EventAccesses_UserId",
                table: "EventAccesses",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EventAccesses");

            migrationBuilder.DropColumn(
                name: "CanCreateEvents",
                table: "RoleConfigs");

            migrationBuilder.DropColumn(
                name: "EventScope",
                table: "RoleConfigs");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Events");
        }
    }
}
