using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PaymentDeadlineOptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentDeadlineMode",
                table: "Events",
                type: "text",
                nullable: false,
                defaultValue: "Days");

            migrationBuilder.AddColumn<int>(
                name: "PaymentDeadlineDays",
                table: "Events",
                type: "integer",
                nullable: true);

            migrationBuilder.RenameColumn(
                name: "LastPaymentDate",
                table: "Events",
                newName: "PaymentDeadlineDate");

            // Bisherige Obergrenze "Tage + letzter Termin" entspricht der Option "Beides"
            migrationBuilder.Sql("""UPDATE "Events" SET "PaymentDeadlineMode" = 'Both' WHERE "PaymentDeadlineDate" IS NOT NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "PaymentDeadlineDate",
                table: "Events",
                newName: "LastPaymentDate");

            migrationBuilder.DropColumn(
                name: "PaymentDeadlineDays",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PaymentDeadlineMode",
                table: "Events");
        }
    }
}
