using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DashboardLayout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DashboardLayoutJson",
                table: "SiteSettings",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DashboardLayoutJson",
                table: "SiteSettings");
        }
    }
}
