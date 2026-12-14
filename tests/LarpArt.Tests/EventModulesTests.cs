using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Abschaltbare Bereiche einer Veranstaltung (EventModules): aus = nicht angeboten, nicht neu angewendet, Daten bleiben.
// Bestehende Veranstaltungen werden aus ihren Daten abgeleitet, neue bekommen die Vorlage der Instanz.
public class EventModulesTests
{
    static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    static string Modules(params (string Key, bool On)[] values) => JsonSerializer.Serialize(values.ToDictionary(v => v.Key, v => v.On));

    static Event NewEvent(string? modules = null) => new()
    {
        Id = Guid.NewGuid(), Title = "Con", Slug = "con", IsPublished = true, ModuleConfigJson = modules,
        StartDate = DateTime.UtcNow.Date.AddDays(30), EndDate = DateTime.UtcNow.Date.AddDays(32),
    };

    static T Prop<T>(object o, string name) => (T)o.GetType().GetProperty(name)!.GetValue(o)!;

    // ── Schalter lesen ───────────────────────────────────────────────────────

    [Fact]
    public void Missing_keys_are_on_except_the_default_off_ones()
    {
        Assert.True(EventModules.IsEnabled(null, EventModules.Discounts));
        Assert.True(EventModules.IsEnabled("kaputt", EventModules.CheckIn));
        Assert.False(EventModules.IsEnabled(null, EventModules.PerCategoryPaymentRecipients));
        Assert.False(EventModules.IsEnabled(null, EventModules.WaitlistWhenFullKey));
        Assert.False(EventModules.IsEnabled(Modules((EventModules.Discounts, false)), EventModules.Discounts));
    }

    [Fact]
    public void Sub_areas_need_their_parent()
    {
        var ev = NewEvent(Modules((EventModules.CheckIn, false), (EventModules.CashSurcharge, true),
            (EventModules.PaymentRecipients, false), (EventModules.PerCategoryPaymentRecipients, true)));
        Assert.False(EventModules.CashSurchargeOn(ev));
        Assert.False(EventModules.PerCategoryRecipientsOn(ev));
    }

    // ── Ableitung bestehender Veranstaltungen ────────────────────────────────

    [Fact]
    public void Derive_switches_on_what_has_data()
    {
        var ev = NewEvent();
        ev.TargetAudience = "Erwachsene";
        ev.MinAge = 0;
        ev.DiscountOptions.Add(new EventDiscountOption { Id = Guid.NewGuid(), Label = "Verein", Amount = 5 });
        ev.Contents.Add(new EventContent { Id = Guid.NewGuid(), Title = "FAQ", Body = "" });

        var d = EventModuleDefaults.Derive(ev, instanceHasCharacterTypes: false);

        Assert.True(d[EventModules.TargetAudience]);
        Assert.False(d[EventModules.MinAge]);
        Assert.True(d[EventModules.Discounts]);
        Assert.True(d[EventModules.AdditionalContent]);
        Assert.False(d[EventModules.Accommodation]);
        Assert.False(d[EventModules.AdditionalBookings]);
        Assert.False(d[EventModules.Cancellation]);
        Assert.False(d[EventModules.PaymentDeadline]);
        Assert.False(d[EventModules.CharacterTypes]);
        Assert.True(d[EventModules.CheckIn]);   // Check-In bleibt an, er hängt am Einlass
    }

    [Fact]
    public void Derive_keeps_switched_off_areas_and_ignores_stored_on_without_data()
    {
        // Der alte Editor speicherte alle Schalter mit "an"; ohne Daten wird daraus "aus", bewusst Ausgeschaltetes bleibt aus
        var ev = NewEvent(Modules((EventModules.CheckIn, false), (EventModules.VatPercent, true), (EventModules.CateringTavern, true),
            (EventModules.PerCategoryPaymentRecipients, true), (EventModules.WaitlistWhenFullKey, true)));
        ev.Catering = "Vollverpflegung";

        var d = EventModuleDefaults.Derive(ev, instanceHasCharacterTypes: true);

        Assert.False(d[EventModules.CheckIn]);
        Assert.False(d[EventModules.VatPercent]);
        Assert.True(d[EventModules.CateringTavern]);
        Assert.True(d[EventModules.CharacterTypes]);          // leere Auswahl bot bisher alle Typen der Instanz an
        Assert.True(d[EventModules.PaymentRecipients]);       // Zielkonto je Ticketart war an
        Assert.True(d[EventModules.WaitlistWhenFullKey]);     // bleibt, wie es war
    }

