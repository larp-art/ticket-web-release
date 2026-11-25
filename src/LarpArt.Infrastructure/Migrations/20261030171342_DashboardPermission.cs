using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DashboardPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanSeeDashboard",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Die eingebauten Admin-Rollen behalten das Dashboard (fehlende Zeilen legt der Start an); CheckIn landet weiter im Check-In
            migrationBuilder.Sql("""UPDATE "RoleConfigs" SET "CanSeeDashboard" = true WHERE "RoleName" IN ('Editor', 'Registrar', 'Observer', 'Kassenwart', 'EventManager', 'Ticketverwaltung');""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CanSeeDashboard",
                table: "RoleConfigs");
        }
    }
}
