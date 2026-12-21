using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260705000000_AddInfomailEntities")]
    public partial class AddInfomailEntities : Migration
    {
        protected override void Up(MigrationBuilder m)
        {
            m.CreateTable("InfomailCategories", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                Name = t.Column<string>(nullable: false),
                SortOrder = t.Column<int>(nullable: false, defaultValue: 0),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_InfomailCategories", x => x.Id);
            });

            m.CreateTable("InfomailItems", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                CategoryId = t.Column<Guid>(nullable: false),
                Label = t.Column<string>(nullable: false),
                Description = t.Column<string>(nullable: true),
                Type = t.Column<string>(nullable: false, defaultValue: "checkbox"),
                RadioGroup = t.Column<string>(nullable: true),
                SortOrder = t.Column<int>(nullable: false, defaultValue: 0),
                DefaultContent = t.Column<string>(nullable: true),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_InfomailItems", x => x.Id);
                t.ForeignKey("FK_InfomailItems_InfomailCategories_CategoryId",
                    x => x.CategoryId, "InfomailCategories", "Id",
                    onDelete: ReferentialAction.Cascade);
            });

            m.CreateTable("InfomailTemplates", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                Name = t.Column<string>(nullable: false),
                AssignedTicketTypes = t.Column<string>(nullable: true),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_InfomailTemplates", x => x.Id);
            });

            m.CreateTable("InfomailTemplateParts", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                TemplateId = t.Column<Guid>(nullable: false),
                CategoryId = t.Column<Guid>(nullable: false),
                SortOrder = t.Column<int>(nullable: false, defaultValue: 0),
                SelectedItemIds = t.Column<string>(nullable: false, defaultValue: ""),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_InfomailTemplateParts", x => x.Id);
                t.ForeignKey("FK_InfomailTemplateParts_InfomailTemplates_TemplateId",
                    x => x.TemplateId, "InfomailTemplates", "Id",
                    onDelete: ReferentialAction.Cascade);
            });

            m.CreateIndex("IX_InfomailItems_CategoryId", "InfomailItems", "CategoryId");
            m.CreateIndex("IX_InfomailTemplateParts_TemplateId", "InfomailTemplateParts", "TemplateId");
        }

        protected override void Down(MigrationBuilder m)
        {
            m.DropTable("InfomailTemplateParts");
            m.DropTable("InfomailTemplates");
            m.DropTable("InfomailItems");
            m.DropTable("InfomailCategories");
        }
    }
}
