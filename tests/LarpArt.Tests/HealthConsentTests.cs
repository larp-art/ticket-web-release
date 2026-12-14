using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Einwilligung für Gesundheitsdaten am Feld „Wichtige Informationen“: nur wenn der Betreiber sie verlangt, nur mit
/// Angaben im Feld, mit Zeitpunkt und Wortlaut an der Anmeldung; die Orga ist ausgenommen.</summary>
public class HealthConsentTests
{
    private static AppDbContext CreateDb(bool enabled)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var ev = new Event { Id = Guid.NewGuid(), Title = "Con", Slug = "con", IsPublished = true,
            StartDate = DateTime.UtcNow.Date.AddDays(30), EndDate = DateTime.UtcNow.Date.AddDays(32) };
        db.Events.Add(ev);
        db.EventParticipantCategories.Add(new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 80m });
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), HealthConsentEnabled = enabled });
        db.SaveChanges();
        return db;
    }

    private static RegistrationsController Registrations(AppDbContext db, string? role = null)
    {
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        var user = role == null ? new ClaimsPrincipal(new ClaimsIdentity()) : new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));
        return new RegistrationsController(db, config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
            Substitute.For<IPermissionService>(), Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    private static RegistrationRequest Request(AppDbContext db, string? info, bool consent) => new()
    {
        FirstName = "Hanna", LastName = "Helfer", Email = $"{Guid.NewGuid():N}@example.com", Address = "Weg 1",
        BirthDate = new DateTime(1990, 1, 1), ParticipantCategoryId = db.EventParticipantCategories.Single().Id, AgbAccepted = true,
        ImportantInfo = info, HealthConsent = consent,
    };

    [Fact]
    public async Task Health_information_without_consent_is_rejected_when_the_operator_requires_it()
    {
        using var db = CreateDb(enabled: true);
        var result = await Registrations(db).Register("con", Request(db, "Erdnussallergie", consent: false), null!, default);

        var body = JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Equal(HealthConsent.ErrorCode, body.GetProperty("code").GetString());
        // Das Feld heißt im Formular „Deine Hinweise“ (public.registration.fields.yourNotes), so nennt es auch die Meldung
        Assert.Contains("Deine Hinweise", body.GetProperty("error").GetString());
        Assert.Empty(await db.Registrations.ToListAsync());
    }

    [Fact]
    public async Task Consent_is_stored_with_time_and_wording()
    {
        using var db = CreateDb(enabled: true);
        var before = DateTime.UtcNow;
        var result = await Registrations(db).Register("con", Request(db, "Erdnussallergie", consent: true), null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        var reg = await db.Registrations.SingleAsync();
        Assert.Equal("Erdnussallergie", reg.ImportantInfo);
        Assert.InRange(reg.HealthConsentAt!.Value, before, DateTime.UtcNow);
        Assert.Equal(HealthConsent.Text(), reg.HealthConsentText);
        Assert.StartsWith("Ich willige ein", reg.HealthConsentText);
    }

    [Fact]
    public async Task The_wording_is_stored_in_the_language_of_the_registration()
    {
        using var db = CreateDb(enabled: true);
        using (L.Use("en"))
            await Registrations(db).Register("con", Request(db, "Peanut allergy", consent: true), null!, default);

        Assert.StartsWith("I consent", (await db.Registrations.SingleAsync()).HealthConsentText);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("   ", false)]
    [InlineData(null, true)]      // Kästchen angekreuzt, aber nichts eingetragen: es gibt nichts, wozu eingewilligt wurde
    public async Task An_empty_field_needs_no_consent_and_records_none(string? info, bool consent)
    {
        using var db = CreateDb(enabled: true);
        var result = await Registrations(db).Register("con", Request(db, info, consent), null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        var reg = await db.Registrations.SingleAsync();
        Assert.Null(reg.HealthConsentAt);
        Assert.Null(reg.HealthConsentText);
    }

    // Führt eine Veranstaltung das Feld als Pflichtfeld, käme mit eingeschalteter Einwilligung niemand ohne Ankreuzen durch.
    // Der Wortlaut nennt die Einwilligung aber freiwillig. Deshalb ist das Feld dann nie Pflicht.
    [Fact]
    public async Task While_consent_is_required_the_field_is_never_mandatory()
    {
        using var db = CreateDb(enabled: true);
        db.Events.Single().RequiredFormFieldsJson = """["address","importantInfo"]""";
        await db.SaveChangesAsync();

        var result = await Registrations(db).Register("con", Request(db, null, consent: false), null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        var reg = await db.Registrations.SingleAsync();
        Assert.Null(reg.ImportantInfo);
        Assert.Null(reg.HealthConsentAt);
    }

    [Fact]
    public async Task Without_required_consent_the_mandatory_field_stays_mandatory()
    {
        using var db = CreateDb(enabled: false);
        db.Events.Single().RequiredFormFieldsJson = """["address","importantInfo"]""";
        await db.SaveChangesAsync();

        var result = await Registrations(db).Register("con", Request(db, null, consent: false), null!, default);

        var body = JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Contains("Wichtige Informationen", body.GetProperty("error").GetString());
        Assert.Empty(await db.Registrations.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Switched_off_the_form_works_as_before_and_records_nothing(bool consent)
    {
        using var db = CreateDb(enabled: false);
        var result = await Registrations(db).Register("con", Request(db, "Erdnussallergie", consent), null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        var reg = await db.Registrations.SingleAsync();
        Assert.Equal("Erdnussallergie", reg.ImportantInfo);
        Assert.Null(reg.HealthConsentAt);
    }

    [Fact]
    public async Task Staff_may_enter_information_without_the_checkbox()
    {
        using var db = CreateDb(enabled: true);
        var result = await Registrations(db, role: "Admin").Register("con", Request(db, "Erdnussallergie", consent: false), null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Null((await db.Registrations.SingleAsync()).HealthConsentAt);   // die Orga holt die Einwilligung selbst ein
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_form_gets_the_wording_only_when_consent_is_required(bool enabled)
    {
        using var db = CreateDb(enabled);
        var events = new EventsController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(),
            Substitute.For<IConfiguration>(), Substitute.For<IPermissionService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var result = (ObjectResult)await events.GetBySlug("con", Substitute.For<IAuthorizationService>(), null!, default);
        var text = JsonSerializer.SerializeToElement(result.Value).GetProperty("HealthConsentText");

        if (enabled) Assert.Equal(HealthConsent.Text(), text.GetString());
        else Assert.Equal(JsonValueKind.Null, text.ValueKind);
    }

    [Fact]
    public async Task The_legal_settings_switch_it_and_an_older_client_does_not_reset_it()
    {
        using var db = CreateDb(enabled: false);
        LegalController Legal() => new(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test")) },
            },
        };

        Assert.IsType<NoContentResult>(await Legal().Update(new LegalSettingsRequest(null, null, null, null, HealthConsentEnabled: true), default));
        Assert.True((await db.SiteSettings.SingleAsync()).HealthConsentEnabled);

        // Ältere Oberfläche schickt das Feld nicht mit
        Assert.IsType<NoContentResult>(await Legal().Update(new LegalSettingsRequest(null, null, null, "security@example.org"), default));
        Assert.True((await db.SiteSettings.SingleAsync()).HealthConsentEnabled);

        var admin = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await Legal().GetAdmin(default)).Value);
        Assert.True(admin.GetProperty("HealthConsentEnabled").GetBoolean());
        Assert.Equal(HealthConsent.Text(), admin.GetProperty("HealthConsentText").GetString());
        Assert.True(admin.GetProperty("Features").GetProperty("HealthData").GetBoolean());   // Datenschutz-Baustein erscheint

        Assert.IsType<NoContentResult>(await Legal().Update(new LegalSettingsRequest(null, null, null, null, HealthConsentEnabled: false), default));
        Assert.False((await db.SiteSettings.SingleAsync()).HealthConsentEnabled);
    }

    [Fact]
    public void Wording_exists_in_both_languages_and_differs()
    {
        var de = L.In("de", HealthConsent.TextKey);
        var en = L.In("en", HealthConsent.TextKey);
        Assert.NotEqual(HealthConsent.TextKey, de);
        Assert.NotEqual(HealthConsent.TextKey, en);
        Assert.NotEqual(de, en);
        Assert.Contains("widerrufen", de);
        Assert.Contains("withdraw", en);
    }
}
