using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260629210000_AddApplicationReviewAndConfig")]
    public partial class AddApplicationReviewAndConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "CharacterApplications",
                type: "text",
                nullable: false,
                defaultValue: "Pending");

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "CharacterApplications",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApplicationExemptTypesJson",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CharacterTypesJson",
                table: "Events",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Status", table: "CharacterApplications");
            migrationBuilder.DropColumn(name: "ReviewNote", table: "CharacterApplications");
            migrationBuilder.DropColumn(name: "ApplicationExemptTypesJson", table: "SiteSettings");
            migrationBuilder.DropColumn(name: "CharacterTypesJson", table: "Events");
        }
    }
}
