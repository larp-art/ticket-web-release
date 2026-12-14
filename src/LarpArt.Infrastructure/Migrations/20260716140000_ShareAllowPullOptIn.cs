using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260716140000_ShareAllowPullOptIn")]
    public partial class ShareAllowPullOptIn : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Location-Sharing (Pull) war bisher Opt-out (Default true, öffentlich erreichbar
            // unter GET /api/locations/share). Ab jetzt Opt-in: Spaltendefault auf false für
            // künftige Installationen, und bestehende Zeile(n) werden ebenfalls auf false gesetzt,
            // damit die Umstellung sofort mit dem Deploy wirksam wird statt nur für Neuanlagen.
            migrationBuilder.AlterColumn<bool>(
                name: "ShareAllowPull",
                table: "SiteSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false,
                oldClrType: typeof(bool),
                oldType: "boolean",
                oldDefaultValue: true);

            migrationBuilder.Sql(@"UPDATE ""SiteSettings"" SET ""ShareAllowPull"" = false;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<bool>(
                name: "ShareAllowPull",
                table: "SiteSettings",
                type: "boolean",
                nullable: false,
                defaultValue: true,
                oldClrType: typeof(bool),
                oldType: "boolean",
                oldDefaultValue: false);
        }
    }
}
