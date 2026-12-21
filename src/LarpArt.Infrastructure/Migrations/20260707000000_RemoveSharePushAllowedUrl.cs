using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20260707000000_RemoveSharePushAllowedUrl")]
public partial class RemoveSharePushAllowedUrl : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SharePushAllowedUrl",
            table: "SiteSettings");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SharePushAllowedUrl",
            table: "SiteSettings",
            type: "text",
            nullable: true);
    }
}
