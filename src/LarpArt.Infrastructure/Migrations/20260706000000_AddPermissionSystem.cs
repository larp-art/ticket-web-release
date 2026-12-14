using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260706000000_AddPermissionSystem")]
    public partial class AddPermissionSystem : Migration
    {
        protected override void Up(MigrationBuilder m)
        {
            m.CreateTable("RoleConfigs", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                RoleName = t.Column<string>(nullable: false),
                Description = t.Column<string>(nullable: true),
                IsBuiltIn = t.Column<bool>(nullable: false, defaultValue: false),
                CanViewAll = t.Column<bool>(nullable: false, defaultValue: false),
                CanManageAllRegistrations = t.Column<bool>(nullable: false, defaultValue: false),
                CanManageAllApplications = t.Column<bool>(nullable: false, defaultValue: false),
                CanManageAllPayments = t.Column<bool>(nullable: false, defaultValue: false),
                CanManageDistribution = t.Column<bool>(nullable: false, defaultValue: false),
                CanEditLocations = t.Column<bool>(nullable: false, defaultValue: false),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_RoleConfigs", x => x.Id);
            });

            m.CreateTable("TicketTypePermissions", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                CategoryId = t.Column<Guid>(nullable: false),
                RoleName = t.Column<string>(nullable: false),
                CanView = t.Column<bool>(nullable: false, defaultValue: false),
                CanConfirm = t.Column<bool>(nullable: false, defaultValue: false),
                CanManageApplications = t.Column<bool>(nullable: false, defaultValue: false),
                CanMarkPaid = t.Column<bool>(nullable: false, defaultValue: false),
                CanCancel = t.Column<bool>(nullable: false, defaultValue: false),
                CanDoAll = t.Column<bool>(nullable: false, defaultValue: false),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_TicketTypePermissions", x => x.Id);
            });

            m.CreateIndex("IX_TicketTypePermissions_CategoryId_RoleName", "TicketTypePermissions",
                new[] { "CategoryId", "RoleName" }, unique: true);

            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000001', 'Admin', 'Vollzugriff', true, true, true, true, true, true, true);");
            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000002', 'Kassenwart', 'Kassenverwaltung', true, true, false, false, true, false, false);");
            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000003', 'Bewerbungsmanager', 'Bewerbungsmanagement', true, true, false, true, false, false, false);");
            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000004', 'Registrar', NULL, true, true, true, true, false, false, false);");
            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000005', 'Accountant', NULL, true, true, false, false, true, false, false);");
            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000006', 'Editor', NULL, true, true, false, false, false, false, true);");
            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000007', 'EventManager', NULL, true, true, false, false, false, true, true);");
            m.Sql(@"INSERT INTO ""RoleConfigs"" (""Id"", ""RoleName"", ""Description"", ""IsBuiltIn"", ""CanViewAll"", ""CanManageAllRegistrations"", ""CanManageAllApplications"", ""CanManageAllPayments"", ""CanManageDistribution"", ""CanEditLocations"") VALUES ('10000000-0000-0000-0000-000000000008', 'Observer', NULL, true, true, false, false, false, false, false);");
        }

        protected override void Down(MigrationBuilder m)
        {
            m.DropTable("TicketTypePermissions");
            m.DropTable("RoleConfigs");
        }
    }
}
