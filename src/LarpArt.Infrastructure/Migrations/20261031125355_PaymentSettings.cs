using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PaymentSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InvalidReason",
                table: "Registrations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "InvalidatedAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeAmount",
                table: "Registrations",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LateFeeAppliedAt",
                table: "Registrations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DiscountPerCategory",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeAfterDeadline",
                table: "Events",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeAfterDue",
                table: "Events",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeAtEventStart",
                table: "Events",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LateFeePerCategory",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "PaymentDeadlineAlwaysShowDate",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "EventParticipantCategories",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeAfterDeadline",
                table: "EventParticipantCategories",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeAfterDue",
                table: "EventParticipantCategories",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LateFeeAtEventStart",
                table: "EventParticipantCategories",
                type: "numeric",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InvalidReason",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "InvalidatedAt",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "LateFeeAmount",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "LateFeeAppliedAt",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "DiscountPerCategory",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "LateFeeAfterDeadline",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "LateFeeAfterDue",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "LateFeeAtEventStart",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "LateFeePerCategory",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PaymentDeadlineAlwaysShowDate",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "EventParticipantCategories");

            migrationBuilder.DropColumn(
                name: "LateFeeAfterDeadline",
                table: "EventParticipantCategories");

            migrationBuilder.DropColumn(
                name: "LateFeeAfterDue",
                table: "EventParticipantCategories");

            migrationBuilder.DropColumn(
                name: "LateFeeAtEventStart",
                table: "EventParticipantCategories");
        }
    }
}
