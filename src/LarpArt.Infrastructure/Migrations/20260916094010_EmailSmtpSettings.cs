using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EmailSmtpSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmailFrom",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailHost",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailPasswordEncrypted",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmailPort",
                table: "SiteSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailUsername",
                table: "SiteSettings",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmailFrom",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "EmailHost",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "EmailPasswordEncrypted",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "EmailPort",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "EmailUsername",
                table: "SiteSettings");
        }
    }
}