    [Fact]
    public async Task Backfill_derives_each_event_once()
    {
        using var db = CreateDb();
        var old = NewEvent(Modules((EventModules.CheckIn, true)));
        old.Accommodation = "Zelt";
        var done = NewEvent(EventModules.Serialize(EventModuleDefaults.Template(null)));
        done.Slug = "neu";
        db.Events.AddRange(old, done);
        await db.SaveChangesAsync();

        Assert.Equal(1, await EventModuleDefaults.BackfillAsync(db));
        Assert.Equal(0, await EventModuleDefaults.BackfillAsync(db));

        var stored = EventModules.Parse((await db.Events.AsNoTracking().SingleAsync(e => e.Id == old.Id)).ModuleConfigJson);
        Assert.True(stored[EventModules.Accommodation]);
        Assert.False(stored[EventModules.Notices]);
        Assert.False(EventModuleDefaults.NeedsDerivation(EventModules.Serialize(stored)));
    }

    // ── Vorlage für neue Veranstaltungen ─────────────────────────────────────

    [Fact]
    public async Task New_event_gets_the_instance_template()
    {
        using var db = CreateDb();
        db.SiteSettings.Add(new SiteSettings
        {
            Id = Guid.NewGuid(),
            EventModuleDefaultsJson = EventModuleDefaults.SerializeTemplate(new Dictionary<string, bool>
                { [EventModules.CheckIn] = false, [EventModules.LateFees] = true }),
        });
        await db.SaveChangesAsync();
        var ctrl = new EventsController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IConfiguration>(), Substitute.For<LarpArt.Application.IPermissionService>())
            { ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } };

        await ctrl.Create(new CreateEventRequest("Sommerlarp", null, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12), false, null), default);

        var ev = await db.Events.SingleAsync();
        Assert.False(EventModules.On(ev, EventModules.CheckIn));
        Assert.True(EventModules.On(ev, EventModules.Discounts));
        Assert.True(ev.LateFeeEnabled);
        Assert.False(EventModuleDefaults.NeedsDerivation(ev.ModuleConfigJson));
        Assert.DoesNotContain(EventModules.LateFees, EventModules.Parse(ev.ModuleConfigJson).Keys);
    }

    // Kennung für Partner (/e/<Id>): löst nur für veröffentlichte, nicht geheime Events auf den heutigen Slug auf
    [Fact]
    public async Task Id_resolves_to_the_slug_only_for_public_events()
    {
        using var db = CreateDb();
        Event Add(string slug, bool published = true, bool secret = false)
        {
            var e = NewEvent(null);
            e.Slug = slug; e.IsPublished = published; e.IsSecret = secret;
            db.Events.Add(e);
            return e;
        }
        var open = Add("wolfsjagd");
        var draft = Add("entwurf", published: false);
        var hidden = Add("geheim", secret: true);
        await db.SaveChangesAsync();
        var ctrl = new EventsController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IConfiguration>(), Substitute.For<LarpArt.Application.IPermissionService>());

        var ok = Assert.IsType<OkObjectResult>(await ctrl.SlugById(open.Id, default));
        Assert.Contains("wolfsjagd", System.Text.Json.JsonSerializer.Serialize(ok.Value));
        Assert.IsType<NotFoundResult>(await ctrl.SlugById(draft.Id, default));
        Assert.IsType<NotFoundResult>(await ctrl.SlugById(hidden.Id, default));
        Assert.IsType<NotFoundResult>(await ctrl.SlugById(Guid.NewGuid(), default));
    }

    // ── Wirkung ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Event_page_leaves_out_switched_off_areas()
    {
        using var db = CreateDb();
        var ev = NewEvent(Modules((EventModules.TargetAudience, false), (EventModules.Accommodation, false), (EventModules.MinAge, false),
            (EventModules.AdditionalBookings, false), (EventModules.CharacterTypes, false), (EventModules.Notices, true)));
        ev.TargetAudience = "Erwachsene";
        ev.Accommodation = "Zelt";
        ev.Note = "Bitte Becher mitbringen";
        ev.MinAge = 18;
        ev.AgbUrl = "/uploads/agb.pdf";
        ev.AdditionalBookings.Add(new EventAdditionalBooking { Id = Guid.NewGuid(), Name = "Bett", Price = 10 });
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var ctrl = new EventsController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IConfiguration>(), Substitute.For<LarpArt.Application.IPermissionService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var page = Assert.IsType<OkObjectResult>(await ctrl.GetBySlug("con", Substitute.For<IAuthorizationService>(), null!, default)).Value!;

        Assert.Null(Prop<string?>(page, "TargetAudience"));
        Assert.Null(Prop<string?>(page, "Accommodation"));
        Assert.Equal("Bitte Becher mitbringen", Prop<string?>(page, "Note"));
        Assert.Equal(0, Prop<int>(page, "MinAge"));
        Assert.False(Prop<bool>(page, "CharacterTypesEnabled"));
        Assert.Empty(Prop<System.Collections.IEnumerable>(page, "AdditionalBookings").Cast<object>());
        Assert.Equal("/uploads/agb.pdf", Prop<string?>(page, "AgbUrl"));   // AGB sind nie abschaltbar
        Assert.Equal("Zelt", (await db.Events.SingleAsync()).Accommodation);   // Daten bleiben
    }

    [Fact]
    public async Task Event_list_has_no_internal_fields()
    {
        using var db = CreateDb();
        var ev = NewEvent();
        ev.Accommodation = "Zelt";
        ev.ParticipantCategories.Add(new EventParticipantCategory { Id = Guid.NewGuid(), Name = "SC", Price = 80, HasOnSitePaymentSurcharge = true });
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var ctrl = new EventsController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IConfiguration>(), Substitute.For<LarpArt.Application.IPermissionService>());

        var json = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(await ctrl.GetPublished(default)).Value);

        Assert.Contains("\"Price\":80", json);
        Assert.DoesNotContain("Accommodation", json);
        Assert.DoesNotContain("ModuleConfigJson", json);
        Assert.DoesNotContain("HasOnSitePaymentSurcharge", json);
    }

    static RegistrationsController Registrations(AppDbContext db)
    {
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        return new RegistrationsController(db, config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
            Substitute.For<IPermissionService>(), Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    static async Task<(Event Ev, EventParticipantCategory Cat, EventAdditionalBooking Addon, EventDiscountOption Discount)> SeedRegistration(
        AppDbContext db, string? modules)
    {
        var ev = NewEvent(modules);
        ev.MinAge = 18;
        ev.CharacterTypesJson = """["Krieger"]""";
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 80 };
        var addon = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Bett", Price = 10 };
        var discount = new EventDiscountOption { Id = Guid.NewGuid(), EventId = ev.Id, Label = "Verein", Amount = 5 };
        ev.ParticipantCategories.Add(cat);
        ev.AdditionalBookings.Add(addon);
        ev.DiscountOptions.Add(discount);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        return (ev, cat, addon, discount);
    }

    static RegistrationRequest Request(EventParticipantCategory cat, Guid? addonId = null, Guid? discountId = null, bool agb = true,
        DateTime? birth = null) => new()
    {
        FirstName = "Mia", LastName = "Muster", Email = $"{Guid.NewGuid():N}@example.com", Address = "Weg 1",
        BirthDate = birth ?? new DateTime(1990, 1, 1), ParticipantCategoryId = cat.Id, AgbAccepted = agb, CharacterType = "Krieger",
        AdditionalBookingIds = addonId is { } a ? [a] : null, DiscountOptionIds = discountId is { } d ? [d] : null,
    };

    [Fact]
    public async Task Registration_ignores_switched_off_areas()
    {
        using var db = CreateDb();
        var s = await SeedRegistration(db, Modules((EventModules.AdditionalBookings, false), (EventModules.Discounts, false),
            (EventModules.CharacterTypes, false), (EventModules.MinAge, false)));

        var result = await Registrations(db).Register("con", Request(s.Cat, s.Addon.Id, s.Discount.Id, birth: DateTime.UtcNow.AddYears(-10)), null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);   // kein Mindestalter
        var reg = await db.Registrations.Include(r => r.Discounts).SingleAsync();
        Assert.Null(reg.AdditionalBookingIdsJson);
        Assert.Empty(reg.Discounts);
        Assert.Null(reg.CharacterType);
    }

    [Fact]
    public async Task Registration_takes_areas_that_are_on_and_only_own_addons()
    {
        using var db = CreateDb();
        var s = await SeedRegistration(db, null);
        var foreign = Guid.NewGuid();
        var request = Request(s.Cat, s.Addon.Id, s.Discount.Id);
        request.AdditionalBookingIds!.Add(foreign);

        await Registrations(db).Register("con", request, null!, default);

        var reg = await db.Registrations.Include(r => r.Discounts).SingleAsync();
        Assert.Equal([s.Addon.Id], JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson!));
        Assert.Single(reg.Discounts);
        Assert.Equal("Krieger", reg.CharacterType);
    }

    [Fact]
    public async Task Registration_without_terms_is_rejected()
    {
        using var db = CreateDb();
        var s = await SeedRegistration(db, null);

        var result = await Registrations(db).Register("con", Request(s.Cat, agb: false), null!, default);

        Assert.Contains("agb_required", JsonSerializer.Serialize(Assert.IsType<BadRequestObjectResult>(result).Value));
        Assert.Empty(db.Registrations);
    }

    // Neuanmeldung an der Tür (Web-Check-in): gleich bestätigt, aber nur für die Orga. role null = nicht angemeldet.
    [Theory]
    [InlineData(null, true, true, "Pending")]          // öffentliches Formular schickt das Kennzeichen: wirkungslos
    [InlineData("Registrar", true, true, "Confirmed")]
    [InlineData("Registrar", false, true, "Pending")]  // Ticketverwaltung ohne Kennzeichen: wie bisher
    [InlineData("CheckIn", true, true, "Confirmed")]
    [InlineData("CheckIn", true, false, "Pending")]    // Veranstaltung erlaubt dem Check-in keine Neuanmeldungen
    public async Task Registration_at_the_door_is_confirmed_only_for_staff(string? role, bool atDoor, bool checkInMayCreate, string expected)
    {
        using var db = CreateDb();
        var s = await SeedRegistration(db, null);
        s.Ev.CheckInCanCreateTickets = checkInMayCreate;
        await db.SaveChangesAsync();
        var controller = Registrations(db);
        if (role != null)
            controller.ControllerContext.HttpContext.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, role)], "test"));
        var request = Request(s.Cat);
        request.AtDoor = atDoor;

        var result = await controller.Register("con", request, null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        var reg = await db.Registrations.SingleAsync();
        Assert.Equal(expected, reg.Status);
        Assert.Equal(expected == "Confirmed", reg.ConfirmedAt != null);
        Assert.Equal(expected == "Confirmed", reg.PaymentPeriodStartedAt != null);
    }

    [Fact]
    public void Deadline_cancellation_vat_and_ticket_code_follow_their_switches()
    {
        var ev = NewEvent(Modules((EventModules.PaymentDeadline, false), (EventModules.Cancellation, false), (EventModules.VatPercent, false),
            (EventModules.CheckIn, false)));
        ev.PaymentDeadlineMode = PaymentDeadlineModes.Date;
        ev.PaymentDeadlineDate = DateTime.UtcNow.Date.AddDays(3);
        ev.CancellationPolicyJson = new CancellationPolicy().ToJson();
        ev.VatPercent = 19;
        ev.TicketCodeFormat = TicketCode.FormatQr;
        ev.TicketCodeInEmail = true;
        var start = DateTime.UtcNow.Date;

        Assert.Equal(start.AddDays(14), PaymentDue.ForEvent(ev, start, templateDays: 14).Effective);   // Vorlage statt festem Datum
        Assert.Null(CancellationPolicy.For(new SiteSettings(), ev));                                    // Instanz hat keine Staffel
        Assert.Null(EventModules.EffectiveVatPercent(ev));
        Assert.False(TicketCode.InEmail(ev));

        ev.ModuleConfigJson = null;
        Assert.Equal(ev.PaymentDeadlineDate, PaymentDue.ForEvent(ev, start, templateDays: 14).Effective);
        Assert.NotNull(CancellationPolicy.For(new SiteSettings(), ev));
        Assert.Equal(19, EventModules.EffectiveVatPercent(ev));
        Assert.True(TicketCode.InEmail(ev));
    }

    [Fact]
    public async Task Payment_recipients_off_uses_the_default_account()
    {
        using var db = CreateDb();
        var standard = new PaymentRecipient { Id = Guid.NewGuid(), Name = "Standard", Kontoinhaber = "Verein", Iban = "DE11111111111111111111" };
        var own = new PaymentRecipient { Id = Guid.NewGuid(), Name = "Eigen", Kontoinhaber = "Con GbR", Iban = "DE22222222222222222222" };
        db.PaymentRecipients.AddRange(standard, own);
        db.SiteSettings.Add(new SiteSettings
        {
            Id = Guid.NewGuid(), DefaultPaymentRecipientId = standard.Id,
            PaymentRequestTemplateJson = """{"subject":"Zahlung","introText":"","verwendungszweck":"","deadlineDays":14}""",
        });
        var ev = NewEvent(Modules((EventModules.PaymentRecipients, false)));
        ev.PaymentRecipientId = own.Id;
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 80 };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        await db.SaveChangesAsync();

        Assert.Equal("DE11111111111111111111", (await new PaymentRecipientService(db).BuildPaymentRequestDataAsync(cat.Id))!.Iban);

        ev.ModuleConfigJson = null;
        await db.SaveChangesAsync();
        Assert.Equal("DE22222222222222222222", (await new PaymentRecipientService(db).BuildPaymentRequestDataAsync(cat.Id))!.Iban);
    }
}
