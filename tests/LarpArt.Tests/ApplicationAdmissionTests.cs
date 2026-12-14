using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Mehrere Bewerbungen je Anmeldung können angenommen sein, zugelassen ist höchstens eine. Erst sie bestimmt den Charaktertyp.
public class ApplicationAdmissionTests
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:SiteUrl"] = "https://con.example" }).Build();

    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IEmailOutboxService outbox = Substitute.For<IEmailOutboxService>();
    private readonly IEmailConfigService rules = Substitute.For<IEmailConfigService>();
    private readonly IPermissionService permissions = Substitute.For<IPermissionService>();

    public ApplicationAdmissionTests()
    {
        rules.GetRuleAsync(default!, default).ReturnsForAnyArgs(new EmailRule(true, false));
        permissions.IsAdmin(default!).ReturnsForAnyArgs(true);
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(true);
    }

    private CharacterApplicationsController Controller(AppDbContext? context = null) => new(context ?? db, Config, outbox,
        new EmailTemplateService(), new FileStorageService(Config), rules, permissions,
        new LarpArt.Api.Services.RegistrationMailer(context ?? db, Config, outbox, new EmailTemplateService(), rules), Substitute.For<IPaymentRecipientService>())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "orga@example.com")], "test")) },
        },
    };

    private static (Registration Reg, CharacterApplication Hexer, CharacterApplication Adel) Seed(AppDbContext context)
    {
        var category = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "Spieler" };
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Con", Slug = $"con-{Guid.NewGuid():N}", MaxApplicationsPerRegistration = 3,
            StartDate = DateTime.UtcNow.AddDays(30), EndDate = DateTime.UtcNow.AddDays(32), ParticipantCategories = [category],
        };
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = category.Id, FirstName = "Mia", LastName = "Muster", Email = "mia@example.com",
            Address = "Weg 1", BirthDate = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc), CryptCode = "TESTCODE", Status = "Confirmed", CharacterType = "Dorfvolk",
        };
        CharacterApplication App(string type) => new()
        {
            Id = Guid.NewGuid(), RegistrationId = reg.Id, Name = "Mia Muster", Email = reg.Email, CharacterType = type, Title = $"{type}-Titel", Description = "<p>Text</p>",
        };
        var (hexer, adel) = (App("Hexer"), App("Adel"));
        context.AddRange(ev, reg, hexer, adel);
        context.SaveChanges();
        return (reg, hexer, adel);
    }

    private static string Code(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<ConflictObjectResult>(result).Value).GetProperty("code").GetString()!;

    private Task<IActionResult> Decide(CharacterApplication app, string decision, bool admit = false) =>
        Controller().Review(app.Id, new ReviewRequest(decision, null, admit), default);

    private Task<IActionResult> Admission(CharacterApplication app, bool admitted) =>
        Controller().SetAdmission(app.Id, new AdmissionRequest(admitted), default);

    private List<(string Html, string Label, string Type)> Mails() => outbox.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IEmailOutboxService.QueueAsync))
        .Select(c => c.GetArguments()).Select(a => ((string)a[2]!, (string)a[3]!, (string)a[5]!)).ToList();

    [Fact]
    public async Task Several_can_be_accepted_and_the_character_type_stays()
    {
        var (reg, hexer, adel) = Seed(db);

        Assert.IsType<NoContentResult>(await Decide(hexer, "Accepted"));
        Assert.IsType<NoContentResult>(await Decide(adel, "Accepted"));

        Assert.All([hexer, adel], a => Assert.Equal(("Accepted", false), (a.Status, a.IsAdmitted)));
        Assert.Equal("Dorfvolk", reg.CharacterType);
        Assert.Empty(db.RegistrationCharacterChanges);
        Assert.All(Mails(), m => Assert.Contains("Zulassung ist noch offen", m.Html));
        // Je Bewerbung eine eigene Art, sonst ersetzt die zweite Mail eine fehlgeschlagene erste
        Assert.Equal([$"ApplicationDecision:{hexer.Id}", $"ApplicationDecision:{adel.Id}"], Mails().Select(m => m.Type));
    }

    // Ablauf nach der Losung: Hexer nicht gezogen, bleibt offen, eine andere Rolle wird zugelassen
    [Fact]
    public async Task Only_one_is_admitted_and_sets_the_character_type_the_others_stay_open()
    {
        var (reg, hexer, adel) = Seed(db);
        await Decide(hexer, "Accepted");
        await Decide(adel, "Accepted");
        outbox.ClearReceivedCalls();

        Assert.IsType<NoContentResult>(await Admission(adel, true));

        Assert.Equal((true, "Adel"), (adel.IsAdmitted, reg.CharacterType));
        Assert.Equal(("Accepted", false), (hexer.Status, hexer.IsAdmitted));
        Assert.Contains(db.RegistrationCharacterChanges, c => c.Field == "type" && c.OldValue == "Dorfvolk" && c.NewValue == "Adel");
        var mail = Assert.Single(Mails());
        Assert.Equal("Bewerbung: Zugelassen — Mia Muster", mail.Label);
        Assert.Contains("„Adel-Titel“", mail.Html);
        await rules.Received().GetRuleAsync("ApplicationDecision:Admitted", Arg.Any<CancellationToken>());

        // Zweimal geklickt: nichts passiert
        Assert.IsType<NoContentResult>(await Admission(adel, true));
        Assert.Equal("otherAdmitted", Code(await Admission(hexer, true)));
        Assert.False(hexer.IsAdmitted);
        Assert.Equal("Adel", reg.CharacterType);
        Assert.Single(Mails());
    }

    [Fact]
    public async Task Revoking_keeps_acceptance_and_type_without_mail_then_another_can_be_admitted()
    {
        var (reg, hexer, adel) = Seed(db);
        await Decide(hexer, "Accepted", admit: true);
        await Decide(adel, "Accepted");
        outbox.ClearReceivedCalls();

        Assert.IsType<NoContentResult>(await Admission(hexer, false));
        Assert.Equal(("Accepted", false, "Hexer"), (hexer.Status, hexer.IsAdmitted, reg.CharacterType));
        Assert.Empty(Mails());

        Assert.IsType<NoContentResult>(await Admission(adel, true));
        Assert.Equal((false, true, "Adel"), (hexer.IsAdmitted, adel.IsAdmitted, reg.CharacterType));
    }

    [Fact]
    public async Task Accept_and_admit_in_one_step_sends_one_mail_and_changes_nothing_if_another_is_admitted()
    {
        var (reg, hexer, adel) = Seed(db);

        Assert.IsType<NoContentResult>(await Decide(hexer, "Accepted", admit: true));
        Assert.Equal(("Accepted", true, "Hexer"), (hexer.Status, hexer.IsAdmitted, reg.CharacterType));
        var mail = Assert.Single(Mails());
        Assert.Equal("Bewerbung: Angenommen und zugelassen — Mia Muster", mail.Label);
        Assert.Contains("Mit ihm nimmst du an der Veranstaltung teil", mail.Html);

        // Auch die Zusage entfällt, es geht nur ganz oder gar nicht
        Assert.Equal("otherAdmitted", Code(await Decide(adel, "Accepted", admit: true)));
        Assert.Equal(("Pending", false, "Hexer"), (adel.Status, adel.IsAdmitted, reg.CharacterType));
        Assert.Single(Mails());
        // Nur annehmen geht weiterhin
        Assert.IsType<NoContentResult>(await Decide(adel, "Accepted"));
        Assert.Equal("Hexer", reg.CharacterType);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Rejected")]
    public async Task Reset_and_rejection_remove_the_admission(string decision)
    {
        var (_, hexer, _) = Seed(db);
        await Decide(hexer, "Accepted", admit: true);

        Assert.IsType<NoContentResult>(await Decide(hexer, decision));

        Assert.Equal((decision, false), (hexer.Status, hexer.IsAdmitted));
    }

    [Fact]
    public async Task Only_accepted_applications_of_active_bookings_can_be_admitted()
    {
        var (reg, hexer, adel) = Seed(db);
        Assert.Equal("notAccepted", Code(await Admission(hexer, true)));
        Assert.IsType<BadRequestObjectResult>(await Decide(hexer, "Rejected", admit: true));
        Assert.Equal("Pending", hexer.Status);

        await Decide(hexer, "Accepted");
        foreach (var status in new[] { "Cancelled", "Transferred" })
        {
            reg.Status = status;
            db.SaveChanges();
            Assert.Equal("booking_inactive", Code(await Admission(hexer, true)));
            Assert.Equal("booking_inactive", Code(await Decide(adel, "Accepted", admit: true)));
        }
        (reg.Status, reg.IsDeleted) = ("Confirmed", true);
        db.SaveChanges();
        Assert.Equal("booking_inactive", Code(await Admission(hexer, true)));
        Assert.Equal((false, "Pending", "Dorfvolk"), (hexer.IsAdmitted, adel.Status, reg.CharacterType));

        // Eine bestehende Zulassung lässt sich auch bei stornierten Buchungen zurücknehmen
        (reg.Status, reg.IsDeleted, hexer.IsAdmitted) = ("Cancelled", false, true);
        db.SaveChanges();
        Assert.IsType<NoContentResult>(await Admission(hexer, false));

        // Sehr alte Bewerbung ohne Anmeldung: annehmen ja, zulassen nein, und die Mail sagt nichts dazu
        var old = new CharacterApplication { Id = Guid.NewGuid(), Name = "Alt", Email = "alt@example.com", CharacterType = "Hexer" };
        db.Add(old);
        db.SaveChanges();
        outbox.ClearReceivedCalls();
        Assert.IsType<NoContentResult>(await Decide(old, "Accepted"));
        Assert.Equal("noBooking", Code(await Admission(old, true)));
        Assert.DoesNotContain("Zulassung", Assert.Single(Mails()).Html);
    }

    [Fact]
    public async Task Without_permission_nothing_changes()
    {
        var (_, hexer, adel) = Seed(db);
        await Decide(hexer, "Accepted");
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(false);

        Assert.IsType<ForbidResult>(await Admission(hexer, true));
        Assert.IsType<ForbidResult>(await Decide(adel, "Accepted", admit: true));
        Assert.IsType<NotFoundResult>(await Controller().SetAdmission(Guid.NewGuid(), new AdmissionRequest(true), default));

        Assert.False(hexer.IsAdmitted);
        Assert.Equal("Pending", adel.Status);
    }

    [Fact]
    public async Task Participants_can_apply_until_one_is_admitted()
    {
        var (_, hexer, adel) = Seed(db);
        await Decide(hexer, "Accepted");
        var request = new CharacterApplicationRequest { Email = "mia@example.com", Code = "TESTCODE", CharacterType = "Magier", Description = "<p>Noch eine</p>" };

        // Eine Zusage mit offener Zulassung sperrt nichts: neu einreichen und in Prüfung ändern geht, die angenommene bleibt
        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(await Controller().Submit(request, default)).StatusCode);
        request.ApplicationId = adel.Id;
        Assert.IsType<OkObjectResult>(await Controller().Submit(request, default));
        request.ApplicationId = hexer.Id;
        Assert.Equal("applicationDecided", Code(await Controller().Submit(request, default)));

        await Admission(hexer, true);
        request.ApplicationId = adel.Id;
        Assert.Equal("applicationAdmitted", Code(await Controller().Submit(request, default)));
        request.ApplicationId = null;
        Assert.Equal("applicationAdmitted", Code(await Controller().Submit(request, default)));
        Assert.Equal(3, db.CharacterApplications.Count());
    }

    [Fact]
    public async Task Admitted_one_is_shown_first_and_the_detail_page_knows_about_it()
    {
        var (reg, hexer, adel) = Seed(db);
        (hexer.CreatedAt, adel.CreatedAt) = (DateTime.UtcNow.AddDays(-1), DateTime.UtcNow);
        db.SaveChanges();
        await Decide(hexer, "Accepted");
        await Decide(adel, "Accepted");
        await Admission(hexer, true);

        var portal = new TicketPortalController(db, Config, Substitute.For<IEmailService>(), outbox, new EmailTemplateService(), rules, Substitute.For<IPaymentRecipientService>());
        var character = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await portal.GetCharacter(reg.Email, reg.CryptCode!, default)).Value);
        Assert.False(character.GetProperty("Open").GetBoolean());
        JsonElement Detail(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value);
        Assert.True(Detail(await Controller().GetById(adel.Id, default)).GetProperty("OtherAdmitted").GetBoolean());
        var detail = Detail(await Controller().GetById(hexer.Id, default));
        Assert.True(detail.GetProperty("IsAdmitted").GetBoolean());
        Assert.False(detail.GetProperty("OtherAdmitted").GetBoolean());

        db.CharacterTypeOptions.Add(new CharacterTypeOption { Id = Guid.NewGuid(), Name = "Hexer", RequiresApplication = true });
        db.SaveChanges();
        var mailer = new LarpArt.Api.Services.RegistrationMailer(db, Config, outbox, new EmailTemplateService(), rules);
        Assert.Equal("✓ Zugelassen", await mailer.GetApplicationStatusLabelAsync(reg, default));
        await Admission(hexer, false);
        Assert.Equal("✓ Angenommen, Zulassung offen", await mailer.GetApplicationStatusLabelAsync(reg, default));
    }

    [Fact]
    public void Admission_mail_escapes_names()
    {
        var html = new EmailTemplateService().ApplicationAdmitted("<b>Mia</b>", "<i>Titel</i>", "<u>Hexer</u>", "https://con.example/?a=1&b=2").HtmlBody;
        Assert.DoesNotContain("<b>Mia", html);
        Assert.DoesNotContain("<i>Titel", html);
        Assert.DoesNotContain("<u>Hexer", html);
        Assert.Contains("a=1&amp;b=2", html);
    }

    // ── Echte Postgres ──

    [PostgresFact]
    public async Task Postgres_parallel_admissions_let_only_one_through()
    {
        await using var pg = await PostgresTestDb.CreateAsync();
        for (var round = 0; round < 5; round++)
        {
            Registration reg;
            CharacterApplication[] apps;
            await using (var context = pg.Open())
            {
                (reg, var hexer, var adel) = Seed(context);
                hexer.Accept();
                apps = [hexer, adel];
                await context.SaveChangesAsync();
            }
            // Eine wird nur zugelassen, die andere gleichzeitig angenommen und zugelassen
            async Task<IActionResult> Run(int i)
            {
                await using var context = pg.Open();
                return i == 0
                    ? await Controller(context).SetAdmission(apps[0].Id, new AdmissionRequest(true), default)
                    : await Controller(context).Review(apps[1].Id, new ReviewRequest("Accepted", null, true), default);
            }
            var results = await Task.WhenAll(Task.Run(() => Run(0)), Task.Run(() => Run(1)));

            Assert.Single(results, r => r is NoContentResult);
            Assert.Equal("otherAdmitted", Code(Assert.Single(results, r => r is not NoContentResult)));
            await using var check = pg.Open();
            var admitted = Assert.Single(await check.CharacterApplications.Where(a => a.RegistrationId == reg.Id && a.IsAdmitted).ToListAsync());
            Assert.Equal(admitted.CharacterType, (await check.Registrations.SingleAsync(r => r.Id == reg.Id)).CharacterType);
        }
    }

    [PostgresFact]
    public async Task Postgres_database_refuses_two_admitted_or_an_undecided_one()
    {
        await using var pg = await PostgresTestDb.CreateAsync();
        await using var context = pg.Open();
        var (reg, hexer, adel) = Seed(context);
        Task<int> Set(CharacterApplication app, string status) =>
            context.Database.ExecuteSqlAsync($"""UPDATE "CharacterApplications" SET "Status" = {status}, "IsAdmitted" = true WHERE "Id" = {app.Id}""");

        Assert.Contains("CK_CharacterApplications_Admitted", (await Assert.ThrowsAsync<Npgsql.PostgresException>(() => Set(hexer, "Pending"))).Message);
        await Set(hexer, "Accepted");
        Assert.Contains("IX_CharacterApplications_Admitted", (await Assert.ThrowsAsync<Npgsql.PostgresException>(() => Set(adel, "Accepted"))).Message);
    }

    [PostgresFact]
    public async Task Postgres_migration_admits_single_acceptances_only()
    {
        await using var pg = await PostgresTestDb.CreateAsync();
        await using var context = pg.Open();
        var (_, single, rejected) = Seed(context);
        var (_, first, second) = Seed(context);
        var old = new CharacterApplication { Id = Guid.NewGuid(), Name = "Alt", Email = "alt@example.com" };
        context.Add(old);
        rejected.Reject();
        foreach (var app in new[] { single, first, second, old }) app.Accept();
        await context.SaveChangesAsync();

        // Zurück auf den Stand davor und wieder vor, wie beim Update einer Instanz
        var all = context.Database.GetMigrations().ToList();
        var index = all.FindIndex(m => m.EndsWith("_ApplicationAdmission"));
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(all[index - 1]);
        await migrator.MigrateAsync();

        await using var check = pg.Open();
        Assert.Equal([single.Id], await check.CharacterApplications.Where(a => a.IsAdmitted).Select(a => a.Id).ToListAsync());
        Assert.Equal(4, await check.CharacterApplications.CountAsync(a => a.Status == "Accepted"));
    }
}
