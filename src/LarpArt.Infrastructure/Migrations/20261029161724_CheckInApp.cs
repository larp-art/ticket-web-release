using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CheckInApp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanCheckIn",
                table: "TicketTypePermissions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanCheckInAll",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanResolveCheckInConflicts",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanUseCheckInApp",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "CheckInToken",
                table: "Registrations",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            migrationBuilder.AddColumn<string>(
                name: "TicketCodeFormat",
                table: "Events",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Number");

            migrationBuilder.AddColumn<bool>(
                name: "TicketCodeInEmail",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CheckInChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    TxId = table.Column<long>(type: "bigint", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CheckInChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CheckInConflicts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: true),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Message = table.Column<string>(type: "text", nullable: false),
                    ServerStateJson = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ResolvedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ResolutionNote = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CheckInConflicts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CheckInConflicts_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CheckInDevices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SecretHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CheckInDevices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CheckInDevices_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CheckInOperations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    Offline = table.Column<bool>(type: "boolean", nullable: false),
                    ClientTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Message = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CheckInOperations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CheckInOperations_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CheckInDeviceSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CheckInDeviceSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CheckInDeviceSessions_CheckInDevices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "CheckInDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Registrations_CheckInToken",
                table: "Registrations",
                column: "CheckInToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CheckInChanges_ChangedAt",
                table: "CheckInChanges",
                column: "ChangedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CheckInChanges_EventId_TxId",
                table: "CheckInChanges",
                columns: new[] { "EventId", "TxId" });

            migrationBuilder.CreateIndex(
                name: "IX_CheckInConflicts_EventId_Status",
                table: "CheckInConflicts",
                columns: new[] { "EventId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CheckInConflicts_OperationId",
                table: "CheckInConflicts",
                column: "OperationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CheckInDevices_EventId",
                table: "CheckInDevices",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_CheckInDeviceSessions_DeviceId_UserId",
                table: "CheckInDeviceSessions",
                columns: new[] { "DeviceId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CheckInOperations_EventId_RegistrationId",
                table: "CheckInOperations",
                columns: new[] { "EventId", "RegistrationId" });

            // Bestehende Check-In-Rollen behalten ihren Zugang: Die eingebauten Rollen bekommen die neuen Haken
            // vorbelegt (fehlende RoleConfig-Zeilen legt der Start an, siehe SeedRolesAsync).
            migrationBuilder.Sql("""
                UPDATE "RoleConfigs" SET "CanUseCheckInApp" = true, "CanCheckInAll" = true
                WHERE "RoleName" IN ('CheckIn', 'Registrar', 'Ticketverwaltung');
                UPDATE "RoleConfigs" SET "CanResolveCheckInConflicts" = true
                WHERE "RoleName" IN ('Registrar', 'Ticketverwaltung');
                """);

            // Änderungsprotokoll für die Check-In-App: jede Änderung an einer Anmeldung (auch aus Addons
            // oder per SQL) landet in "CheckInChanges" — siehe CheckInChange.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION checkin_log_registration_change() RETURNS trigger AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        INSERT INTO "CheckInChanges" ("EventId", "RegistrationId", "TxId", "ChangedAt")
                        VALUES (OLD."EventId", OLD."Id", pg_current_xact_id()::text::bigint, now());
                        RETURN OLD;
                    END IF;
                    INSERT INTO "CheckInChanges" ("EventId", "RegistrationId", "TxId", "ChangedAt")
                    VALUES (NEW."EventId", NEW."Id", pg_current_xact_id()::text::bigint, now());
                    IF TG_OP = 'UPDATE' AND NEW."EventId" <> OLD."EventId" THEN
                        INSERT INTO "CheckInChanges" ("EventId", "RegistrationId", "TxId", "ChangedAt")
                        VALUES (OLD."EventId", OLD."Id", pg_current_xact_id()::text::bigint, now());
                    END IF;
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER checkin_registration_change
                AFTER INSERT OR UPDATE OR DELETE ON "Registrations"
                FOR EACH ROW EXECUTE FUNCTION checkin_log_registration_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS checkin_registration_change ON "Registrations";
                DROP FUNCTION IF EXISTS checkin_log_registration_change();
                """);

            migrationBuilder.DropTable(
                name: "CheckInChanges");

            migrationBuilder.DropTable(
                name: "CheckInConflicts");

            migrationBuilder.DropTable(
                name: "CheckInDeviceSessions");

            migrationBuilder.DropTable(
                name: "CheckInOperations");

            migrationBuilder.DropTable(
                name: "CheckInDevices");

            migrationBuilder.DropIndex(
                name: "IX_Registrations_CheckInToken",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CanCheckIn",
                table: "TicketTypePermissions");

            migrationBuilder.DropColumn(
                name: "CanCheckInAll",
                table: "RoleConfigs");

            migrationBuilder.DropColumn(
                name: "CanResolveCheckInConflicts",
                table: "RoleConfigs");

            migrationBuilder.DropColumn(
                name: "CanUseCheckInApp",
                table: "RoleConfigs");

            migrationBuilder.DropColumn(
                name: "CheckInToken",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "TicketCodeFormat",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "TicketCodeInEmail",
                table: "Events");
        }
    }
}
