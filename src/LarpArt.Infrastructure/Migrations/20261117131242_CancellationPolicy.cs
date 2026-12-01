using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CancellationPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancellationPolicyJson",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            // Bisherige Widerrufs- und Stornofrist in die Storno-Staffel übernehmen: Widerrufsfrist → Stufe "kostenfrei",
            // Stornofrist → Stufe "gegen Gebühr" mit 0 % (Storno ohne Gebühr, wie bisher). "seit Bestätigung/Zahlung"
            // gibt es nicht mehr und wird zu "nach Kauf".
            migrationBuilder.Sql("""
                UPDATE "SiteSettings" SET "CancellationPolicyJson" = json_build_object(
                    'free', json_build_object(
                        'enabled', "WithdrawalPeriodRule" IS NOT NULL,
                        'afterPurchase', CASE WHEN "WithdrawalPeriodRule" LIKE 'DaysSince%'
                            THEN json_build_object('value', "WithdrawalPeriodValue", 'unit', 'Days') END,
                        'beforeEvent', CASE "WithdrawalPeriodRule"
                            WHEN 'WeeksBeforeEvent' THEN json_build_object('value', "WithdrawalPeriodValue", 'unit', 'Weeks')
                            WHEN 'MonthsBeforeEvent' THEN json_build_object('value', "WithdrawalPeriodValue", 'unit', 'Months') END),
                    'fee', json_build_object(
                        'enabled', true,
                        'afterPurchase', CASE WHEN "SelfCancelPeriodRule" LIKE 'DaysSince%'
                            THEN json_build_object('value', "SelfCancelPeriodValue", 'unit', 'Days') END,
                        'beforeEvent', CASE "SelfCancelPeriodRule"
                            WHEN 'WeeksBeforeEvent' THEN json_build_object('value', "SelfCancelPeriodValue", 'unit', 'Weeks')
                            WHEN 'MonthsBeforeEvent' THEN json_build_object('value', "SelfCancelPeriodValue", 'unit', 'Months') END),
                    'transfer', json_build_object('enabled', false),
                    'feeType', 'Percent',
                    'feeValue', 0,
                    'shortNoticeGrace', false)::text
                WHERE "WithdrawalPeriodRule" IS NOT NULL OR "SelfCancelPeriodRule" IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "SelfCancelPeriodRule",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "SelfCancelPeriodValue",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "WithdrawalPeriodRule",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "WithdrawalPeriodValue",
                table: "SiteSettings");

            migrationBuilder.AddColumn<decimal>(
                name: "CancellationFee",
                table: "Registrations",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancellationPolicyJson",
                table: "Events",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CancellationFee",
                table: "Registrations");

            migrationBuilder.DropColumn(
                name: "CancellationPolicyJson",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "CancellationPolicyJson",
                table: "SiteSettings");

            migrationBuilder.AddColumn<string>(
                name: "WithdrawalPeriodRule",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SelfCancelPeriodRule",
                table: "SiteSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SelfCancelPeriodValue",
                table: "SiteSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WithdrawalPeriodValue",
                table: "SiteSettings",
                type: "integer",
                nullable: true);
        }
    }
}
