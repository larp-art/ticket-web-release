using System.Security.Claims;
using System.Xml.Linq;
using ClosedXML.Excel;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using LarpArt.Localization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Nachrichten gehen in der Sprache der Person raus (Registration.Language, ApplicationUser.Language), selbst gepflegte
// Inhalte darin übersetzt, wenn es eine Übersetzung gibt. Die Bezeichnung im Postausgang bleibt in der Sprache der Anfrage.
// Übersetzungen eigener Inhalte (TextCatalog.SetContent) sind globaler Zustand: deshalb in der Sammlung, die allein läuft.
[Collection(LanguageStateCollection.Name)]
public class RecipientLanguageTests : IDisposable
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:SiteUrl"] = "https://con.example" }).Build();

    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IEmailOutboxService outbox = Substitute.For<IEmailOutboxService>();
    private readonly IEmailConfigService rules = Substitute.For<IEmailConfigService>();
    private readonly IPaymentRecipientService recipients = Substitute.For<IPaymentRecipientService>();

    public RecipientLanguageTests()
    {
        rules.GetRuleAsync(default!, default).ReturnsForAnyArgs(new EmailRule(true, false));
        recipients.BuildPaymentRequestDataAsync(default, default).ReturnsForAnyArgs(new PaymentRequestData(
            "Zahlung {{veranstaltung}}", "Bitte überweise {{betrag}}.", "Verein e. V.", "DE00 1234 5678", "BICXXX", null,
            "Ticket {{ticketnummer}}", 14, "Danke!"));
    }

    public void Dispose()
    {
        TextCatalog.SetContent([]);
        db.Dispose();
    }

    private RegistrationMailer Mailer() => new(db, Config, outbox, new EmailTemplateService(), rules);

    private (Event Ev, EventParticipantCategory Cat) SeedEvent()
    {
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "Spieler", Price = 80 };
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Wintercon", TitleEn = "Winter Con", Description = "Drei Tage Schnee", DescriptionEn = "Three days of snow",
            Slug = "con", IsPublished = true, StartDate = DateTime.UtcNow.Date.AddDays(30), EndDate = DateTime.UtcNow.Date.AddDays(32),
            ParticipantCategories = [cat],
        };
        db.Add(ev);
        db.SaveChanges();
        return (ev, cat);
    }

    private Registration SeedRegistration(Event ev, EventParticipantCategory cat, string? language, string status = "Pending")
    {
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, Event = ev, ParticipantCategoryId = cat.Id, FirstName = "Mia", LastName = "Muster",
            Email = "mia@example.com", Address = "Weg 1", BirthDate = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CryptCode = "ABC123", Status = status, TicketNumber = 7, CreatedAt = DateTime.UtcNow, Language = language,
        };
        db.Add(reg);
        db.SaveChanges();
        return reg;
    }

    private List<(string Subject, string Html, string Label)> Mails() => outbox.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IEmailOutboxService.QueueAsync))
        .Select(c => ((string)c.GetArguments()[1]!, (string)c.GetArguments()[2]!, (string)c.GetArguments()[3]!)).ToList();

    // ── Sprache der Nachricht ────────────────────────────────────────────────

    [Fact]
    public async Task Confirmation_is_written_in_the_language_of_the_registration_and_labelled_in_the_language_of_the_request()
    {
        var (ev, cat) = SeedEvent();
        var reg = SeedRegistration(ev, cat, "en");

        await Mailer().QueueConfirmationEmailAsync(ev, reg, default);

        var mail = Assert.Single(Mails());
        string expected;
        using (L.Use("en")) expected = new EmailTemplateService().RegistrationConfirmation("Winter Con", "Mia", "ABC123", "", false, "", reg.CreatedAt, 7).Subject;
        Assert.Equal(expected, mail.Subject);
        Assert.Contains("Winter Con", mail.Html);
        Assert.DoesNotContain("Wintercon", mail.Html);
        Assert.Equal("Anmeldebestätigung — Mia Muster", mail.Label);
        // Danach gilt wieder die Sprache der Anfrage
        Assert.Equal("de", L.Language);
    }

    [Fact]
    public async Task A_registration_without_language_gets_the_default_language_even_when_staff_work_in_english()
    {
        var (ev, cat) = SeedEvent();
        var reg = SeedRegistration(ev, cat, language: null, status: "Paid");

        using (L.Use("en"))
            await Mailer().QueueStatusEmailAsync(reg, default);

        var mail = Assert.Single(Mails());
        Assert.Contains("Wintercon", mail.Subject);
        Assert.DoesNotContain("Payment received", mail.Subject);
        Assert.Equal("Status: Paid — Mia Muster", mail.Label);
    }

    [Fact]
    public async Task Confirmed_mail_and_payment_request_translate_names_and_template_texts()
    {
        TextCatalog.SetContent([
            ("en", "Spieler", "Player"),
            ("en", "Zahlung {{veranstaltung}}", "Payment {{veranstaltung}}"),
            ("en", "Bitte überweise {{betrag}}.", "Please transfer {{betrag}}."),
            ("en", "Ticket {{ticketnummer}}", "Ticket no. {{ticketnummer}}"),
            ("en", "Danke!", "Thank you!"),
        ]);
        var (ev, cat) = SeedEvent();
        var reg = SeedRegistration(ev, cat, "en", status: "Confirmed");

        await Mailer().QueueConfirmedEmailAsync(reg, recipients, default);

        var mails = Mails();
        Assert.Equal(2, mails.Count);
        Assert.Equal(["Anmeldung bestätigt — Mia Muster", "Zahlungsaufforderung — Mia Muster"], mails.Select(m => m.Label));
        var payment = mails[1];
        Assert.Equal("Payment Winter Con", payment.Subject);
        Assert.Contains("Player", payment.Html);
        Assert.DoesNotContain("Spieler", payment.Html);
        Assert.Contains("Please transfer", payment.Html);
        Assert.Contains("Ticket no. 7", payment.Html);
        Assert.Contains("Thank you!", payment.Html);
        Assert.Contains("Player", mails[0].Html);
    }

    [Fact]
    public async Task German_mails_stay_as_they_were_when_translations_exist()
    {
        TextCatalog.SetContent([("en", "Spieler", "Player"), ("en", "Bitte überweise {{betrag}}.", "Please transfer {{betrag}}.")]);
        var (ev, cat) = SeedEvent();
        var reg = SeedRegistration(ev, cat, "de", status: "Confirmed");

        using (L.Use("en"))
            await Mailer().QueueConfirmedEmailAsync(reg, recipients, default);

        var payment = Mails()[1];
        Assert.Equal("Zahlung Wintercon", payment.Subject);
        Assert.Contains("Spieler", payment.Html);
        Assert.Contains("Bitte überweise", payment.Html);
        Assert.Equal("Payment request — Mia Muster", payment.Label);
    }

    [Fact]
    public void Payment_request_helper_builds_the_price_lines_in_the_language_of_the_registration()
    {
        TextCatalog.SetContent([("en", "Spieler", "Player")]);
        var (ev, cat) = SeedEvent();
        var reg = SeedRegistration(ev, cat, "en", status: "Confirmed");
        var payment = new PaymentRequestData("", "", "Verein", "DE00", "BIC", null, null, 14, null);

        var mail = Mailer().PaymentRequestFor(reg, ev, "https://con.example/p", null, payment, null);

        Assert.Contains("Player", mail.HtmlBody);
        using (L.Use("en")) Assert.Equal(L.T("mail.payment.subject", ("eventTitle", "Winter Con")), mail.Subject);
    }

    // ── Übersetzte Inhalte ───────────────────────────────────────────────────

    [Fact]
    public void Event_title_uses_the_english_field_then_the_translation_then_the_original()
    {
        TextCatalog.SetContent([("en", "Sommercon", "Summer Con"), ("en", "Untertitel", "Subtitle")]);
        var both = new Event { Title = "Wintercon", TitleEn = "Winter Con", Description = "Schnee", DescriptionEn = "Snow", Subtitle = "Untertitel" };
        var translated = new Event { Title = "Sommercon", TitleEn = " " };
        var plain = new Event { Title = "Herbstcon" };

        Assert.Equal("Wintercon", EventText.Title(both));
        Assert.Equal("Schnee", EventText.Description(both));
        using (L.Use("en"))
        {
            Assert.Equal("Winter Con", EventText.Title(both));
            Assert.Equal("Snow", EventText.Description(both));
            Assert.Equal("Subtitle", EventText.Subtitle(both));
            Assert.Equal("Summer Con", EventText.Title(translated));
            Assert.Equal("Herbstcon", EventText.Title(plain));
            Assert.Equal("", EventText.Description(plain));
        }
    }

    [Fact]
    public void Price_lines_translate_ticket_type_addon_and_discount_names()
    {
        TextCatalog.SetContent([("en", "Spieler", "Player"), ("en", "Frühstück", "Breakfast"), ("en", "Helfer", "Helper"), ("en", "Verein", "Club")]);
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "Spieler", Price = 80 };
        var addon = new EventAdditionalBooking { Id = Guid.NewGuid(), Name = "Frühstück", Price = 10 };
        var ev = new Event { Id = Guid.NewGuid(), Title = "Con", ParticipantCategories = [cat], AdditionalBookings = [addon] };
        var reg = new Registration
        {
            ParticipantCategoryId = cat.Id, AdditionalBookingIdsJson = System.Text.Json.JsonSerializer.Serialize(new[] { addon.Id }),
            DiscountAmount = 5, DiscountLabel = "Helfer, Verein",
        };

        var german = RegistrationPricing.BuildPriceItems(reg, ev);
        Assert.Equal(["Spieler", "Frühstück", "Rabatt: Helfer, Verein"], german.Select(i => i.Name));

        using (L.Use("en"))
        {
            var english = RegistrationPricing.BuildPriceItems(reg, ev);
            Assert.Equal(["Player", "Breakfast", L.T("pricing.item.discountWithLabel", ("label", "Helper, Club"))], english.Select(i => i.Name));
            Assert.Equal(german.Select(i => i.Price), english.Select(i => i.Price));
        }
    }

    [Fact]
    public void Infomail_subject_and_placeholders_use_translations()
    {
        TextCatalog.SetContent([("en", "Letzte Infos zu {{veranstaltung}}", "Final details for {{veranstaltung}}"), ("en", "Spieler", "Player")]);
        var (ev, cat) = SeedEvent();
        var reg = SeedRegistration(ev, cat, "en");
        var ctx = new InfomailContext(reg, ev, cat, [], null);
        string Substitute(string html) => InfomailRenderer.SubstituteVariables(html, ctx, showCode: true);

        Assert.Equal("Letzte Infos zu Wintercon", InfomailRenderer.Subject("Letzte Infos zu {{veranstaltung}}", Substitute));
        Assert.Equal("Spieler", Substitute("{{tickettyp}}"));
        using (RegistrationMailer.LanguageOf(reg))
        {
            Assert.Equal("Final details for Winter Con", InfomailRenderer.Subject("Letzte Infos zu {{veranstaltung}}", Substitute));
            Assert.Equal("Player", Substitute("{{tickettyp}}"));
        }
    }

    // ── Gespeicherte Vorgaben: Standardsprache, egal wer klickt ──────────────

    [Fact]
    public void Locked_stage_label_is_stored_in_the_default_language()
    {
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "Spieler", Price = 80 };
        var stage = new PriceStage { EndsOn = PriceStages.Today().AddDays(10), Prices = { [cat.Id] = 60 } };
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Con", PaymentPolicy = PaymentPolicies.Stages, PriceStagesJson = PriceStages.ToJson([stage]),
            StartDate = DateTime.UtcNow.Date.AddDays(60), EndDate = DateTime.UtcNow.Date.AddDays(62), ParticipantCategories = [cat],
        };
        var reg = new Registration { ParticipantCategoryId = cat.Id, Status = "Confirmed", PaidAmount = 60 };

        using (L.Use("en"))
            PaymentStageLock.Apply(reg, ev, null, PriceStages.Today());

        Assert.Equal(60, reg.StagePriceLocked);
        Assert.Equal(L.T("pricing.stage.until", ("date", L.Date(stage.EndsOn))), reg.StageLockedLabel);
        Assert.StartsWith("Preisstufe bis", reg.StageLockedLabel);
    }

    [Fact]
    public void Transfer_note_is_stored_in_the_default_language()
    {
        var from = new Registration { FirstName = "Mia", LastName = "Alt", Email = "alt@example.com", Status = "Paid", PaidAmount = 80 };
        var to = new Registration { Id = Guid.NewGuid(), FirstName = "Tom", LastName = "Neu", Email = "neu@example.com", Language = "en" };

        using (L.Use("en"))
            TicketTransfers.Complete(from, to);

        Assert.Equal("Transferred", from.Status);
        Assert.Equal("Tom Neu <neu@example.com> · Zahlung 80,00 € übernommen", from.TransferNote);
    }

    // ── Sprache festhalten ───────────────────────────────────────────────────

    private RegistrationsController Registrations(bool admin = false)
    {
        var identity = admin
            ? new ClaimsIdentity([new Claim(ClaimTypes.Email, "orga@example.com"), new Claim(ClaimTypes.Role, "Admin")], "test")
            : new ClaimsIdentity();
        return new RegistrationsController(db, Config, outbox, new EmailTemplateService(), Substitute.For<IFileStorageService>(), rules,
            Substitute.For<IPermissionService>(), Substitute.For<IExportService>(), recipients, Mailer())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } },
        };
    }

    private static RegistrationRequest Form(EventParticipantCategory cat, string firstName, bool atDoor = false) => new()
    {
        FirstName = firstName, LastName = "Muster", Email = $"{firstName.ToLowerInvariant()}@example.com", Address = "Weg 1",
        BirthDate = new DateTime(1990, 1, 1), ParticipantCategoryId = cat.Id, AgbAccepted = true, AtDoor = atDoor,
    };

    [Fact]
    public async Task Registering_keeps_the_language_of_the_request_and_answers_in_it()
    {
        var (_, cat) = SeedEvent();

        using (L.Use("en"))
            Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(await Registrations().Register("con", Form(cat, "Emma"), null!, default)).StatusCode);
        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(await Registrations().Register("con", Form(cat, "Hans"), null!, default)).StatusCode);

        Assert.Equal("en", (await db.Registrations.SingleAsync(r => r.FirstName == "Emma")).Language);
        Assert.Equal("de", (await db.Registrations.SingleAsync(r => r.FirstName == "Hans")).Language);
        var mails = Mails();
        Assert.Contains("Winter Con", mails[0].Subject);
        Assert.Contains("Wintercon", mails[1].Subject);
    }

    [Fact]
    public async Task Registration_entered_by_staff_at_the_door_has_no_language_of_its_own()
    {
        var (_, cat) = SeedEvent();

        using (L.Use("en"))
            Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(await Registrations(admin: true).Register("con", Form(cat, "Otto", atDoor: true), null!, default)).StatusCode);

        var reg = await db.Registrations.SingleAsync();
        Assert.True(reg.CreatedAtDoor);
        Assert.Null(reg.Language);
        // Die Mail an die Person: Standardsprache, obwohl die Orga englisch arbeitet
        Assert.All(Mails(), m => Assert.Contains("Wintercon", m.Subject));
    }

    // ── Export und Feeds ─────────────────────────────────────────────────────

    [Fact]
    public async Task Excel_export_shows_the_status_as_a_label()
    {
        TextCatalog.SetContent([("en", "Spieler", "Player")]);
        var (ev, cat) = SeedEvent();
        SeedRegistration(ev, cat, null, status: "Confirmed");
        var export = new ExportService(db);

        string Cell(byte[] file, int column)
        {
            using var wb = new XLWorkbook(new MemoryStream(file));
            return wb.Worksheets.First().Cell(2, column).GetString();
        }

        var german = await export.ExportRegistrationsToExcelAsync(ev.Id);
        Assert.Equal("Bestätigt", Cell(german, 8));
        Assert.Equal("Spieler", Cell(german, 7));
        using (L.Use("en"))
        {
            var english = await export.ExportRegistrationsToExcelAsync(ev.Id);
            Assert.Equal(L.T("status.registration.Confirmed"), Cell(english, 8));
            Assert.Equal("Player", Cell(english, 7));
        }
    }

    [Fact]
    public async Task Feeds_use_the_english_title_and_description_when_asked_in_english()
    {
        SeedEvent();
        EventsController Events() => new(db, outbox, new EmailTemplateService(), Config, Substitute.For<IPermissionService>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

        async Task<XElement> ItemAsync() =>
            XDocument.Load(new MemoryStream(Assert.IsType<FileContentResult>(await Events().GetRssFeed(default)).FileContents)).Descendants("item").Single();
        async Task<string> CalendarAsync() =>
            System.Text.Encoding.UTF8.GetString(Assert.IsType<FileContentResult>(await Events().GetCalendar(default)).FileContents);

        var german = await ItemAsync();
        Assert.Equal("Wintercon", german.Element("title")!.Value);
        Assert.Contains("Drei Tage Schnee", german.Element("description")!.Value);
        Assert.Contains("SUMMARY:Wintercon", await CalendarAsync());

        using (L.Use("en"))
        {
            var english = await ItemAsync();
            Assert.Equal("Winter Con", english.Element("title")!.Value);
            Assert.Contains("Three days of snow", english.Element("description")!.Value);
            var calendar = await CalendarAsync();
            Assert.Contains("SUMMARY:Winter Con", calendar);
            Assert.Contains("Three days of snow", calendar);
        }
    }
}

