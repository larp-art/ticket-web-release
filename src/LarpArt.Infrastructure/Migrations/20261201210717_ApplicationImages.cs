using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxApplicationImages",
                table: "SiteSettings",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<List<string>>(
                name: "ImageUrls",
                table: "CharacterApplications",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            // Erst die Bilder der drei festen Felder in derselben Reihenfolge übernehmen, dann die Felder löschen
            migrationBuilder.Sql("""
                UPDATE "CharacterApplications"
                SET "ImageUrls" = array_remove(array_remove(ARRAY["Image1Url", "Image2Url", "Image3Url"], NULL), '');
                """);

            migrationBuilder.DropColumn(name: "Image1Url", table: "CharacterApplications");
            migrationBuilder.DropColumn(name: "Image2Url", table: "CharacterApplications");
            migrationBuilder.DropColumn(name: "Image3Url", table: "CharacterApplications");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "Image1Url", table: "CharacterApplications", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "Image2Url", table: "CharacterApplications", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "Image3Url", table: "CharacterApplications", type: "text", nullable: true);

            // Das alte Format hat nur drei Plätze, weitere Bilder gehen beim Zurückrollen verloren
            migrationBuilder.Sql("""
                UPDATE "CharacterApplications"
                SET "Image1Url" = "ImageUrls"[1], "Image2Url" = "ImageUrls"[2], "Image3Url" = "ImageUrls"[3];
                """);

            migrationBuilder.DropColumn(name: "ImageUrls", table: "CharacterApplications");
            migrationBuilder.DropColumn(name: "MaxApplicationImages", table: "SiteSettings");
        }
    }
}
