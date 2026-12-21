using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocationHubs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "DefaultLocationHubSeeded",
                table: "SiteSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HubPushDisabled",
                table: "Locations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                table: "Locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                table: "Locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Locations",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<bool>(
                name: "AiGenerated",
                table: "LocationDocuments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Author",
                table: "LocationDocuments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "License",
                table: "LocationDocuments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FloorPlanAiGenerated",
                table: "LocationAreas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "FloorPlanAuthor",
                table: "LocationAreas",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FloorPlanLicense",
                table: "LocationAreas",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LocationHubs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    BaseUrl = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    AutoPush = table.Column<bool>(type: "boolean", nullable: false),
                    ApiKeyProtected = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    LastContactAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastCheckAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocationHubs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LocationHubLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    HubId = table.Column<Guid>(type: "uuid", nullable: false),
                    Dirty = table.Column<bool>(type: "boolean", nullable: false),
                    Withdraw = table.Column<bool>(type: "boolean", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PushedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PayloadHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    HubRecordId = table.Column<Guid>(type: "uuid", nullable: true),
                    HubVersion = table.Column<int>(type: "integer", nullable: true),
                    HubUri = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    HubStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocationHubLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocationHubLinks_LocationHubs_HubId",
                        column: x => x.HubId,
                        principalTable: "LocationHubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LocationHubLinks_HubId_Dirty",
                table: "LocationHubLinks",
                columns: new[] { "HubId", "Dirty" });

            migrationBuilder.CreateIndex(
                name: "IX_LocationHubLinks_LocationId_HubId",
                table: "LocationHubLinks",
                columns: new[] { "LocationId", "HubId" },
                unique: true);

            // Stand bestehender Locations: Anlagezeitpunkt; Koordinaten aus dem eingebetteten Google-Maps-Link (!2d<lng>!3d<lat>)
            migrationBuilder.Sql("""UPDATE "Locations" SET "UpdatedAt" = "CreatedAt";""");
            migrationBuilder.Sql("""
                UPDATE "Locations" SET
                    "Latitude" = CAST(substring("GoogleMapsUrl" from '!3d(-?[0-9]{1,2}\.[0-9]+)') AS double precision),
                    "Longitude" = CAST(substring("GoogleMapsUrl" from '!2d(-?[0-9]{1,3}\.[0-9]+)') AS double precision)
                WHERE "GoogleMapsUrl" ~ '!2d-?[0-9]{1,3}\.[0-9]+!3d-?[0-9]{1,2}\.[0-9]+';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LocationHubLinks");

            migrationBuilder.DropTable(
                name: "LocationHubs");

            migrationBuilder.DropColumn(
                name: "DefaultLocationHubSeeded",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "HubPushDisabled",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "AiGenerated",
                table: "LocationDocuments");

            migrationBuilder.DropColumn(
                name: "Author",
                table: "LocationDocuments");

            migrationBuilder.DropColumn(
                name: "License",
                table: "LocationDocuments");

            migrationBuilder.DropColumn(
                name: "FloorPlanAiGenerated",
                table: "LocationAreas");

            migrationBuilder.DropColumn(
                name: "FloorPlanAuthor",
                table: "LocationAreas");

            migrationBuilder.DropColumn(
                name: "FloorPlanLicense",
                table: "LocationAreas");
        }
    }
}
