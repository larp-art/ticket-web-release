using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260716130000_RemoveAccountantRole")]
    public partial class RemoveAccountantRole : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // "Accountant" wird durch "Kassenwart" ersetzt (identische RoleConfig-Rechte:
            // CanViewAll + CanManageAllPayments). Nutzer mit Accountant bekommen Kassenwart,
            // damit niemand durch die Migration Zugriff verliert.
            migrationBuilder.Sql(@"
                DO $$
                DECLARE
                    accountant_role_id uuid;
                    kassenwart_role_id uuid;
                BEGIN
                    SELECT ""Id"" INTO accountant_role_id FROM ""AspNetRoles"" WHERE ""Name"" = 'Accountant';
                    SELECT ""Id"" INTO kassenwart_role_id FROM ""AspNetRoles"" WHERE ""Name"" = 'Kassenwart';

                    IF accountant_role_id IS NOT NULL AND kassenwart_role_id IS NOT NULL THEN
                        INSERT INTO ""AspNetUserRoles"" (""UserId"", ""RoleId"")
                        SELECT ur.""UserId"", kassenwart_role_id
                        FROM ""AspNetUserRoles"" ur
                        WHERE ur.""RoleId"" = accountant_role_id
                          AND NOT EXISTS (
                              SELECT 1 FROM ""AspNetUserRoles"" ur2
                              WHERE ur2.""UserId"" = ur.""UserId"" AND ur2.""RoleId"" = kassenwart_role_id
                          );

                        DELETE FROM ""AspNetUserRoles"" WHERE ""RoleId"" = accountant_role_id;
                    END IF;

                    IF accountant_role_id IS NOT NULL THEN
                        DELETE FROM ""AspNetRoles"" WHERE ""Id"" = accountant_role_id;
                    END IF;
                END $$;
            ");

            // Kategoriespezifische Berechtigungen von Accountant auf Kassenwart übertragen,
            // aber nur wo Kassenwart für diese Kategorie noch keine eigene Zeile hat
            // (UNIQUE-Index auf CategoryId+RoleName verbietet Duplikate).
            migrationBuilder.Sql(@"
                INSERT INTO ""TicketTypePermissions""
                    (""Id"", ""CategoryId"", ""RoleName"", ""CanView"", ""CanConfirm"", ""CanManageApplications"", ""CanMarkPaid"", ""CanCancel"", ""CanDoAll"")
                SELECT gen_random_uuid(), ""CategoryId"", 'Kassenwart', ""CanView"", ""CanConfirm"", ""CanManageApplications"", ""CanMarkPaid"", ""CanCancel"", ""CanDoAll""
                FROM ""TicketTypePermissions""
                WHERE ""RoleName"" = 'Accountant'
                ON CONFLICT (""CategoryId"", ""RoleName"") DO NOTHING;

                DELETE FROM ""TicketTypePermissions"" WHERE ""RoleName"" = 'Accountant';
            ");

            migrationBuilder.Sql(@"DELETE FROM ""RoleConfigs"" WHERE ""RoleName"" = 'Accountant';");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Best-effort: stellt Rolle und RoleConfig-Zeile wieder her. Welche Nutzer die Rolle
            // hatten und die kategoriespezifischen TicketTypePermissions können nicht mehr
            // rekonstruiert werden, da diese Information beim Merge nach Kassenwart verloren geht.
            migrationBuilder.Sql(@"
                INSERT INTO ""AspNetRoles"" (""Id"", ""Name"", ""NormalizedName"", ""ConcurrencyStamp"")
                SELECT gen_random_uuid(), 'Accountant', 'ACCOUNTANT', gen_random_uuid()::text
                WHERE NOT EXISTS (SELECT 1 FROM ""AspNetRoles"" WHERE ""Name"" = 'Accountant');
            ");
            migrationBuilder.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000005', 'Accountant', NULL, true, true, false, false, true, false, false);");
        }
    }
}
