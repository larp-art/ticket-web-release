using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocationHubPull : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ShareAllowPull",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "ShareAllowPush",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "SharePushApiKey",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "ShareSourceUrl",
                table: "SiteSettings");

            migrationBuilder.AddColumn<DateTime>(
                name: "PulledAt",
                table: "Locations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PulledFromHubId",
                table: "Locations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PulledRecordId",
                table: "Locations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PulledRecordUri",
                table: "Locations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PulledRevision",
                table: "Locations",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PulledSnapshotJson",
                table: "Locations",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PulledAt",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "PulledFromHubId",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "PulledRecordId",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "PulledRecordUri",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "PulledRevision",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "PulledSnapshotJson",
                table: "Locations");

            migrationBuilder.AddColumn<bool>(
                name: "ShareAllowPull",
                table: "SiteSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ShareAllowPush",
                table: "SiteSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SharePushApiKey",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShareSourceUrl",
                table: "SiteSettings",
                type: "text",
                nullable: false,
                defaultValue: "");
        }
    }
}
