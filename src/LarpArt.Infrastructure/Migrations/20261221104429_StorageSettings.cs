using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StorageSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StorageAccessKeyEncrypted",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StorageAccountId",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StorageEndpoint",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "StorageForcePathStyle",
                table: "SiteSettings",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StorageProvider",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StoragePublicBaseUrl",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StorageRegion",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StorageSecretKeyEncrypted",
                table: "SiteSettings",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StorageAccessKeyEncrypted",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StorageAccountId",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StorageEndpoint",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StorageForcePathStyle",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StorageProvider",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StoragePublicBaseUrl",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StorageRegion",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "StorageSecretKeyEncrypted",
                table: "SiteSettings");
        }
    }
}
