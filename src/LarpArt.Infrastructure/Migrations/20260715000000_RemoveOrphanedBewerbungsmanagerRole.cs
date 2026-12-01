using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260715000000_RemoveOrphanedBewerbungsmanagerRole")]
    public partial class RemoveOrphanedBewerbungsmanagerRole : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // "Bewerbungsmanager" wurde nie als Identity-Rolle angelegt (siehe Program.cs
            // SeedRolesAsync) und konnte daher nie einem Benutzer zugewiesen werden — toter Datensatz.
            migrationBuilder.Sql(@"DELETE FROM ""RoleConfigs"" WHERE ""RoleName"" = 'Bewerbungsmanager';");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000003', 'Bewerbungsmanager', 'Bewerbungsmanagement', true, true, false, true, false, false, false);");
        }
    }
}
