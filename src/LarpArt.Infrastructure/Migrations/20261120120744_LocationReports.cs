using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocationReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LocationReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: true),
                    VisitFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    VisitTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "text", nullable: true),
                    Attendance = table.Column<int>(type: "integer", nullable: true),
                    IdealMin = table.Column<int>(type: "integer", nullable: true),
                    IdealMax = table.Column<int>(type: "integer", nullable: true),
                    IdealNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RatingOverall = table.Column<int>(type: "integer", nullable: true),
                    RatingCommunication = table.Column<int>(type: "integer", nullable: true),
                    RatingAccommodation = table.Column<int>(type: "integer", nullable: true),
                    RatingGrounds = table.Column<int>(type: "integer", nullable: true),
                    RatingCatering = table.Column<int>(type: "integer", nullable: true),
                    RatingValue = table.Column<int>(type: "integer", nullable: true),
                    WouldBookAgain = table.Column<bool>(type: "boolean", nullable: true),
                    CommunicationNotes = table.Column<string>(type: "text", nullable: true),
                    Surroundings = table.Column<string>(type: "text", nullable: true),
                    Pros = table.Column<string>(type: "text", nullable: true),
                    Cons = table.Column<string>(type: "text", nullable: true),
                    Tips = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocationReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocationReports_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_LocationReports_Locations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "Locations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LocationReportOptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Price = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Booked = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocationReportOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocationReportOptions_LocationReports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "LocationReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LocationReportOptions_ReportId",
                table: "LocationReportOptions",
                column: "ReportId");

            migrationBuilder.CreateIndex(
                name: "IX_LocationReports_AuthorUserId_VisitFrom",
                table: "LocationReports",
                columns: new[] { "AuthorUserId", "VisitFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_LocationReports_EventId",
                table: "LocationReports",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_LocationReports_LocationId_VisitFrom",
                table: "LocationReports",
                columns: new[] { "LocationId", "VisitFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_LocationReports_VisitFrom",
                table: "LocationReports",
                column: "VisitFrom");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LocationReportOptions");

            migrationBuilder.DropTable(
                name: "LocationReports");
        }
    }
}
