using LarpArt.Api.Controllers;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

public class TicketPortalControllerTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(opts);
    }

    private static TicketPortalController CreateController(AppDbContext db)
    {
        var config = Substitute.For<IConfiguration>();
        var email = Substitute.For<IEmailService>();
        var emailOutbox = Substitute.For<IEmailOutboxService>();
        var emailTemplates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        var paymentRecipients = Substitute.For<IPaymentRecipientService>();
        return new TicketPortalController(db, config, email, emailOutbox, emailTemplates, emailConfig, paymentRecipients);
    }

    private static Registration MakeRegistration(Guid eventId, string cryptCode = "TESTCODE") => new()
    {
        Id = Guid.NewGuid(),
        EventId = eventId,
        FirstName = "Max",
        LastName = "Müller",
        Email = "max@example.com",
        Address = "Musterstr. 1",
        BirthDate = new DateTime(1990, 1, 1),
        ParticipantCategoryId = Guid.NewGuid(),
        CryptCode = cryptCode,
        Status = "Confirmed",
    };

    private static Event MakeEvent() => new()
    {
        Id = Guid.NewGuid(),
        Title = "Testcon",
        Slug = "testcon",
        IsPublished = true,
    };

    // ── GetMyBooking ──────────────────────────────────────────────────────

    [Fact]
    public async Task GetMyBooking_MissingEmail_ReturnsBadRequest()
    {
        using var db = CreateDb();
        var ctrl = CreateController(db);

        var result = await ctrl.GetMyBooking("", "CODE", CancellationToken.None);

        Assert.IsType<BadRequestResult>(result);
    }

    [Fact]
    public async Task GetMyBooking_MissingCode_ReturnsBadRequest()
    {
        using var db = CreateDb();
        var ctrl = CreateController(db);

        var result = await ctrl.GetMyBooking("max@example.com", "", CancellationToken.None);

        Assert.IsType<BadRequestResult>(result);
    }

    [Fact]
    public async Task GetMyBooking_UnknownCredentials_ReturnsNotFound()
    {
        using var db = CreateDb();
        var ctrl = CreateController(db);

        var result = await ctrl.GetMyBooking("unknown@example.com", "WRONGCODE", CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task GetMyBooking_ValidCredentials_ReturnsOk()
    {
        using var db = CreateDb();
        var ev = MakeEvent();
        db.Events.Add(ev);
        var reg = MakeRegistration(ev.Id);
        reg.Event = ev;
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();

        var ctrl = CreateController(db);
        var result = await ctrl.GetMyBooking("max@example.com", "TESTCODE", CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task GetMyBooking_EmailIsCaseInsensitive()
    {
        using var db = CreateDb();
        var ev = MakeEvent();
        db.Events.Add(ev);
        var reg = MakeRegistration(ev.Id);
        reg.Email = "max@example.com";
        reg.Event = ev;
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();

        var ctrl = CreateController(db);
        var result = await ctrl.GetMyBooking("MAX@EXAMPLE.COM", "TESTCODE", CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
    }

    // ── UpdateBookingStatus ───────────────────────────────────────────────

    [Fact]
    public async Task UpdateBookingStatus_InvalidStatus_ReturnsBadRequest()
    {
        using var db = CreateDb();
        var ctrl = CreateController(db);

        var result = await ctrl.UpdateBookingStatus(
            new UpdateBookingStatusRequest("max@example.com", "CODE", "Confirmed"),
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task UpdateBookingStatus_UnknownStatus_ReturnsBadRequest()
    {
        using var db = CreateDb();
        var ctrl = CreateController(db);

        var result = await ctrl.UpdateBookingStatus(
            new UpdateBookingStatusRequest("max@example.com", "CODE", "Paid"),
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task UpdateBookingStatus_UnknownRegistration_ReturnsNotFound()
    {
        using var db = CreateDb();
        var ctrl = CreateController(db);

        var result = await ctrl.UpdateBookingStatus(
            new UpdateBookingStatusRequest("unknown@example.com", "WRONG", "Cancelled"),
            CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task UpdateBookingStatus_AlreadyCancelled_ReturnsConflict()
    {
        using var db = CreateDb();
        var ev = MakeEvent();
        db.Events.Add(ev);
        var reg = MakeRegistration(ev.Id);
        reg.Status = "Cancelled";
        reg.Event = ev;
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();

        var ctrl = CreateController(db);
        var result = await ctrl.UpdateBookingStatus(
            new UpdateBookingStatusRequest("max@example.com", "TESTCODE", "Cancelled"),
            CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task UpdateBookingStatus_ValidCancellation_ReturnsOk()
    {
        using var db = CreateDb();
        var ev = MakeEvent();
        db.Events.Add(ev);
        var reg = MakeRegistration(ev.Id);
        reg.Event = ev;
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();

        var ctrl = CreateController(db);
        var result = await ctrl.UpdateBookingStatus(
            new UpdateBookingStatusRequest("max@example.com", "TESTCODE", "Cancelled"),
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var updated = await db.Registrations.FindAsync(reg.Id);
        Assert.Equal("Cancelled", updated!.Status);
    }

    [Fact]
    // Übertragung nur mit Storno-Staffel samt Stufe "nur Übertragung" (siehe CancellationPolicyTests)
    public async Task UpdateBookingStatus_Transfer_WithoutCancellationPolicy_IsRejected()
    {
        using var db = CreateDb();
        var ev = MakeEvent();
        db.Events.Add(ev);
        var reg = MakeRegistration(ev.Id);
        reg.Event = ev;
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();

        var ctrl = CreateController(db);
        var result = await ctrl.UpdateBookingStatus(
            new UpdateBookingStatusRequest("max@example.com", "TESTCODE", "Transferred", "Erika M.", "erika@example.com"),
            CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(reg.Status, (await db.Registrations.FindAsync(reg.Id))!.Status);
    }

    // ── ResendAccessCode ("Code vergessen?") ──────────────────────────────

    private static (TicketPortalController ctrl, IEmailOutboxService outbox, IEmailTemplateService templates) CreateResendController(AppDbContext db)
    {
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        templates.AccessCodes(Arg.Any<string>(), Arg.Any<IReadOnlyList<AccessCodeItem>>())
            .Returns(new EmailContent("Deine Zugangscodes", "<html/>"));
        var ctrl = new TicketPortalController(db, config, Substitute.For<IEmailService>(), outbox, templates,
            Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>());
        return (ctrl, outbox, templates);
    }

    [Fact]
    public async Task ResendAccessCode_InvalidEmail_ReturnsBadRequest()
    {
        using var db = CreateDb();
        var (ctrl, _, _) = CreateResendController(db);

        var result = await ctrl.ResendAccessCode(new ResendAccessCodeRequest("kein-at"), CancellationToken.None);

        Assert.IsType<BadRequestResult>(result);
    }

    [Fact]
    public async Task ResendAccessCode_UnknownEmail_ReturnsOkWithoutMail()
    {
        using var db = CreateDb();
        var (ctrl, outbox, _) = CreateResendController(db);

        var result = await ctrl.ResendAccessCode(new ResendAccessCodeRequest("niemand@example.com"), CancellationToken.None);

        Assert.IsType<OkResult>(result);
        await outbox.DidNotReceiveWithAnyArgs().QueueAsync(default!, default!, default!, default!);
    }

    [Fact]
    public async Task ResendAccessCode_SendsAllActiveBookingsOfThatAddress()
    {
        using var db = CreateDb();
        var ev1 = MakeEvent();
        var ev2 = MakeEvent(); ev2.Slug = "testcon-2";
        db.Events.AddRange(ev1, ev2);
        db.Registrations.Add(MakeRegistration(ev1.Id, "CODEONE"));
        db.Registrations.Add(MakeRegistration(ev2.Id, "CODETWO"));
        var deleted = MakeRegistration(ev2.Id, "GELOESCHT"); deleted.IsDeleted = true;
        var other = MakeRegistration(ev1.Id, "FREMD"); other.Email = "andere@example.com";
        db.Registrations.AddRange(deleted, other);
        await db.SaveChangesAsync();
        var (ctrl, outbox, templates) = CreateResendController(db);

        var result = await ctrl.ResendAccessCode(new ResendAccessCodeRequest("  Max@Example.com "), CancellationToken.None);

        Assert.IsType<OkResult>(result);
        templates.Received(1).AccessCodes("Max", Arg.Is<IReadOnlyList<AccessCodeItem>>(items =>
            items.Count == 2 && items.Any(i => i.CryptCode == "CODEONE") && items.Any(i => i.CryptCode == "CODETWO")));
        await outbox.Received(1).QueueAsync("max@example.com", "Deine Zugangscodes", "<html/>", Arg.Any<string>(),
            Arg.Any<Guid?>(), "AccessCodes", true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResendAccessCode_SentWithinTenMinutes_DoesNotSendAgain()
    {
        using var db = CreateDb();
        var ev = MakeEvent();
        db.Events.Add(ev);
        db.Registrations.Add(MakeRegistration(ev.Id));
        db.EmailOutbox.Add(new EmailOutbox
        {
            Id = Guid.NewGuid(), To = "max@example.com", Subject = "x", HtmlBody = "x", Label = "x",
            EmailType = "AccessCodes", Status = "Sent", CreatedAt = DateTime.UtcNow.AddMinutes(-3),
        });
        await db.SaveChangesAsync();
        var (ctrl, outbox, _) = CreateResendController(db);

        var result = await ctrl.ResendAccessCode(new ResendAccessCodeRequest("max@example.com"), CancellationToken.None);

        Assert.IsType<OkResult>(result);
        await outbox.DidNotReceiveWithAnyArgs().QueueAsync(default!, default!, default!, default!);
    }

    [Fact]
    public async Task ResendAccessCode_FailedMail_LooksTheSame_AndCanBeRequestedAgain()
    {
        using var db = CreateDb();
        var ev = MakeEvent();
        db.Events.Add(ev);
        db.Registrations.Add(MakeRegistration(ev.Id));
        foreach (var status in new[] { "Failed", "Unclear" })
            db.EmailOutbox.Add(new EmailOutbox
            {
                Id = Guid.NewGuid(), To = "max@example.com", Subject = "x", HtmlBody = "x", Label = "x",
                EmailType = "AccessCodes", Status = status, CreatedAt = DateTime.UtcNow.AddMinutes(-3),
            });
        await db.SaveChangesAsync();
        var (ctrl, outbox, _) = CreateResendController(db);
        outbox.QueueAsync(default!, default!, default!, default!).ReturnsForAnyArgs(new EmailSendException(EmailFailure.Server, "Testfehler"));

        // Wie bei einer Adresse ohne Buchung: nur 200, kein Hinweis
        Assert.IsType<OkResult>(await ctrl.ResendAccessCode(new ResendAccessCodeRequest("max@example.com"), CancellationToken.None));
        Assert.IsType<OkResult>(await ctrl.ResendAccessCode(new ResendAccessCodeRequest("niemand@example.com"), CancellationToken.None));
        await outbox.ReceivedWithAnyArgs(1).QueueAsync(default!, default!, default!, default!);
    }

    // ── BookAddon (Nachbuchung) ───────────────────────────────────────────

    // Veranstaltung mit Ticket 100 € und einer Zusatzbuchung zum Nachbuchen; die Anmeldung ist bezahlt.
    private static async Task<(TicketPortalController ctrl, IEmailTemplateService templates, Registration reg, EventAdditionalBooking addon)>
        SetupNachbuchung(AppDbContext db, decimal? addonPrice, Action<Registration> paid)
    {
        var ev = MakeEvent();
        var category = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 100m };
        var addon = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Bettwäsche", Price = addonPrice, IsAvailableForSelfService = true };
        ev.ParticipantCategories.Add(category);
        ev.AdditionalBookings.Add(addon);
        db.Events.Add(ev);
        var reg = MakeRegistration(ev.Id);
        reg.ParticipantCategoryId = category.Id;
        reg.Status = "Paid";
        paid(reg);
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();

        var templates = Substitute.For<IEmailTemplateService>();
        templates.PaymentRequest(default!, default!, default!, default!, default!, default!, default!)
            .ReturnsForAnyArgs(new EmailContent("Zahlungsaufforderung", "<html/>"));
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync("PaymentRequest:AddonBooking", Arg.Any<CancellationToken>()).Returns(new EmailRule(true, true));
        var paymentRecipients = Substitute.For<IPaymentRecipientService>();
        paymentRecipients.BuildPaymentRequestDataAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new PaymentRequestData("Zahlung", "", "Org e.V.", "DE12345678901234567890", "COBADEFFXXX", null, null, 14, null));
        var ctrl = new TicketPortalController(db, Substitute.For<IConfiguration>(), Substitute.For<IEmailService>(),
            Substitute.For<IEmailOutboxService>(), templates, emailConfig, paymentRecipients);
        return (ctrl, templates, reg, addon);
    }

    [Fact]
    public async Task BookAddon_AlreadyPaid_PaymentRequestSubtractsPaidAmount()
    {
        using var db = CreateDb();
        var (ctrl, templates, reg, addon) = await SetupNachbuchung(db, 20m, r => r.PaidAmount = 100m);

        var result = await ctrl.BookAddon(new BookAddonRequest("max@example.com", "TESTCODE", addon.Id), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("PartialPayment", (await db.Registrations.FindAsync(reg.Id))!.Status);
        templates.Received(1).PaymentRequest(
            "Testcon", "Max", "Müller", "TESTCODE", Arg.Any<string>(),
            Arg.Is<IReadOnlyList<PriceItem>>(items => items.Sum(i => i.Price) == 120m),
            Arg.Any<PaymentRequestData>(), Arg.Any<int?>(), 100m, Arg.Any<decimal?>(), Arg.Any<bool>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task BookAddon_PaidAtDoorWithSurchargeAndDeposit_DoesNotCountThemAsCredit()
    {
        using var db = CreateDb();
        // An der Tür: 100 € Ticket + 10 € Barzahlerzuschlag + 20 € Kaution
        var (ctrl, templates, _, addon) = await SetupNachbuchung(db, 20m, r =>
        {
            r.PaidAmount = 130m;
            r.PaidSurcharge = 10m;
            r.PaidDeposit = 20m;
        });

        await ctrl.BookAddon(new BookAddonRequest("max@example.com", "TESTCODE", addon.Id), CancellationToken.None);

        templates.Received(1).PaymentRequest(
            "Testcon", "Max", "Müller", "TESTCODE", Arg.Any<string>(),
            Arg.Is<IReadOnlyList<PriceItem>>(items => items.Sum(i => i.Price) == 120m),
            Arg.Any<PaymentRequestData>(), Arg.Any<int?>(), 100m, Arg.Any<decimal?>(), Arg.Any<bool>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task BookAddon_NothingDue_KeepsPaidAndSendsNoPaymentRequest()
    {
        using var db = CreateDb();
        var (ctrl, templates, reg, addon) = await SetupNachbuchung(db, null, r => r.PaidAmount = 100m);

        var result = await ctrl.BookAddon(new BookAddonRequest("max@example.com", "TESTCODE", addon.Id), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("Paid", (await db.Registrations.FindAsync(reg.Id))!.Status);
        templates.DidNotReceiveWithAnyArgs().PaymentRequest(default!, default!, default!, default!, default!, default!, default!);
    }
}
