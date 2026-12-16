using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Bewerbungsveranstaltung (Event.IsApplicationEvent): Die Anmeldung ist die Bewerbung um einen Platz. Sie belegt keinen, bis
// eine Bewerbung zugelassen ist; die Zulassung bestätigt das Ticket. Die Platzgrenze greift bei der Zulassung.
public class ApplicationEventTests
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:SiteUrl"] = "https://con.example" }).Build();

    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IEmailOutboxService outbox = Substitute.For<IEmailOutboxService>();
    private readonly IEmailConfigService rules = Substitute.For<IEmailConfigService>();
    private readonly IPermissionService permissions = Substitute.For<IPermissionService>();

    public ApplicationEventTests()
    {
        rules.GetRuleAsync(default!, default).ReturnsForAnyArgs(new EmailRule(true, false));
        permissions.IsAdmin(default!).ReturnsForAnyArgs(true);
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(true);
    }

    private RegistrationMailer Mailer() => new(db, Config, outbox, new EmailTemplateService(), rules);

    private CharacterApplicationsController Applications() => new(db, Config, outbox, new EmailTemplateService(),
        new FileStorageService(Config), rules, permissions, Mailer(), Substitute.For<IPaymentRecipientService>())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "orga@example.com")], "test")) },
        },
    };

    private RegistrationsController Registrations() => new(db, Config, outbox, new EmailTemplateService(), Substitute.For<IFileStorageService>(), rules,
        permissions, Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(), Mailer())
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    private (Event Ev, EventParticipantCategory Cat) SeedEvent(bool applicationEvent = true, int? places = 1, decimal price = 80)
    {
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "Spieler", Price = price, Count = places };
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Con", Slug = "con", IsPublished = true, IsApplicationEvent = applicationEvent,
            MaxApplicationsPerRegistration = 3, StartDate = DateTime.UtcNow.Date.AddDays(30), EndDate = DateTime.UtcNow.Date.AddDays(32),
            ParticipantCategories = [cat],
        };
        db.Add(ev);
        db.SaveChanges();
        return (ev, cat);
    }

    private (Registration Reg, CharacterApplication App) SeedApplicant(Event ev, EventParticipantCategory cat, string name, string status = "Pending")
    {
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = cat.Id, FirstName = name, LastName = "Muster", Email = $"{name.ToLowerInvariant()}@example.com",
            Address = "Weg 1", BirthDate = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc), CryptCode = Guid.NewGuid().ToString("N"), Status = status,
            ApplicationRequestedAt = DateTime.UtcNow,
        };
        // Ohne Charaktertyp: Die Bewerbung gilt der Teilnahme
        var app = new CharacterApplication { Id = Guid.NewGuid(), RegistrationId = reg.Id, Name = $"{name} Muster", Email = reg.Email, Description = "<p>Text</p>" };
        db.AddRange(reg, app);
        db.SaveChanges();
        return (reg, app);
    }

    private List<string> MailLabels() => outbox.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IEmailOutboxService.QueueAsync))
        .Select(c => (string)c.GetArguments()[3]!).ToList();

    private static string Code(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<ConflictObjectResult>(result).Value).GetProperty("code").GetString()!;

    [Fact]
    public async Task Accepting_alone_leaves_the_ticket_open()
    {
        var (ev, cat) = SeedEvent();
        var (reg, app) = SeedApplicant(ev, cat, "Mia");

        Assert.IsType<NoContentResult>(await Applications().Review(app.Id, new ReviewRequest("Accepted", null), default));

        Assert.Equal(("Accepted", false), (app.Status, app.IsAdmitted));
        Assert.Equal("Pending", reg.Status);
        Assert.Null(reg.ConfirmedAt);
        Assert.DoesNotContain(MailLabels(), l => l.StartsWith("Anmeldung bestätigt"));
    }

    [Theory]
    [InlineData(true)]   // annehmen und gleich zulassen
    [InlineData(false)]  // erst annehmen, später zulassen (Losung)
    public async Task Admission_confirms_the_ticket_and_sends_the_confirmation(bool inOneStep)
    {
        var (ev, cat) = SeedEvent();
        var (reg, app) = SeedApplicant(ev, cat, "Mia");

        if (inOneStep)
        {
            Assert.IsType<NoContentResult>(await Applications().Review(app.Id, new ReviewRequest("Accepted", null, Admit: true), default));
        }
        else
        {
            await Applications().Review(app.Id, new ReviewRequest("Accepted", null), default);
            Assert.IsType<NoContentResult>(await Applications().SetAdmission(app.Id, new AdmissionRequest(true), default));
        }

        Assert.True(app.IsAdmitted);
        Assert.Equal("Confirmed", reg.Status);
        Assert.NotNull(reg.ConfirmedAt);
        Assert.NotNull(reg.PaymentPeriodStartedAt);
        Assert.Single(MailLabels(), l => l.StartsWith("Anmeldung bestätigt"));
    }

    [Fact]
    public async Task Admission_of_a_free_ticket_marks_it_paid()
    {
        var (ev, cat) = SeedEvent(price: 0);
        var (reg, app) = SeedApplicant(ev, cat, "Mia");

        await Applications().Review(app.Id, new ReviewRequest("Accepted", null, Admit: true), default);

        Assert.Equal("Paid", reg.Status);
        Assert.Equal(0, reg.PaidAmount);
    }

    [Fact]
    public async Task Admission_is_refused_when_the_ticket_type_is_full()
    {
        var (ev, cat) = SeedEvent(places: 1);
        var (_, first) = SeedApplicant(ev, cat, "Mia");
        var (second, secondApp) = SeedApplicant(ev, cat, "Tom");
        await Applications().Review(first.Id, new ReviewRequest("Accepted", null, Admit: true), default);

        // Annehmen geht weiter, zulassen nicht mehr
        Assert.IsType<NoContentResult>(await Applications().Review(secondApp.Id, new ReviewRequest("Accepted", null), default));
        Assert.Equal("categoryFull", Code(await Applications().SetAdmission(secondApp.Id, new AdmissionRequest(true), default)));

        Assert.False(secondApp.IsAdmitted);
        Assert.Equal("Pending", second.Status);
    }

    [Fact]
    public async Task Revoking_the_admission_leaves_the_ticket_confirmed()
    {
        var (ev, cat) = SeedEvent();
        var (reg, app) = SeedApplicant(ev, cat, "Mia");
        await Applications().Review(app.Id, new ReviewRequest("Accepted", null, Admit: true), default);

        Assert.IsType<NoContentResult>(await Applications().SetAdmission(app.Id, new AdmissionRequest(false), default));

        Assert.False(app.IsAdmitted);
        Assert.Equal("Confirmed", reg.Status);
    }

    [Fact]
    public async Task Without_the_switch_admission_does_not_touch_the_ticket()
    {
        var (ev, cat) = SeedEvent(applicationEvent: false);
        var (reg, app) = SeedApplicant(ev, cat, "Mia");

        await Applications().Review(app.Id, new ReviewRequest("Accepted", null, Admit: true), default);

        Assert.True(app.IsAdmitted);
        Assert.Equal("Pending", reg.Status);
    }

    private static RegistrationRequest Form(EventParticipantCategory cat, string firstName) => new()
    {
        FirstName = firstName, LastName = "Muster", Email = $"{firstName.ToLowerInvariant()}@example.com", Address = "Weg 1",
        BirthDate = new DateTime(1990, 1, 1), ParticipantCategoryId = cat.Id, AgbAccepted = true,
    };

    [Fact]
    public async Task More_people_can_apply_than_there_are_places()
    {
        var (_, cat) = SeedEvent(places: 1);

        foreach (var name in new[] { "Mia", "Tom", "Ida" })
            Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(await Registrations().Register("con", Form(cat, name), null!, default)).StatusCode);

        var regs = await db.Registrations.ToListAsync();
        Assert.All(regs, r => Assert.Equal("Pending", r.Status));
        // Die Bewerbung gilt von Anfang an als angefordert (Marker und Filter im Ticketkontingent, "Meine Buchung")
        Assert.All(regs, r => Assert.NotNull(r.ApplicationRequestedAt));
        Assert.Equal(0, await db.Registrations.CountAsync(ApplicationEvents.OccupiesPlace(applicationEvent: true)));
    }

    [Fact]
    public async Task Without_the_switch_a_full_ticket_type_stays_closed()
    {
        var (_, cat) = SeedEvent(applicationEvent: false, places: 1);
        await Registrations().Register("con", Form(cat, "Mia"), null!, default);

        var result = await Registrations().Register("con", Form(cat, "Tom"), null!, default);

        Assert.Contains("sold_out", JsonSerializer.Serialize(Assert.IsType<ConflictObjectResult>(result).Value));
        Assert.Null((await db.Registrations.SingleAsync()).ApplicationRequestedAt);
    }

    [Fact]
    public async Task Confirming_by_hand_respects_the_places_too()
    {
        var (ev, cat) = SeedEvent(places: 1);
        SeedApplicant(ev, cat, "Mia", status: "Confirmed");
        var (second, _) = SeedApplicant(ev, cat, "Tom");
        // Kein Admin, kein Eventmanager: darf nicht überbuchen
        permissions.EventRightsAsync(default!, default, default).ReturnsForAnyArgs(EventRights.Tickets);

        var result = await Registrations().UpdateStatus("con", second.Id, new StatusRequest("Confirmed", null), default);

        Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Equal("Pending", second.Status);
    }

    [Theory]
    [InlineData("Pending", false, true)]
    [InlineData("Pending", true, false)]
    [InlineData("Confirmed", true, true)]
    [InlineData("Paid", true, true)]
    [InlineData("Waitlisted", true, false)]
    [InlineData("Cancelled", false, false)]
    public void Open_applications_do_not_take_a_place(string status, bool applicationEvent, bool occupies)
    {
        var reg = new Registration { Status = status };
        Assert.Equal(occupies, ApplicationEvents.OccupiesPlace(reg, applicationEvent));
        Assert.Equal(occupies, ApplicationEvents.OccupiesPlace(applicationEvent).Compile()(reg));
    }
}
