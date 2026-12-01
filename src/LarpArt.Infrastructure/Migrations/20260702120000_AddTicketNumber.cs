using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260702120000_AddTicketNumber")]
    public partial class AddTicketNumber : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TicketNumber",
                table: "Registrations",
                type: "integer",
                nullable: true);

            // Bestehende Anmeldungen: fortlaufende Nummern pro Veranstaltung nach Eingangsdatum
            migrationBuilder.Sql(@"
                WITH numbered AS (
                    SELECT ""Id"",
                           ROW_NUMBER() OVER (PARTITION BY ""EventId"" ORDER BY ""CreatedAt"") AS rn
                    FROM ""Registrations""
                )
                UPDATE ""Registrations""
                SET ""TicketNumber"" = numbered.rn
                FROM numbered
                WHERE ""Registrations"".""Id"" = numbered.""Id"";
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "TicketNumber", table: "Registrations");
        }
    }
}
