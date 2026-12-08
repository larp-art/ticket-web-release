using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(LarpArt.Infrastructure.Data.AppDbContext))]
    [Migration("20260628120000_AddSiteSettings")]
    public partial class AddSiteSettings : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SiteSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SocialLinksJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_SiteSettings", x => x.Id));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "SiteSettings");
        }
    }
}
