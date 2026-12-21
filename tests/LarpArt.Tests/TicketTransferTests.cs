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

// Ticketübertragung per Formular: Anfrage auf "Meine Buchung" → Link an die Ersatzperson → Anmeldeformular im
// Übernahme-Modus. Ticketart und E-Mail fest, Zahlung und Zusatzbuchungen gehen mit, Rabatte nicht; mit Freigabe erst
// beim Bestätigen durch die Orga.
public class TicketTransferTests
{
    const string OldMail = "max@example.com";
    const string NewMail = "erika@example.com";

    static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    static CancellationPolicy Policy(bool approval = false) => new()
    {
        Transfer = new CancellationStage { Enabled = true }, TransferNeedsApproval = approval,
    };

    sealed record Setup(Event Ev, EventParticipantCategory Cat, EventAdditionalBooking Addon, Registration Old, string Token);

    // Altes Ticket: 80 € + Zusatzbuchung 20 €, Rabatt 30 €, 70 € gezahlt (= bezahlt), Übertragung an Erika angefragt
    static async Task<Setup> Seed(AppDbContext db, bool approval = false, int eventInDays = 60)
    {
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), CancellationPolicyJson = Policy(approval).ToJson(), EmailFrom = "orga@example.com" });
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true,
            StartDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(eventInDays), DateTimeKind.Utc), EndDate = DateTime.UtcNow.Date.AddDays(eventInDays + 2),
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80, Count = 1 };
        var addon = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Zelt", Price = 20 };
        ev.ParticipantCategories.Add(cat);
        ev.AdditionalBookings.Add(addon);
        db.Events.Add(ev);
        var token = PersonalDataExport.NewToken();
        var old = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = OldMail, CryptCode = "ALTCODE1",
            ParticipantCategoryId = cat.Id, Status = "Paid", PaidAmount = 70, TicketNumber = 7, CreatedAt = DateTime.UtcNow.AddDays(-10),
            AdditionalBookingIdsJson = JsonSerializer.Serialize(new[] { addon.Id }),
            TransferTokenHash = PersonalDataExport.HashToken(token), TransferRequestName = "Erika Muster", TransferRequestEmail = NewMail,
            TransferRequestedAt = DateTime.UtcNow, PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-30),
        };
        db.Registrations.Add(old);
        db.RegistrationDiscounts.Add(new RegistrationDiscount { Id = Guid.NewGuid(), RegistrationId = old.Id, Label = "Helfer", Amount = 30, CreatedAt = DateTime.UtcNow });
        RegistrationPricing.SyncDiscountTotal(old, [new RegistrationDiscount { Amount = 30 }]);
        await db.SaveChangesAsync();
        return new Setup(ev, cat, addon, old, token);
    }

    static (RegistrationsController ctrl, IEmailOutboxService outbox) Registrations(AppDbContext db)
    {
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        var permissions = Substitute.For<IPermissionService>();
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(true);
        var ctrl = new RegistrationsController(db, config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
            permissions, Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        return (ctrl, outbox);
    }

    static TicketPortalController Portal(AppDbContext db) => new(db, Substitute.For<IConfiguration>(), Substitute.For<IEmailService>(),
        Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(),
        Substitute.For<IPaymentRecipientService>())
    { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    // Formular der Ersatzperson: Ticketart/E-Mail/Zusatzbuchungen/Rabatte im Request werden ignoriert
    static RegistrationRequest Form(Setup s, string? token = null) => new()
    {
        FirstName = "Erika", LastName = "Muster-Neu", Email = "andere@example.com", Address = "Gasse 2",
        BirthDate = new DateTime(1995, 5, 5), ParticipantCategoryId = Guid.NewGuid(), AgbAccepted = true,
        AdditionalBookingIds = [], DiscountOptionIds = [Guid.NewGuid()], TransferToken = token ?? s.Token,
    };

    static Registration NewTicket(AppDbContext db) => db.Registrations.Single(r => r.Email == NewMail);

    [Fact]
    public async Task Info_PrefillsFromRequest()
    {
        using var db = CreateDb();
        var s = await Seed(db);

        var ok = Assert.IsType<OkObjectResult>(await Portal(db).GetTransferInfo(new TransferInfoRequest(s.Token), default));
        var info = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value)).RootElement;
        Assert.Equal("Erika", info.GetProperty("FirstName").GetString());
        Assert.Equal("Muster", info.GetProperty("LastName").GetString());
        Assert.Equal(NewMail, info.GetProperty("Email").GetString());
        Assert.Equal("Spieler", info.GetProperty("CategoryName").GetString());
        Assert.False(info.GetProperty("NeedsApproval").GetBoolean());

        Assert.IsType<NotFoundObjectResult>(await Portal(db).GetTransferInfo(new TransferInfoRequest("falsch"), default));
    }

    [Fact]
    public async Task Takeover_WithoutApproval_MovesPaymentAndAddons_DropsDiscounts()
    {
        using var db = CreateDb();
        var s = await Seed(db);
        var (ctrl, outbox) = Registrations(db);

        var result = await ctrl.Register("testcon", Form(s), null!, default);

        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(result).StatusCode);
        var created = NewTicket(db);
        var old = db.Registrations.Single(r => r.Id == s.Old.Id);
        Assert.Equal(s.Cat.Id, created.ParticipantCategoryId);               // Ticketart fest
        Assert.Equal("Muster-Neu", created.LastName);                         // Name änderbar
        Assert.Equal(70m, created.PaidAmount);                                // Zahlung übernommen
        Assert.Equal(old.AdditionalBookingIdsJson, created.AdditionalBookingIdsJson); // Zusatzbuchung übernommen
        Assert.Empty(db.RegistrationDiscounts.Where(d => d.RegistrationId == created.Id)); // Rabatt nicht
        Assert.Equal("PartialPayment", created.Status);                       // 100 € Preis ohne Rabatt, 70 € gezahlt
        Assert.Equal(s.Old.Id, created.TransferredFromId);
        Assert.Equal("Transferred", old.Status);
        Assert.Equal(created.Id, old.TransferredToId);
        Assert.Null(old.TransferTokenHash);
        Assert.Null(old.PaidAmount);                                          // Zahlung liegt jetzt nur am neuen Ticket
        Assert.Contains("Zahlung 70,00 € übernommen", old.TransferNote);
        // Zahlungsfrist ab der Übernahme, nicht die des alten Tickets (das war seit 30 Tagen zur Zahlung aufgefordert)
        Assert.True(created.PaymentPeriodStartedAt > DateTime.UtcNow.AddMinutes(-5));
        await outbox.Received().QueueAsync("orga@example.com", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            created.Id, "TransferNotice", true, Arg.Any<CancellationToken>());
        await outbox.Received().QueueAsync(OldMail, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            old.Id, "TransferDone", true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Takeover_IgnoresFullCategory()
    {
        using var db = CreateDb();
        var s = await Seed(db);   // Kategorie hat genau 1 Platz, den das alte Ticket belegt

        Assert.Equal(StatusCodes.Status201Created,
            Assert.IsType<ObjectResult>(await Registrations(db).ctrl.Register("testcon", Form(s), null!, default)).StatusCode);
    }

    [Fact]
    public async Task Takeover_LinkWorksOnlyOnce()
    {
        using var db = CreateDb();
        var s = await Seed(db);
        await Registrations(db).ctrl.Register("testcon", Form(s), null!, default);

        var second = await Registrations(db).ctrl.Register("testcon", Form(s), null!, default);
        Assert.IsType<BadRequestObjectResult>(second);
        Assert.Single(db.Registrations.Where(r => r.Email == NewMail));
    }

    [Fact]
    public async Task Takeover_AfterTransferStageEnded_IsRejected()
    {
        using var db = CreateDb();
        var s = await Seed(db, eventInDays: -1);   // Veranstaltung hat schon begonnen

        Assert.IsType<ConflictObjectResult>(await Registrations(db).ctrl.Register("testcon", Form(s), null!, default));
        Assert.Equal("Paid", db.Registrations.Single(r => r.Id == s.Old.Id).Status);
    }

    [Fact]
    public async Task Takeover_WithApproval_WaitsForOrga_ThenCompletesOnConfirm()
    {
        using var db = CreateDb();
        var s = await Seed(db, approval: true);
        var (ctrl, _) = Registrations(db);

        await ctrl.Register("testcon", Form(s), null!, default);
        var created = NewTicket(db);
        Assert.Equal("Pending", created.Status);
        Assert.Null(created.PaidAmount);
        Assert.Equal("Paid", db.Registrations.Single(r => r.Id == s.Old.Id).Status);   // altes Ticket gilt noch

        // Meine Buchung des alten Tickets zeigt die wartende Übernahme
        var booking = Assert.IsType<OkObjectResult>(await Portal(db).GetMyBooking(OldMail, "ALTCODE1", default));
        Assert.Contains("Erika", JsonSerializer.Serialize(booking.Value));

        Assert.IsType<NoContentResult>(await Registrations(db).ctrl.UpdateStatus("testcon", created.Id, new StatusRequest("Confirmed"), default));
        created = NewTicket(db);
        var old = db.Registrations.Single(r => r.Id == s.Old.Id);
        Assert.Equal(70m, created.PaidAmount);
        Assert.Equal("PartialPayment", created.Status);
        Assert.Equal("Transferred", old.Status);
        Assert.Equal(created.Id, old.TransferredToId);
    }

    [Fact]
    public async Task Withdraw_InvalidatesLink()
    {
        using var db = CreateDb();
        var s = await Seed(db);

        Assert.IsType<NoContentResult>(await Portal(db).WithdrawTransferRequest(new PaymentDataRequestBody(OldMail, "ALTCODE1"), default));

        Assert.IsType<BadRequestObjectResult>(await Registrations(db).ctrl.Register("testcon", Form(s), null!, default));
        Assert.Null(db.Registrations.Single(r => r.Id == s.Old.Id).TransferRequestName);
    }

    [Fact]
    public async Task Orga_ResendsLink_OldLinkInvalid()
    {
        using var db = CreateDb();
        var s = await Seed(db);
        var mail = Substitute.For<IEmailService>();

        Assert.IsType<NoContentResult>(await Registrations(db).ctrl.ResendTransferLink("testcon", s.Old.Id, mail, default));

        await mail.Received(1).SendAsync(NewMail, Arg.Any<string>(), Arg.Is<string>(h => h.Contains("/uebernahme#")),
            Arg.Any<CancellationToken>(), Arg.Any<Guid?>());
        Assert.IsType<BadRequestObjectResult>(await Registrations(db).ctrl.Register("testcon", Form(s), null!, default));
    }

    [Fact]
    public async Task FailedMail_KeepsThePreviousRequestAndItsLink()
    {
        using var db = CreateDb();
        var s = await Seed(db);
        var mail = Substitute.For<IEmailService>();
        mail.SendAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(
            Task.FromException(new EmailSendException(EmailFailure.Server, "Testfehler")));
        var portal = new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, Substitute.For<IEmailOutboxService>(),
            Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>());

        var request = await portal.UpdateBookingStatus(new UpdateBookingStatusRequest(OldMail, "ALTCODE1", "Transferred",
            TransferName: "Neue Person", TransferEmail: "neu@example.com"), default);
        var resend = await Registrations(db).ctrl.ResendTransferLink("testcon", s.Old.Id, mail, default);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<ObjectResult>(request).StatusCode);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<ObjectResult>(resend).StatusCode);
        Assert.Contains("Testfehler", JsonSerializer.Serialize(((ObjectResult)resend).Value));
        var reg = db.Registrations.AsNoTracking().Single(r => r.Id == s.Old.Id);
        Assert.Equal(("Erika Muster", NewMail), (reg.TransferRequestName, reg.TransferRequestEmail));
        Assert.All(db.EmailOutbox, e => Assert.Equal(("Failed", true), (e.Status, e.NoResend)));
        Assert.IsType<OkObjectResult>(await Portal(db).GetTransferInfo(new TransferInfoRequest(s.Token), default));
    }

    // Während des Versands ist die Anmeldung nicht gesperrt. Was in der Zeit passiert (hier über eine zweite Verbindung), bleibt,
    // auch wenn die Mail danach scheitert. Echte Postgres: Wäre die Zeile noch gesperrt, bliebe der Test hängen.
    [PostgresFact]
    public async Task FailedMail_DoesNotUndoAWithdrawalMadeMeanwhile()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        await using var db = test.Open();
        var s = await Seed(db);

        var result = await RequestWithFailingMailAsync(db, async () =>
        {
            await using var other = test.Open();
            Assert.IsType<NoContentResult>(await Portal(other).WithdrawTransferRequest(new PaymentDataRequestBody(OldMail, "ALTCODE1"), default));
        });

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<ObjectResult>(result).StatusCode);
        await using var check = test.Open();
        var reg = check.Registrations.Single(r => r.Id == s.Old.Id);
        Assert.Equal((null, null, null), (reg.TransferTokenHash, reg.TransferRequestName, reg.TransferRequestEmail));
        Assert.IsNotType<OkObjectResult>(await Portal(check).GetTransferInfo(new TransferInfoRequest(s.Token), default));
        Assert.Equal("Failed", check.EmailOutbox.Single().Status);
    }

    [PostgresFact]
    public async Task FailedMail_DoesNotUndoANewerRequest_ButStillRestoresWithoutOne()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        await using var db = test.Open();
        var s = await Seed(db);

        // Niemand ändert etwas: Der vorige Link gilt wieder
        await RequestWithFailingMailAsync(db, () => Task.CompletedTask);
        await using (var unchanged = test.Open())
        {
            Assert.Equal((s.Old.TransferTokenHash, "Erika Muster", NewMail), unchanged.Registrations.Where(r => r.Id == s.Old.Id)
                .Select(r => new { r.TransferTokenHash, r.TransferRequestName, r.TransferRequestEmail }).AsEnumerable()
                .Select(r => (r.TransferTokenHash, r.TransferRequestName, r.TransferRequestEmail)).Single());
            Assert.IsType<OkObjectResult>(await Portal(unchanged).GetTransferInfo(new TransferInfoRequest(s.Token), default));
        }

        // Inzwischen kam eine neuere Anfrage durch: Sie gilt
        var newer = PersonalDataExport.NewToken();
        await using var second = test.Open();
        await RequestWithFailingMailAsync(second, async () =>
        {
            await using var other = test.Open();
            var reg = await other.Registrations.SingleAsync(r => r.Id == s.Old.Id);
            (reg.TransferTokenHash, reg.TransferRequestName) = (PersonalDataExport.HashToken(newer), "Dritte Person");
            await other.SaveChangesAsync();
        });

        await using var check = test.Open();
        Assert.Equal("Dritte Person", check.Registrations.Single(r => r.Id == s.Old.Id).TransferRequestName);
        Assert.IsType<OkObjectResult>(await Portal(check).GetTransferInfo(new TransferInfoRequest(newer), default));
    }

    static async Task<IActionResult> RequestWithFailingMailAsync(AppDbContext db, Func<Task> meanwhile)
    {
        var mail = Substitute.For<IEmailService>();
        mail.SendAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(async _ =>
        {
            await meanwhile();
            throw new EmailSendException(EmailFailure.Server, "Testfehler");
        });
        var portal = new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, Substitute.For<IEmailOutboxService>(),
            Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>());
        return await portal.UpdateBookingStatus(new UpdateBookingStatusRequest(OldMail, "ALTCODE1", "Transferred",
            TransferName: "Neue Person", TransferEmail: "neu@example.com"), default);
    }

    [Fact]
    public async Task Register_AfterEventEnded_IsRejected_ExceptStaff()
    {
        using var db = CreateDb();
        var s = await Seed(db, eventInDays: -5);   // Veranstaltung lief vor 5 Tagen (2 Tage lang)
        s.Cat.Count = null;   // Platzgrenze spielt hier keine Rolle
        await db.SaveChangesAsync();
        var form = Form(s);
        form.TransferToken = null;
        form.ParticipantCategoryId = s.Cat.Id;

        var conflict = Assert.IsType<ConflictObjectResult>(await Registrations(db).ctrl.Register("testcon", form, null!, default));
        Assert.Contains("event_ended", JsonSerializer.Serialize(conflict.Value));

        // Orga trägt über die Schnellanmeldung nach
        var (staffCtrl, _) = Registrations(db);
        staffCtrl.ControllerContext.HttpContext.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "Admin")], "test"));
        var staffForm = Form(s);
        staffForm.TransferToken = null;
        staffForm.ParticipantCategoryId = s.Cat.Id;
        staffForm.Email = "nachtrag@example.com";
        var created = await staffCtrl.Register("testcon", staffForm, null!, default);
        Assert.NotEqual(StatusCodes.Status409Conflict, (created as ObjectResult)?.StatusCode ?? 0);
    }

    [Fact]
    public async Task Request_ToOwnAddress_IsRejected()
    {
        using var db = CreateDb();
        await Seed(db);

        var result = await Portal(db).UpdateBookingStatus(
            new UpdateBookingStatusRequest(OldMail, "ALTCODE1", "Transferred", "Ich", OldMail), default);
        Assert.IsType<BadRequestObjectResult>(result);
    }
}
