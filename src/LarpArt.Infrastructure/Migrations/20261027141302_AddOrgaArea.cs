using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrgaArea : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanAccessOrga",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanManageOrgaFinance",
                table: "RoleConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "OrgaAreas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Color = table.Column<string>(type: "text", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaAreas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrgaUserPrefs",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrefsJson = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaUserPrefs", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "OrgaAreaEvents",
                columns: table => new
                {
                    AreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaAreaEvents", x => new { x.AreaId, x.EventId });
                    table.ForeignKey(
                        name: "FK_OrgaAreaEvents_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrgaAreaEvents_OrgaAreas_AreaId",
                        column: x => x.AreaId,
                        principalTable: "OrgaAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrgaCharacters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Role = table.Column<string>(type: "text", nullable: true),
                    CharacterType = table.Column<string>(type: "text", nullable: false),
                    SummaryHtml = table.Column<string>(type: "text", nullable: true),
                    PortraitStoredName = table.Column<string>(type: "text", nullable: true),
                    PortraitContentType = table.Column<string>(type: "text", nullable: true),
                    PlayerName = table.Column<string>(type: "text", nullable: true),
                    PlayerEmail = table.Column<string>(type: "text", nullable: true),
                    PlayerPhone = table.Column<string>(type: "text", nullable: true),
                    PlayerNotes = table.Column<string>(type: "text", nullable: true),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaCharacters", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrgaCharacters_OrgaAreas_AreaId",
                        column: x => x.AreaId,
                        principalTable: "OrgaAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrgaFinanceCategories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    PlannedAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaFinanceCategories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrgaFinanceCategories_OrgaAreas_AreaId",
                        column: x => x.AreaId,
                        principalTable: "OrgaAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrgaItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "text", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Url = table.Column<string>(type: "text", nullable: true),
                    PlannerBoardId = table.Column<Guid>(type: "uuid", nullable: true),
                    FileName = table.Column<string>(type: "text", nullable: true),
                    StoredName = table.Column<string>(type: "text", nullable: true),
                    ContentType = table.Column<string>(type: "text", nullable: true),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    TextHtml = table.Column<string>(type: "text", nullable: true),
                    DiagramXml = table.Column<string>(type: "text", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrgaItems_OrgaAreas_AreaId",
                        column: x => x.AreaId,
                        principalTable: "OrgaAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrgaRelations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FromCharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    ToCharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Label = table.Column<string>(type: "text", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Mutual = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaRelations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrgaRelations_OrgaCharacters_FromCharacterId",
                        column: x => x.FromCharacterId,
                        principalTable: "OrgaCharacters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrgaRelations_OrgaCharacters_ToCharacterId",
                        column: x => x.ToCharacterId,
                        principalTable: "OrgaCharacters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrgaFinanceEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    Counterparty = table.Column<string>(type: "text", nullable: true),
                    ReceiptFileName = table.Column<string>(type: "text", nullable: true),
                    ReceiptStoredName = table.Column<string>(type: "text", nullable: true),
                    ReceiptContentType = table.Column<string>(type: "text", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaFinanceEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrgaFinanceEntries_OrgaAreas_AreaId",
                        column: x => x.AreaId,
                        principalTable: "OrgaAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrgaFinanceEntries_OrgaFinanceCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "OrgaFinanceCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "OrgaItemUsages",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgaItemUsages", x => new { x.UserId, x.ItemId });
                    table.ForeignKey(
                        name: "FK_OrgaItemUsages_OrgaItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "OrgaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrgaAreaEvents_EventId",
                table: "OrgaAreaEvents",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgaCharacters_AreaId_SortOrder",
                table: "OrgaCharacters",
                columns: new[] { "AreaId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_OrgaFinanceCategories_AreaId",
                table: "OrgaFinanceCategories",
                column: "AreaId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgaFinanceEntries_AreaId_Date",
                table: "OrgaFinanceEntries",
                columns: new[] { "AreaId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_OrgaFinanceEntries_CategoryId",
                table: "OrgaFinanceEntries",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgaItems_AreaId_UpdatedAt",
                table: "OrgaItems",
                columns: new[] { "AreaId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OrgaItemUsages_ItemId",
                table: "OrgaItemUsages",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgaRelations_FromCharacterId",
                table: "OrgaRelations",
                column: "FromCharacterId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgaRelations_ToCharacterId",
                table: "OrgaRelations",
                column: "ToCharacterId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrgaAreaEvents");

            migrationBuilder.DropTable(
                name: "OrgaFinanceEntries");

            migrationBuilder.DropTable(
                name: "OrgaItemUsages");

            migrationBuilder.DropTable(
                name: "OrgaRelations");

            migrationBuilder.DropTable(
                name: "OrgaUserPrefs");

            migrationBuilder.DropTable(
                name: "OrgaFinanceCategories");

            migrationBuilder.DropTable(
                name: "OrgaItems");

            migrationBuilder.DropTable(
                name: "OrgaCharacters");

            migrationBuilder.DropTable(
                name: "OrgaAreas");

            migrationBuilder.DropColumn(
                name: "CanAccessOrga",
                table: "RoleConfigs");

            migrationBuilder.DropColumn(
                name: "CanManageOrgaFinance",
                table: "RoleConfigs");
        }
    }
}
