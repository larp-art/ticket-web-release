using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccessCodePermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanSeeAccessCode",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Bisher sahen Admin und EventManager den Zugangscode — EventManager behält das Recht (fehlende Zeile legt der Start an)
            migrationBuilder.Sql("""UPDATE "RoleConfigs" SET "CanSeeAccessCode" = true WHERE "RoleName" = 'EventManager';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CanSeeAccessCode",
                table: "RoleConfigs");
        }
    }
}
