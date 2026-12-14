using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(LarpArt.Infrastructure.Data.AppDbContext))]
    [Migration("20260628200000_AddGoogleAnalyticsId")]
    public partial class AddGoogleAnalyticsId : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GoogleAnalyticsId",
                table: "SiteSettings",
                type: "text",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "GoogleAnalyticsId", table: "SiteSettings");
        }
    }
}
