using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(LarpArt.Infrastructure.Data.AppDbContext))]
    [Migration("20260628180000_RemoveEventSocialFields")]
    public partial class RemoveEventSocialFields : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ContactEmail", table: "Events");
            migrationBuilder.DropColumn(name: "DiscordUrl", table: "Events");
            migrationBuilder.DropColumn(name: "InstagramHandle", table: "Events");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "ContactEmail", table: "Events", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "DiscordUrl", table: "Events", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "InstagramHandle", table: "Events", type: "text", nullable: true);
        }
    }
}
