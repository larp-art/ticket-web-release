using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationAdmission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAdmitted",
                table: "CharacterApplications",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Bisher war eine Zusage zugleich die Zulassung, der Charaktertyp steht schon an der Anmeldung. Hat eine Anmeldung
            // ausnahmsweise mehrere angenommene Bewerbungen, bleibt die Zulassung offen und die Orga entscheidet.
            migrationBuilder.Sql("""
                UPDATE "CharacterApplications" a SET "IsAdmitted" = true
                WHERE a."Status" = 'Accepted' AND a."RegistrationId" IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM "CharacterApplications" b
                                  WHERE b."RegistrationId" = a."RegistrationId" AND b."Id" <> a."Id" AND b."Status" = 'Accepted');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_CharacterApplications_Admitted",
                table: "CharacterApplications",
                column: "RegistrationId",
                unique: true,
                filter: "\"IsAdmitted\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CharacterApplications_Admitted",
                table: "CharacterApplications",
                sql: "NOT \"IsAdmitted\" OR \"Status\" = 'Accepted'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CharacterApplications_Admitted",
                table: "CharacterApplications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CharacterApplications_Admitted",
                table: "CharacterApplications");

            migrationBuilder.DropColumn(
                name: "IsAdmitted",
                table: "CharacterApplications");
        }
    }
}
