using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DesignSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MerchOrderItems");

            migrationBuilder.DropTable(
                name: "MerchOrders");

            migrationBuilder.DropTable(
                name: "MerchProducts");

            migrationBuilder.AddColumn<string>(
                name: "DesignSettingsJson",
                table: "SiteSettings",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DesignSettingsJson",
                table: "SiteSettings");

            migrationBuilder.CreateTable(
                name: "MerchOrders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: false),
                    FirstName = table.Column<string>(type: "text", nullable: false),
                    LastName = table.Column<string>(type: "text", nullable: false),
                    OrderNumber = table.Column<int>(type: "integer", nullable: false),
                    PaidAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    ShippingAddress = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    TransferNote = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MerchProducts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    ImageUrl = table.Column<string>(type: "text", nullable: true),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Slug = table.Column<string>(type: "text", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    StockQuantity = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchProducts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MerchOrderItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MerchOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    MerchProductId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProductName = table.Column<string>(type: "text", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchOrderItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MerchOrderItems_MerchOrders_MerchOrderId",
                        column: x => x.MerchOrderId,
                        principalTable: "MerchOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MerchOrderItems_MerchProducts_MerchProductId",
                        column: x => x.MerchProductId,
                        principalTable: "MerchProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MerchOrderItems_MerchOrderId",
                table: "MerchOrderItems",
                column: "MerchOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_MerchOrderItems_MerchProductId",
                table: "MerchOrderItems",
                column: "MerchProductId");

            migrationBuilder.CreateIndex(
                name: "IX_MerchOrders_OrderNumber",
                table: "MerchOrders",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MerchProducts_Slug",
                table: "MerchProducts",
                column: "Slug",
                unique: true);
        }
    }
}
