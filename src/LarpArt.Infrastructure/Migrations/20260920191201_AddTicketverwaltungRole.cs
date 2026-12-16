using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketverwaltungRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Die AspNetRoles-Zeile selbst legt SeedRolesAsync (Program.cs) beim nächsten
            // API-Start idempotent an — hier nur die vorbelegten Rechte in RoleConfigs, analog
            // zu den übrigen Built-in-Rollen aus AddPermissionSystem.
            migrationBuilder.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"", ""CanEditEvents"", ""CanEditPaymentRecipients"", ""CanEditPages"") VALUES ('10000000-0000-0000-0000-000000000009', 'Ticketverwaltung', 'Anmeldungen, Bewerbungen und Zahlungen verwalten', true, true, true, true, true, false, false, false, false, false);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"DELETE FROM ""RoleConfigs"" WHERE ""RoleName"" = 'Ticketverwaltung';");
        }
    }
}
