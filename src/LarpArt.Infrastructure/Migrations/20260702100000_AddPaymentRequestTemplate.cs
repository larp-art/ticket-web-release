using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260702100000_AddPaymentRequestTemplate")]
    public partial class AddPaymentRequestTemplate : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentRequestTemplateJson",
                table: "SiteSettings",
                type: "text",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PaymentRequestTemplateJson", table: "SiteSettings");
        }
    }
}
