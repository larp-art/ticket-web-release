using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260701140000_AddDistributionRoomCoordinates")]
    public partial class AddDistributionRoomCoordinates : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "X",
                table: "DistributionRooms",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Y",
                table: "DistributionRooms",
                type: "double precision",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "X", table: "DistributionRooms");
            migrationBuilder.DropColumn(name: "Y", table: "DistributionRooms");
        }
    }
}
