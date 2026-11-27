using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PaymentPeriodStart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PaymentPeriodStartedAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            // Bestehende Anmeldungen: Die Frist läuft ab der ersten Bestätigungsmail oder Zahlungsaufforderung im Postausgang
            // (ohne Testmails). Gibt es keine, gilt bei bestätigten und (teil)bezahlten wie bisher das Anmeldedatum. Eingegangene
            // und Wartelisten-Anmeldungen ohne solche Mail bekommen keinen Fristbeginn.
            migrationBuilder.Sql("""
                UPDATE "Registrations" r SET "PaymentPeriodStartedAt" = COALESCE(
                    (SELECT MIN(o."CreatedAt") FROM "EmailOutbox" o
                     WHERE o."RegistrationId" = r."Id" AND o."Label" NOT LIKE '[TEST]%'
                       AND (o."EmailType" IN ('PaymentRequest', 'LateFeePaymentRequest')
                            OR (o."EmailType" = 'StatusChange' AND o."Label" LIKE 'Anmeldung bestätigt%'))),
                    CASE WHEN r."Status" IN ('Confirmed', 'PartialPayment', 'Paid') THEN r."CreatedAt" END);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PaymentPeriodStartedAt",
                table: "Registrations");
        }
    }
}
