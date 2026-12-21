using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GalleryPassword : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PasswordHash",
                table: "Galleries",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PasswordStamp",
                table: "Galleries",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<bool>(
                name: "PrivateImages",
                table: "Galleries",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PasswordHash",
                table: "Galleries");

            migrationBuilder.DropColumn(
                name: "PasswordStamp",
                table: "Galleries");

            migrationBuilder.DropColumn(
                name: "PrivateImages",
                table: "Galleries");
        }
    }
}
