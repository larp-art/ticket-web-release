using LarpArt.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<EventContent> EventContents => Set<EventContent>();
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<TicketApplication> TicketApplications => Set<TicketApplication>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<LocationDocument> LocationDocuments => Set<LocationDocument>();
    public DbSet<DownloadFile> DownloadFiles => Set<DownloadFile>();
    public DbSet<OrgaArea> OrgaAreas => Set<OrgaArea>();
    public DbSet<OrgaAreaEvent> OrgaAreaEvents => Set<OrgaAreaEvent>();
    public DbSet<OrgaItem> OrgaItems => Set<OrgaItem>();
    public DbSet<OrgaItemUsage> OrgaItemUsages => Set<OrgaItemUsage>();
    public DbSet<OrgaUserPrefs> OrgaUserPrefs => Set<OrgaUserPrefs>();
    public DbSet<OrgaFinanceCategory> OrgaFinanceCategories => Set<OrgaFinanceCategory>();
    public DbSet<OrgaFinanceEntry> OrgaFinanceEntries => Set<OrgaFinanceEntry>();
    public DbSet<OrgaCharacter> OrgaCharacters => Set<OrgaCharacter>();
    public DbSet<OrgaRelation> OrgaRelations => Set<OrgaRelation>();
    public DbSet<LocationLink> LocationLinks => Set<LocationLink>();
    public DbSet<LocationArea> LocationAreas => Set<LocationArea>();
    public DbSet<LocationRoom> LocationRooms => Set<LocationRoom>();
    public DbSet<LocationHub> LocationHubs => Set<LocationHub>();
    public DbSet<LocationHubLink> LocationHubLinks => Set<LocationHubLink>();
    public DbSet<PartnerCalendar> PartnerCalendars => Set<PartnerCalendar>();
    public DbSet<LocationReport> LocationReports => Set<LocationReport>();
    public DbSet<LocationReportOption> LocationReportOptions => Set<LocationReportOption>();
    public DbSet<EventParticipantCategory> EventParticipantCategories => Set<EventParticipantCategory>();
    public DbSet<EventAdditionalBooking> EventAdditionalBookings => Set<EventAdditionalBooking>();
    public DbSet<EventDiscountOption> EventDiscountOptions => Set<EventDiscountOption>();
    public DbSet<RegistrationDiscount> RegistrationDiscounts => Set<RegistrationDiscount>();
    public DbSet<RegistrationCharacterChange> RegistrationCharacterChanges => Set<RegistrationCharacterChange>();
    public DbSet<Page> Pages => Set<Page>();
    public DbSet<SiteSettings> SiteSettings => Set<SiteSettings>();
    public DbSet<Registration> Registrations => Set<Registration>();
    public DbSet<CheckInDevice> CheckInDevices => Set<CheckInDevice>();
    public DbSet<CheckInDeviceSession> CheckInDeviceSessions => Set<CheckInDeviceSession>();
    public DbSet<CheckInChange> CheckInChanges => Set<CheckInChange>();
    public DbSet<CheckInOperation> CheckInOperations => Set<CheckInOperation>();
    public DbSet<CheckInConflict> CheckInConflicts => Set<CheckInConflict>();
    public DbSet<CharacterApplication> CharacterApplications => Set<CharacterApplication>();
    public DbSet<CharacterTypeOption> CharacterTypeOptions => Set<CharacterTypeOption>();
    public DbSet<EmailOutbox> EmailOutbox => Set<EmailOutbox>();
    public DbSet<DistributionPosition> DistributionPositions => Set<DistributionPosition>();
    public DbSet<DistributionRoom> DistributionRooms => Set<DistributionRoom>();
    public DbSet<DistributionAssignment> DistributionAssignments => Set<DistributionAssignment>();
    public DbSet<DistributionMarker> DistributionMarkers => Set<DistributionMarker>();
    public DbSet<SitePlan> SitePlans => Set<SitePlan>();
    public DbSet<SitePlanTemplate> SitePlanTemplates => Set<SitePlanTemplate>();
    public DbSet<PlayerGroup> PlayerGroups => Set<PlayerGroup>();
    public DbSet<CampGroup> CampGroups => Set<CampGroup>();
    public DbSet<CampGroupMember> CampGroupMembers => Set<CampGroupMember>();
    public DbSet<InvitationToken> InvitationTokens => Set<InvitationToken>();
    public DbSet<RegistrationAddon> RegistrationAddons => Set<RegistrationAddon>();
    public DbSet<InfomailCategory> InfomailCategories => Set<InfomailCategory>();
    public DbSet<InfomailItem> InfomailItems => Set<InfomailItem>();
    public DbSet<InfomailTemplate> InfomailTemplates => Set<InfomailTemplate>();
    public DbSet<InfomailTemplatePart> InfomailTemplateParts => Set<InfomailTemplatePart>();
    public DbSet<RoleConfig> RoleConfigs => Set<RoleConfig>();
    public DbSet<TicketTypePermission> TicketTypePermissions => Set<TicketTypePermission>();
    public DbSet<EventAccess> EventAccesses => Set<EventAccess>();
    public DbSet<Gallery> Galleries => Set<Gallery>();
    public DbSet<GalleryImage> GalleryImages => Set<GalleryImage>();
    public DbSet<EventInvitation> EventInvitations => Set<EventInvitation>();
    public DbSet<RegistrationField> RegistrationFields => Set<RegistrationField>();
    public DbSet<PaymentRecipient> PaymentRecipients => Set<PaymentRecipient>();
    public DbSet<PayPalRecipient> PayPalRecipients => Set<PayPalRecipient>();
    public DbSet<TrustedDevice> TrustedDevices => Set<TrustedDevice>();
    public DbSet<DataExportRequest> DataExportRequests => Set<DataExportRequest>();
    public DbSet<InvoiceNumberCounter> InvoiceNumberCounters => Set<InvoiceNumberCounter>();
    public DbSet<BlacklistEntry> BlacklistEntries => Set<BlacklistEntry>();
    public DbSet<PaymentStageReminderLog> PaymentStageReminderLogs => Set<PaymentStageReminderLog>();
    public DbSet<PaymentOperation> PaymentOperations => Set<PaymentOperation>();
    public DbSet<TextOverride> TextOverrides => Set<TextOverride>();
    public DbSet<ContentTranslation> ContentTranslations => Set<ContentTranslation>();
    public DbSet<TelemetryCounter> TelemetryCounters => Set<TelemetryCounter>();
    public DbSet<TelemetryPackage> TelemetryPackages => Set<TelemetryPackage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(x => x.TwoFactorMethod).HasMaxLength(10);
            e.Property(x => x.Language).HasMaxLength(20);
        });
        builder.Entity<Registration>(e => e.Property(x => x.Language).HasMaxLength(20));
        builder.Entity<SiteSettings>(e => e.Property(x => x.DefaultLanguage).HasMaxLength(20));
        builder.Entity<TextOverride>(e =>
        {
            e.HasIndex(x => new { x.Area, x.Language, x.Key }).IsUnique();
            e.Property(x => x.Area).HasMaxLength(10);
            e.Property(x => x.Language).HasMaxLength(20);
            e.Property(x => x.Key).HasMaxLength(TextOverride.MaxKeyLength);
        });
        builder.Entity<ContentTranslation>(e =>
        {
            e.HasIndex(x => new { x.Language, x.SourceHash }).IsUnique();
            e.Property(x => x.Language).HasMaxLength(20);
            e.Property(x => x.SourceHash).HasMaxLength(64);
        });
        builder.Entity<TrustedDevice>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.Label).HasMaxLength(TrustedDevice.MaxLabelLength);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DataExportRequest>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.Email, x.CreatedAt });
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.TokenHash).HasMaxLength(64);
        });

        // Bestehende Instanzen zeigen vergangene Veranstaltungen weiter; der Wert wird trotzdem immer geschrieben (auch false)
        builder.Entity<SiteSettings>(e => e.Property(x => x.ShowPastEvents).HasDefaultValue(true).ValueGeneratedNever());

        builder.Entity<Event>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.TicketCodeFormat).HasMaxLength(20).HasDefaultValue(TicketCode.FormatNumber);
            e.Property(x => x.MaxApplicationsPerRegistration).HasDefaultValue(5);
            // Bestehende Veranstaltungen bieten weiter Überweisung an; der Wert wird trotzdem immer geschrieben (auch false)
            e.Property(x => x.AllowBankTransfer).HasDefaultValue(true).ValueGeneratedNever();
        });

        builder.Entity<PayPalRecipient>(e => e.Property(x => x.PayPalMeName).HasMaxLength(40));

        builder.Entity<Registration>(e =>
        {
            // Default nur für die Migration bestehender Anmeldungen — neue bekommen den Token im Code
            e.Property(x => x.CheckInToken).HasDefaultValueSql("gen_random_uuid()");
            e.HasIndex(x => x.CheckInToken).IsUnique();
            e.Property(x => x.InvoiceNumber).HasMaxLength(64);
            e.HasIndex(x => x.InvoiceNumber).IsUnique();
        });

        builder.Entity<InvoiceNumberCounter>(e =>
        {
            e.HasKey(x => x.Year);
            e.Property(x => x.Year).ValueGeneratedNever();
        });

        // Check-In-App (API v2)
        builder.Entity<CheckInDevice>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.SecretHash).HasMaxLength(64);
            e.HasOne<Event>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.EventId);
        });
        builder.Entity<CheckInDeviceSession>(e =>
        {
            e.HasOne<CheckInDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.DeviceId, x.UserId });
        });
        builder.Entity<CheckInChange>(e =>
        {
            e.HasIndex(x => new { x.EventId, x.TxId });
            e.HasIndex(x => x.ChangedAt);
        });
        builder.Entity<CharacterApplication>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(CharacterApplication.MaxTitleLength);
            // Zugelassen ist höchstens eine Bewerbung je Anmeldung, und nur eine angenommene. Der zweite Index zählt nur die
            // zugelassenen, der für alle Bewerbungen einer Anmeldung bleibt deshalb ausdrücklich bestehen.
            e.HasIndex(x => x.RegistrationId);
            e.HasIndex(x => x.RegistrationId, "IX_CharacterApplications_Admitted").IsUnique().HasFilter("\"IsAdmitted\"");
            e.ToTable(t => t.HasCheckConstraint("CK_CharacterApplications_Admitted", "NOT \"IsAdmitted\" OR \"Status\" = 'Accepted'"));
        });
        builder.Entity<CheckInOperation>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Type).HasMaxLength(30);
            e.Property(x => x.Result).HasMaxLength(20);
            e.Property(x => x.Code).HasMaxLength(40);
            e.HasOne<Event>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EventId, x.RegistrationId });
        });
        builder.Entity<CheckInConflict>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Status).HasMaxLength(20);
            e.HasOne<Event>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EventId, x.Status });
            e.HasIndex(x => x.OperationId).IsUnique();
        });

        // Orga-Bereich
        builder.Entity<OrgaAreaEvent>(e =>
        {
            e.HasKey(x => new { x.AreaId, x.EventId });
            e.HasOne(x => x.Area).WithMany(a => a.Events).HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Event>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<OrgaItem>(e =>
        {
            e.HasOne(x => x.Area).WithMany(a => a.Items).HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.AreaId, x.UpdatedAt });
        });
        builder.Entity<OrgaItemUsage>(e =>
        {
            e.HasKey(x => new { x.UserId, x.ItemId });
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<OrgaUserPrefs>(e => e.HasKey(x => x.UserId));
        builder.Entity<OrgaFinanceCategory>(e =>
        {
            e.HasOne(x => x.Area).WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.PlannedAmount).HasColumnType("decimal(18,2)");
        });
        builder.Entity<OrgaCharacter>(e =>
        {
            e.HasOne(x => x.Area).WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.AreaId, x.SortOrder });
        });
        builder.Entity<OrgaRelation>(e =>
        {
            e.HasOne(x => x.From).WithMany().HasForeignKey(x => x.FromCharacterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.To).WithMany().HasForeignKey(x => x.ToCharacterId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<OrgaFinanceEntry>(e =>
        {
            e.HasOne(x => x.Area).WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            e.HasIndex(x => new { x.AreaId, x.Date });
        });

        builder.Entity<TicketType>(e =>
        {
            e.Property(x => x.Price).HasColumnType("decimal(18,2)");
        });

        builder.Entity<EventParticipantCategory>(e =>
        {
            e.Property(x => x.Price).HasColumnType("decimal(18,2)");
        });

        builder.Entity<EventAdditionalBooking>(e =>
        {
            e.Property(x => x.Price).HasColumnType("decimal(18,2)");
        });

        builder.Entity<PaymentStageReminderLog>(e =>
        {
            e.HasIndex(x => new { x.RegistrationId, x.StageId }).IsUnique();
        });

        builder.Entity<EmailOutbox>(e => e.Property(x => x.Status).IsConcurrencyToken());

        builder.Entity<PaymentOperation>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            e.Property(x => x.Note).HasMaxLength(PaymentOperation.MaxNoteLength);
            e.HasIndex(x => x.RegistrationId);
        });

        builder.Entity<TelemetryCounter>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(120);
            e.HasIndex(x => new { x.HourStartUtc, x.Key }).IsUnique();
        });
        builder.Entity<TelemetryPackage>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.HasIndex(x => x.PeriodStartUtc).IsUnique();
            e.HasIndex(x => x.HourStartUtc);
            e.HasIndex(x => x.Status);
        });

        builder.Entity<Event>(e =>
        {
            e.Property(x => x.PaymentPolicy).HasMaxLength(20).HasDefaultValue(PaymentPolicies.Deadline);
            e.Property(x => x.StageReminderMode).HasMaxLength(20).HasDefaultValue(StageReminderModes.Off);
            e.Property(x => x.StageReminderDays).HasDefaultValue(7);
        });

        builder.Entity<Registration>(e =>
        {
            e.Property(x => x.StageLockedLabel).HasMaxLength(200);
            // Lagergruppe gelöscht: die Anmeldung bleibt, die Zuordnung richtet sich wieder nach der Gruppe
            e.HasOne<CampGroup>().WithMany().HasForeignKey(x => x.CampGroupId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<PlayerGroup>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(PlayerGroup.MaxNameLength);
            e.Property(x => x.NameKey).HasMaxLength(PlayerGroup.MaxNameLength * 2);
            e.HasIndex(x => x.NameKey).IsUnique();
        });

        builder.Entity<CampGroup>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(CampGroup.MaxNameLength);
            e.Property(x => x.Color).HasMaxLength(7);
            e.Property(x => x.Symbol).HasMaxLength(40);
            e.HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CampGroupMember>(e =>
        {
            e.HasOne(x => x.CampGroup).WithMany(c => c.Members).HasForeignKey(x => x.CampGroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EventId, x.NameKey }).IsUnique();
        });

        builder.Entity<BlacklistEntry>(e =>
        {
            e.Property(x => x.FirstName).HasMaxLength(200);
            e.Property(x => x.LastName).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.Property(x => x.CreatedBy).HasMaxLength(320);
            e.Property(x => x.UpdatedBy).HasMaxLength(320);
            e.HasIndex(x => x.LastName);
        });

        builder.Entity<EventDiscountOption>(e =>
        {
            e.HasOne<Event>().WithMany(ev => ev.DiscountOptions).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        });

        builder.Entity<RegistrationCharacterChange>(e =>
        {
            e.HasOne<Registration>().WithMany().HasForeignKey(x => x.RegistrationId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Field).HasMaxLength(30);
            e.HasIndex(x => new { x.RegistrationId, x.ChangedAt });
        });

        builder.Entity<RegistrationDiscount>(e =>
        {
            e.HasOne<Registration>().WithMany(r => r.Discounts).HasForeignKey(x => x.RegistrationId).OnDelete(DeleteBehavior.Cascade);
            // Rabattoption gelöscht: der Rabatt bleibt auf der Anmeldung, nur ohne Verweis
            e.HasOne<EventDiscountOption>().WithMany().HasForeignKey(x => x.DiscountOptionId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            e.HasIndex(x => x.RegistrationId);
        });

        builder.Entity<Order>(e =>
        {
            e.HasMany(o => o.Tickets).WithOne(t => t.Order).HasForeignKey(t => t.OrderId);
            e.HasIndex(x => new { x.CreatedFromIp, x.CreatedAt });
        });

        builder.Entity<DistributionAssignment>(e =>
        {
            e.HasIndex(x => new { x.RoomId, x.SlotIndex }).IsUnique();
            e.HasIndex(x => x.RegistrationId).IsUnique();
        });

        builder.Entity<SitePlan>(e =>
        {
            e.HasKey(x => x.PositionId);
            e.Property(x => x.Revision).IsConcurrencyToken();
            e.HasOne(x => x.Position).WithOne().HasForeignKey<SitePlan>(x => x.PositionId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SitePlanTemplate>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(SitePlanTemplate.MaxNameLength);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DistributionMarker>(e =>
        {
            e.HasIndex(x => x.RegistrationId).IsUnique();
        });

        builder.Entity<RegistrationAddon>(e =>
        {
            e.HasOne(x => x.Registration)
                .WithMany()
                .HasForeignKey(x => x.RegistrationId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.AdditionalBooking)
                .WithMany(b => b.RegistrationAddons)
                .HasForeignKey(x => x.AdditionalBookingId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.RegistrationId, x.AdditionalBookingId }).IsUnique();
        });

        builder.Entity<DistributionRoom>(e =>
        {
            e.HasOne(r => r.Position)
                .WithMany(p => p.Rooms)
                .HasForeignKey(r => r.PositionId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<InfomailItem>(e =>
        {
            e.HasOne(i => i.Category)
                .WithMany(c => c.Items)
                .HasForeignKey(i => i.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<InfomailTemplatePart>(e =>
        {
            e.HasOne(p => p.Template)
                .WithMany(t => t.Parts)
                .HasForeignKey(p => p.TemplateId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TicketApplication>(e =>
        {
            e.HasOne(x => x.PrimaryTicketType)
                .WithMany()
                .HasForeignKey(x => x.PrimaryTicketTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.SecondaryTicketType)
                .WithMany()
                .HasForeignKey(x => x.SecondaryTicketTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.FallbackStandardTicketType)
                .WithMany()
                .HasForeignKey(x => x.FallbackStandardTicketTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.ResultingTicket)
                .WithMany()
                .HasForeignKey(x => x.ResultingTicketId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TicketTypePermission>(e =>
            e.HasIndex(x => new { x.CategoryId, x.RoleName }).IsUnique());

        builder.Entity<RoleConfig>(e => e.Property(x => x.EventScope).HasMaxLength(10).HasDefaultValue(EventScopes.All));

        // Freigabeliste: je Veranstaltung höchstens ein Eintrag pro Konto und pro Rolle, jeder Eintrag gilt für genau eins davon
        builder.Entity<EventAccess>(e =>
        {
            e.Property(x => x.RoleName).HasMaxLength(256);
            e.HasOne<Event>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EventId, x.UserId }).IsUnique();
            e.HasIndex(x => new { x.EventId, x.RoleName }).IsUnique();
            e.HasIndex(x => x.RoleName);
            e.ToTable(t => t.HasCheckConstraint("CK_EventAccesses_UserOrRole", "(\"UserId\" IS NULL) <> (\"RoleName\" IS NULL)"));
        });

        builder.Entity<Gallery>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
        });

        builder.Entity<GalleryImage>(e =>
        {
            e.HasOne(i => i.Gallery)
                .WithMany(g => g.Images)
                .HasForeignKey(i => i.GalleryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Location>(e => e.Property(x => x.What3Words).HasMaxLength(100));

        builder.Entity<LocationHub>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.BaseUrl).HasMaxLength(300);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(1000);
        });

        builder.Entity<PartnerCalendar>(e =>
        {
            e.HasIndex(x => x.BaseUrl).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.BaseUrl).HasMaxLength(300);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.Property(x => x.LastPayloadHash).HasMaxLength(64);
        });

        builder.Entity<LocationHubLink>(e =>
        {
            e.HasIndex(x => new { x.LocationId, x.HubId }).IsUnique();
            e.HasIndex(x => new { x.HubId, x.Dirty });
            e.Property(x => x.PayloadHash).HasMaxLength(64);
            e.Property(x => x.HubUri).HasMaxLength(500);
            e.Property(x => x.HubStatus).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasOne(x => x.Hub).WithMany(h => h.Links).HasForeignKey(x => x.HubId).OnDelete(DeleteBehavior.Cascade);
        });

        // Berichte der Orga über Locations: aufschlüsselbar nach Location, Autor und Datum. Eine Location mit Berichten lässt
        // sich nicht löschen (Restrict), eine gelöschte Veranstaltung nimmt den Bericht nicht mit.
        builder.Entity<LocationReport>(e =>
        {
            e.HasIndex(x => new { x.LocationId, x.VisitFrom });
            e.HasIndex(x => new { x.AuthorUserId, x.VisitFrom });
            e.HasIndex(x => x.VisitFrom);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.IdealNotes).HasMaxLength(2000);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<LocationReportOption>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Price).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasOne(x => x.Report).WithMany(r => r.Options).HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Cascade);
        });

    }
}