// Sprache des Kontos: beim Anmelden gemerkt (nur wenn die Anfrage eine nennt) und über PUT api/auth/language gesetzt.
[Collection(LanguageStateCollection.Name)]
public class AccountLanguageTests : IDisposable
{
    private const string Password = "Richtig-Langes-Passwort-1";
    private readonly ServiceProvider services;
    private readonly IEmailOutboxService mail = Substitute.For<IEmailOutboxService>();

    public AccountLanguageTests()
    {
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddDataProtection();
        collection.AddHttpContextAccessor();
        var dbName = Guid.NewGuid().ToString();
        collection.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        collection.AddIdentity<ApplicationUser, IdentityRole<Guid>>().AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();
        services = collection.BuildServiceProvider();
    }

    public void Dispose() => services.Dispose();

    private UserManager<ApplicationUser> Users => services.CreateScope().ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    private async Task<ApplicationUser> CreateUserAsync(string? language = null)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "anna@example.org", Email = "anna@example.org", FirstName = "Anna", LastName = "Test", Language = language };
        Assert.True((await Users.CreateAsync(user, Password)).Succeeded);
        return user;
    }

    private async Task<string?> LanguageOfAsync(Guid id) => (await Users.FindByIdAsync(id.ToString()))!.Language;

    private AuthController Controller(ApplicationUser? signedIn = null, string? languageHeader = null)
    {
        var sp = services.CreateScope().ServiceProvider;
        var http = new DefaultHttpContext { RequestServices = sp };
        if (signedIn != null)
            http.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, signedIn.Id.ToString()), new Claim(ClaimTypes.Email, signedIn.Email!)], "test"));
        if (languageHeader != null) http.Request.Headers[RequestLanguageMiddleware.Header] = languageHeader;
        sp.GetRequiredService<IHttpContextAccessor>().HttpContext = http;

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:SiteUrl"] = "https://example.org", ["Jwt:Secret"] = new string('x', 64), ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test",
        }).Build();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<AppDbContext>();
        var twoFactor = new TwoFactorService(users, db, sp.GetRequiredService<IDataProtectionProvider>(),
            new MemoryCache(new MemoryCacheOptions()), mail, TimeProvider.System);
        return new AuthController(users, sp.GetRequiredService<SignInManager<ApplicationUser>>(), mail, db, twoFactor,
            new AuthTokenService(users, twoFactor, config), config, new LarpArt.Api.Telemetry.TelemetryRecorder(TimeProvider.System))
        { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Fact]
    public async Task Language_can_be_set_for_the_own_account()
    {
        var user = await CreateUserAsync();

        Assert.IsType<OkObjectResult>(await Controller(user).SetLanguage(new AccountLanguageRequest(" EN ")));

        Assert.Equal("en", await LanguageOfAsync(user.Id));
    }

    [Fact]
    public async Task Unknown_language_is_rejected_with_a_text_from_the_catalog()
    {
        var user = await CreateUserAsync("en");

        foreach (var language in new[] { "xx", "", null })
        {
            var result = Assert.IsType<BadRequestObjectResult>(await Controller(user).SetLanguage(new AccountLanguageRequest(language)));
            Assert.Contains("Diese Sprache gibt es hier nicht.", System.Text.Json.JsonSerializer.Serialize(result.Value));
        }

        Assert.Equal("en", await LanguageOfAsync(user.Id));
    }

    [Fact]
    public async Task Login_remembers_the_language_of_the_request()
    {
        var user = await CreateUserAsync();

        Assert.IsType<OkObjectResult>(await Controller(languageHeader: "en").Login(new LoginRequest("anna@example.org", Password), default));

        Assert.Equal("en", await LanguageOfAsync(user.Id));
    }

    [Fact]
    public async Task Login_without_a_language_keeps_the_one_of_the_account()
    {
        // Die Check-In-App schickt keine Sprache: die gemerkte bleibt
        var user = await CreateUserAsync("en");

        Assert.IsType<OkObjectResult>(await Controller().Login(new LoginRequest("anna@example.org", Password), default));
        Assert.IsType<OkObjectResult>(await Controller(languageHeader: "klingon").Login(new LoginRequest("anna@example.org", Password), default));

        Assert.Equal("en", await LanguageOfAsync(user.Id));
    }

    [Fact]
    public void Explicit_request_language_is_read_from_header_or_query()
    {
        static DefaultHttpContext Http(string? header, string? query = null)
        {
            var http = new DefaultHttpContext();
            if (header != null) http.Request.Headers[RequestLanguageMiddleware.Header] = header;
            if (query != null) http.Request.QueryString = new QueryString("?lang=" + query);
            return http;
        }

        Assert.Null(RequestLanguage.Explicit(null));
        Assert.Null(RequestLanguage.Explicit(Http(null)));
        Assert.Equal("en", RequestLanguage.Explicit(Http("en")));
        Assert.Equal("en", RequestLanguage.Explicit(Http("en-GB")));
        Assert.Equal("de", RequestLanguage.Explicit(Http("DE")));
        Assert.Equal("en", RequestLanguage.Explicit(Http(null, "en")));
        Assert.Null(RequestLanguage.Explicit(Http("fr")));
    }
}
