using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260717120000_AddOnSitePaymentSurcharge")]
    public partial class AddOnSitePaymentSurcharge : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasOnSitePaymentSurcharge",
                table: "EventParticipantCategories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "OnSitePaymentSurchargeAmount",
                table: "EventParticipantCategories",
                type: "numeric",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "HasOnSitePaymentSurcharge", table: "EventParticipantCategories");
            migrationBuilder.DropColumn(name: "OnSitePaymentSurchargeAmount", table: "EventParticipantCategories");
        }
    }
}
