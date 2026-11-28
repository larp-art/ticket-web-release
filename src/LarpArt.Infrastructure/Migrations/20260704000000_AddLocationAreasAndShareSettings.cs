using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260704000000_AddLocationAreasAndShareSettings")]
    public partial class AddLocationAreasAndShareSettings : Migration
    {
        protected override void Up(MigrationBuilder m)
        {
            m.CreateTable("LocationAreas", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                LocationId = t.Column<Guid>(nullable: false),
                Name = t.Column<string>(nullable: false),
                SortOrder = t.Column<int>(nullable: false, defaultValue: 0),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_LocationAreas", x => x.Id);
                t.ForeignKey("FK_LocationAreas_Locations", x => x.LocationId,
                    "Locations", "Id", onDelete: ReferentialAction.Cascade);
            });

            m.CreateTable("LocationRooms", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                LocationAreaId = t.Column<Guid>(nullable: false),
                Name = t.Column<string>(nullable: false),
                Capacity = t.Column<int>(nullable: false, defaultValue: 2),
                Notes = t.Column<string>(nullable: true),
                SortOrder = t.Column<int>(nullable: false, defaultValue: 0),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_LocationRooms", x => x.Id);
                t.ForeignKey("FK_LocationRooms_LocationAreas", x => x.LocationAreaId,
                    "LocationAreas", "Id", onDelete: ReferentialAction.Cascade);
            });

            m.AddColumn<Guid>("SourceAreaId", "DistributionPositions", nullable: true);
            m.AddColumn<Guid>("SourceRoomId", "DistributionRooms", nullable: true);

            m.AddColumn<string>("ShareSourceUrl", "SiteSettings", nullable: false, defaultValue: "https://master.larp-art.eu");
            m.AddColumn<bool>("ShareAllowPull", "SiteSettings", nullable: false, defaultValue: true);
            m.AddColumn<bool>("ShareAllowPush", "SiteSettings", nullable: false, defaultValue: false);
            m.AddColumn<string>("SharePushAllowedUrl", "SiteSettings", nullable: true);
            m.AddColumn<string>("SharePushApiKey", "SiteSettings", nullable: true);
        }

        protected override void Down(MigrationBuilder m)
        {
            m.DropTable("LocationRooms");
            m.DropTable("LocationAreas");
            m.DropColumn("SourceAreaId", "DistributionPositions");
            m.DropColumn("SourceRoomId", "DistributionRooms");
            m.DropColumn("ShareSourceUrl", "SiteSettings");
            m.DropColumn("ShareAllowPull", "SiteSettings");
            m.DropColumn("ShareAllowPush", "SiteSettings");
            m.DropColumn("SharePushAllowedUrl", "SiteSettings");
            m.DropColumn("SharePushApiKey", "SiteSettings");
        }
    }
}
