using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260628270000_AddRegistrationCryptAndTransfer")]
    public partial class AddRegistrationCryptAndTransfer : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CryptCode",
                table: "Registrations",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TransferNote",
                table: "Registrations",
                type: "text",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "CryptCode", table: "Registrations");
            migrationBuilder.DropColumn(name: "TransferNote", table: "Registrations");
        }
    }
}
