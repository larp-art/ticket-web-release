using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAutoLogoffSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AutoLogoffAbsoluteMinutes",
                table: "SiteSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "AutoLogoffInactivityMinutes",
                table: "SiteSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "AutoLogoffWarningSeconds",
                table: "SiteSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // AddColumn setzt nur den SQL-Spalten-Default (0) für bereits vorhandene Zeilen —
            // die C#-Property-Initializer (60/480/60) greifen nur für künftig neu angelegte
            // SiteSettings-Zeilen. Damit bestehende Installationen dieselben sinnvollen
            // Startwerte bekommen wie eine frische Installation, hier explizit nachziehen.
            migrationBuilder.Sql(
                "UPDATE \"SiteSettings\" SET \"AutoLogoffInactivityMinutes\" = 60, \"AutoLogoffAbsoluteMinutes\" = 480, \"AutoLogoffWarningSeconds\" = 60;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AutoLogoffAbsoluteMinutes",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "AutoLogoffInactivityMinutes",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "AutoLogoffWarningSeconds",
                table: "SiteSettings");
        }
    }
}
