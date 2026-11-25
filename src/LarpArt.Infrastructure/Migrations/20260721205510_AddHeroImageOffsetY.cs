using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHeroImageOffsetY : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Diese Migration wurde ursprünglich gegen einen veralteten Modell-Snapshot
            // generiert und enthielt dadurch ~50 Schema-Änderungen, die über die älteren
            // Einzelmigrationen (AddLogoUrls, AddCharacterApplications, AddGalleries, ...)
            // bereits angewendet waren. Auf Produktion (die diese Migration als einzige
            // noch nicht kannte) führte das zu "already exists"-Fehlern beim Deploy.
            // Verifiziert per direktem Abgleich mit dem Produktionsschema (2026-07-23):
            // Nur die beiden folgenden Schritte sind tatsächlich neu.
            migrationBuilder.DropIndex(
                name: "IX_InvitationTokens_Token",
                table: "InvitationTokens");

            migrationBuilder.AddColumn<int>(
                name: "HeroImageOffsetY",
                table: "Pages",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HeroImageOffsetY",
                table: "Pages");

            migrationBuilder.CreateIndex(
                name: "IX_InvitationTokens_Token",
                table: "InvitationTokens",
                column: "Token",
                unique: true);
        }
    }
}
