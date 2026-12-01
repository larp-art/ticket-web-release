using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LegalSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ImprintPageId",
                table: "SiteSettings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PrivacyPageId",
                table: "SiteSettings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecurityContact",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TermsPageId",
                table: "SiteSettings",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ImprintPageId",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "PrivacyPageId",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "SecurityContact",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "TermsPageId",
                table: "SiteSettings");
        }
    }
}
