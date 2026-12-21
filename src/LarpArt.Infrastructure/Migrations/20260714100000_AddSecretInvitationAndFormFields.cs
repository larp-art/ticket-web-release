using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using LarpArt.Infrastructure.Data;

#nullable disable

namespace LarpArt.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260714100000_AddSecretInvitationAndFormFields")]
    public partial class AddSecretInvitationAndFormFields : Migration
    {
        protected override void Up(MigrationBuilder m)
        {
            m.AddColumn<bool>("IsSecret", "Events", nullable: false, defaultValue: false);
            m.AddColumn<bool>("IsInvitationOnly", "Events", nullable: false, defaultValue: false);
            m.AddColumn<string>("CustomFieldAnswersJson", "Registrations", nullable: true);

            m.CreateTable("EventInvitations", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                EventId = t.Column<Guid>(nullable: false),
                Email = t.Column<string>(nullable: false),
                InvitedAt = t.Column<DateTime>(nullable: false, defaultValueSql: "now()"),
                InvitationSent = t.Column<bool>(nullable: false, defaultValue: false),
                SentAt = t.Column<DateTime>(nullable: true),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_EventInvitations", x => x.Id);
                t.ForeignKey("FK_EventInvitations_Events_EventId", x => x.EventId, "Events", "Id", onDelete: ReferentialAction.Cascade);
            });

            m.CreateIndex("IX_EventInvitations_EventId_Email", "EventInvitations", ["EventId", "Email"], unique: true);

            m.CreateTable("RegistrationFields", t => new
            {
                Id = t.Column<Guid>(nullable: false),
                EventId = t.Column<Guid>(nullable: false),
                Label = t.Column<string>(nullable: false),
                FieldType = t.Column<string>(nullable: false, defaultValue: "text"),
                OptionsJson = t.Column<string>(nullable: true),
                Placeholder = t.Column<string>(nullable: true),
                IsRequired = t.Column<bool>(nullable: false, defaultValue: false),
                SortOrder = t.Column<int>(nullable: false, defaultValue: 0),
            }, constraints: t =>
            {
                t.PrimaryKey("PK_RegistrationFields", x => x.Id);
                t.ForeignKey("FK_RegistrationFields_Events_EventId", x => x.EventId, "Events", "Id", onDelete: ReferentialAction.Cascade);
            });

            m.CreateIndex("IX_RegistrationFields_EventId", "RegistrationFields", "EventId");
        }

        protected override void Down(MigrationBuilder m)
        {
            m.DropColumn("IsSecret", "Events");
            m.DropColumn("IsInvitationOnly", "Events");
            m.DropColumn("CustomFieldAnswersJson", "Registrations");
            m.DropTable("EventInvitations");
            m.DropTable("RegistrationFields");
        }
    }
}
