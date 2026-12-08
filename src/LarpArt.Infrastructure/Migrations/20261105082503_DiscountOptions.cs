using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DiscountOptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EventDiscountOptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Label = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    PerCategory = table.Column<bool>(type: "boolean", nullable: false),
                    CategoryAmountsJson = table.Column<string>(type: "text", nullable: true),
                    RequiresReason = table.Column<bool>(type: "boolean", nullable: false),
                    RequiresLogin = table.Column<bool>(type: "boolean", nullable: false),
                    AllowedRolesJson = table.Column<string>(type: "text", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventDiscountOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EventDiscountOptions_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RegistrationDiscounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    DiscountOptionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Label = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationDiscounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegistrationDiscounts_EventDiscountOptions_DiscountOptionId",
                        column: x => x.DiscountOptionId,
                        principalTable: "EventDiscountOptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RegistrationDiscounts_Registrations_RegistrationId",
                        column: x => x.RegistrationId,
                        principalTable: "Registrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EventDiscountOptions_EventId",
                table: "EventDiscountOptions",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationDiscounts_DiscountOptionId",
                table: "RegistrationDiscounts",
                column: "DiscountOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationDiscounts_RegistrationId",
                table: "RegistrationDiscounts",
                column: "RegistrationId");

            // Bisherigen Rabatt (ein Rabatt je Veranstaltung) als erste Rabattoption übernehmen, Beträge je Ticketart mit
            // den Ticketart-IDs als Schlüssel. Nur Veranstaltungen, bei denen der Rabatt eingeschaltet war.
            migrationBuilder.Sql("""
                INSERT INTO "EventDiscountOptions" ("Id", "EventId", "Label", "Amount", "PerCategory", "CategoryAmountsJson",
                                                    "RequiresReason", "RequiresLogin", "AllowedRolesJson", "SortOrder")
                SELECT gen_random_uuid(), e."Id", COALESCE(btrim(e."DiscountLabel"), ''),
                       CASE WHEN e."DiscountAmount" > 0 THEN round(e."DiscountAmount", 2) END,
                       e."DiscountPerCategory",
                       (SELECT json_object_agg(c."Id"::text, round(c."DiscountAmount", 2))::text
                          FROM "EventParticipantCategories" c WHERE c."EventId" = e."Id" AND c."DiscountAmount" > 0),
                       false, false, NULL, 0
                  FROM "Events" e
                 WHERE e."DiscountEnabled";
                """);

            // Rabatte bestehender Anmeldungen als Einzelrabatt übernehmen (Summe bleibt in Registrations.DiscountAmount/-Label).
            migrationBuilder.Sql("""
                INSERT INTO "RegistrationDiscounts" ("Id", "RegistrationId", "DiscountOptionId", "Label", "Amount", "Reason", "CreatedAt")
                SELECT gen_random_uuid(), r."Id", o."Id", COALESCE(r."DiscountLabel", ''), r."DiscountAmount", NULL, r."CreatedAt"
                  FROM "Registrations" r
                  LEFT JOIN "EventDiscountOptions" o ON o."EventId" = r."EventId"
                 WHERE r."DiscountAmount" > 0;
                """);

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "DiscountEnabled",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "DiscountLabel",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "DiscountPerCategory",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "EventParticipantCategories");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "Events",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DiscountEnabled",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DiscountLabel",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DiscountPerCategory",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "EventParticipantCategories",
                type: "numeric",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "Events" e
                   SET "DiscountEnabled" = true, "DiscountLabel" = NULLIF(o."Label", ''), "DiscountAmount" = o."Amount",
                       "DiscountPerCategory" = o."PerCategory"
                  FROM (SELECT DISTINCT ON ("EventId") * FROM "EventDiscountOptions" ORDER BY "EventId", "SortOrder") o
                 WHERE o."EventId" = e."Id";
                """);

            migrationBuilder.DropTable(
                name: "RegistrationDiscounts");

            migrationBuilder.DropTable(
                name: "EventDiscountOptions");
        }
    }
}
