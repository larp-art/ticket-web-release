using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260708000000_AddTicketTypeFilterToInfomailParts")]
    public partial class AddTicketTypeFilterToInfomailParts : Migration
    {
        protected override void Up(MigrationBuilder m)
        {
            m.AddColumn<string>(
                name: "TicketTypeFilter",
                table: "InfomailTemplateParts",
                nullable: true);
        }

        protected override void Down(MigrationBuilder m)
        {
            m.DropColumn(name: "TicketTypeFilter", table: "InfomailTemplateParts");
        }
    }
}
