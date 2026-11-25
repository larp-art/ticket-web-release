using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentRecipients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DefaultPaymentRecipientId",
                table: "SiteSettings",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PaymentRecipients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Kontoinhaber = table.Column<string>(type: "text", nullable: false),
                    Iban = table.Column<string>(type: "text", nullable: false),
                    Bic = table.Column<string>(type: "text", nullable: true),
                    Bank = table.Column<string>(type: "text", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentRecipients", x => x.Id);
                });

            // Bestehende Kontodaten aus dem alten, gemeinsamen Zahlungsaufforderungs-Template
            // in einen "Standard"-Zahlungsempfänger überführen und als Default setzen — sonst
            // würde die Zahlungsaufforderungs-Mail auf bestehenden Installationen (die schon
            // eine echte IBAN eingetragen haben) nach diesem Update plötzlich ausbleiben.
            var recipientId = Guid.NewGuid();
            migrationBuilder.Sql($@"
                INSERT INTO ""PaymentRecipients"" (""Id"", ""Name"", ""Kontoinhaber"", ""Iban"", ""Bic"", ""Bank"", ""SortOrder"")
                SELECT '{recipientId}', 'Standard',
                       COALESCE(""PaymentRequestTemplateJson""::jsonb->>'kontoinhaber', ''),
                       ""PaymentRequestTemplateJson""::jsonb->>'iban',
                       ""PaymentRequestTemplateJson""::jsonb->>'bic',
                       ""PaymentRequestTemplateJson""::jsonb->>'bank',
                       0
                FROM ""SiteSettings""
                WHERE ""PaymentRequestTemplateJson"" IS NOT NULL
                  AND (""PaymentRequestTemplateJson""::jsonb->>'iban') IS NOT NULL
                  AND (""PaymentRequestTemplateJson""::jsonb->>'iban') != ''
                LIMIT 1;

                UPDATE ""SiteSettings""
                SET ""DefaultPaymentRecipientId"" = '{recipientId}'
                WHERE ""PaymentRequestTemplateJson"" IS NOT NULL
                  AND (""PaymentRequestTemplateJson""::jsonb->>'iban') IS NOT NULL
                  AND (""PaymentRequestTemplateJson""::jsonb->>'iban') != '';

                UPDATE ""SiteSettings""
                SET ""PaymentRequestTemplateJson"" = (""PaymentRequestTemplateJson""::jsonb - 'kontoinhaber' - 'iban' - 'bic' - 'bank')::text
                WHERE ""PaymentRequestTemplateJson"" IS NOT NULL;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentRecipients");

            migrationBuilder.DropColumn(
                name: "DefaultPaymentRecipientId",
                table: "SiteSettings");
        }
    }
}
