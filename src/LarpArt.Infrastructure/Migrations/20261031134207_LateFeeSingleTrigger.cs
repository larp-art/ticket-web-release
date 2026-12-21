using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LateFeeSingleTrigger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(name: "LateFeeEnabled", table: "Events", type: "boolean", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<string>(name: "LateFeeTrigger", table: "Events", type: "text", nullable: false, defaultValue: "AfterDue");
            migrationBuilder.AddColumn<decimal>(name: "LateFeeAmount", table: "Events", type: "numeric", nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "LateFeeAmount", table: "EventParticipantCategories", type: "numeric", nullable: true);

            // Bisher drei Stufen mit je einem Betrag: Die früheste belegte Stufe wird zum Auslöser, ihr Betrag zum Zuschlag.
            migrationBuilder.Sql("""
                UPDATE "EventParticipantCategories" SET "LateFeeAmount" = COALESCE("LateFeeAfterDue", "LateFeeAfterDeadline", "LateFeeAtEventStart");
                UPDATE "Events" e SET
                    "LateFeeAmount" = COALESCE(e."LateFeeAfterDue", e."LateFeeAfterDeadline", e."LateFeeAtEventStart"),
                    "LateFeeTrigger" = CASE
                        WHEN e."LateFeePerCategory" THEN CASE
                            WHEN EXISTS (SELECT 1 FROM "EventParticipantCategories" c WHERE c."EventId" = e."Id" AND c."LateFeeAfterDue" IS NOT NULL) THEN 'AfterDue'
                            WHEN EXISTS (SELECT 1 FROM "EventParticipantCategories" c WHERE c."EventId" = e."Id" AND c."LateFeeAfterDeadline" IS NOT NULL) THEN 'AfterDeadline'
                            WHEN EXISTS (SELECT 1 FROM "EventParticipantCategories" c WHERE c."EventId" = e."Id" AND c."LateFeeAtEventStart" IS NOT NULL) THEN 'AtEventStart'
                            ELSE 'AfterDue' END
                        WHEN e."LateFeeAfterDue" IS NOT NULL THEN 'AfterDue'
                        WHEN e."LateFeeAfterDeadline" IS NOT NULL THEN 'AfterDeadline'
                        WHEN e."LateFeeAtEventStart" IS NOT NULL THEN 'AtEventStart'
                        ELSE 'AfterDue' END,
                    "LateFeeEnabled" = CASE
                        WHEN e."LateFeePerCategory" THEN EXISTS (SELECT 1 FROM "EventParticipantCategories" c WHERE c."EventId" = e."Id" AND c."LateFeeAmount" IS NOT NULL)
                        ELSE COALESCE(e."LateFeeAfterDue", e."LateFeeAfterDeadline", e."LateFeeAtEventStart") IS NOT NULL END;
                """);

            migrationBuilder.DropColumn(name: "LateFeeAfterDue", table: "Events");
            migrationBuilder.DropColumn(name: "LateFeeAfterDeadline", table: "Events");
            migrationBuilder.DropColumn(name: "LateFeeAtEventStart", table: "Events");
            migrationBuilder.DropColumn(name: "LateFeeAfterDue", table: "EventParticipantCategories");
            migrationBuilder.DropColumn(name: "LateFeeAfterDeadline", table: "EventParticipantCategories");
            migrationBuilder.DropColumn(name: "LateFeeAtEventStart", table: "EventParticipantCategories");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "Events", "EventParticipantCategories" })
            {
                migrationBuilder.AddColumn<decimal>(name: "LateFeeAfterDue", table: table, type: "numeric", nullable: true);
                migrationBuilder.AddColumn<decimal>(name: "LateFeeAfterDeadline", table: table, type: "numeric", nullable: true);
                migrationBuilder.AddColumn<decimal>(name: "LateFeeAtEventStart", table: table, type: "numeric", nullable: true);
            }

            migrationBuilder.Sql("""
                UPDATE "Events" SET
                    "LateFeeAfterDue" = CASE WHEN "LateFeeEnabled" AND "LateFeeTrigger" = 'AfterDue' THEN "LateFeeAmount" END,
                    "LateFeeAfterDeadline" = CASE WHEN "LateFeeEnabled" AND "LateFeeTrigger" = 'AfterDeadline' THEN "LateFeeAmount" END,
                    "LateFeeAtEventStart" = CASE WHEN "LateFeeEnabled" AND "LateFeeTrigger" = 'AtEventStart' THEN "LateFeeAmount" END;
                UPDATE "EventParticipantCategories" c SET
                    "LateFeeAfterDue" = CASE WHEN e."LateFeeEnabled" AND e."LateFeeTrigger" = 'AfterDue' THEN c."LateFeeAmount" END,
                    "LateFeeAfterDeadline" = CASE WHEN e."LateFeeEnabled" AND e."LateFeeTrigger" = 'AfterDeadline' THEN c."LateFeeAmount" END,
                    "LateFeeAtEventStart" = CASE WHEN e."LateFeeEnabled" AND e."LateFeeTrigger" = 'AtEventStart' THEN c."LateFeeAmount" END
                FROM "Events" e WHERE e."Id" = c."EventId";
                """);

            migrationBuilder.DropColumn(name: "LateFeeEnabled", table: "Events");
            migrationBuilder.DropColumn(name: "LateFeeTrigger", table: "Events");
            migrationBuilder.DropColumn(name: "LateFeeAmount", table: "Events");
            migrationBuilder.DropColumn(name: "LateFeeAmount", table: "EventParticipantCategories");
        }
    }
}
