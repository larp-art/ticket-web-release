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
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// "Zahlungsdaten neu anfordern" auf Meine Buchung: nur bei offener Zahlung, Mail an die Adresse der Buchung,
// höchstens eine Zahlungsaufforderung je Buchung in 10 Minuten
public class PaymentDataResendTests
{
    private const string Mail = "max@example.com";
    private const string Code = "ZAHL1234";

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Registration Seed(AppDbContext db, string status = "Confirmed", bool periodStarted = true, decimal? paid = null)
    {
        var bank = new PaymentRecipient { Id = Guid.NewGuid(), Name = "Konto", Kontoinhaber = "Org e.V.", Iban = "DE12345678901234567890", Bic = "COBADEFFXXX" };
        db.PaymentRecipients.Add(bank);
        db.SiteSettings.Add(new SiteSettings
        {
            Id = Guid.NewGuid(), DefaultPaymentRecipientId = bank.Id,
            PaymentRequestTemplateJson = """{"subject":"Zahlung","introText":"","verwendungszweck":"Ticket #{{ticketnummer}}","deadlineDays":14}""",
        });
        var ev = new Event { Id = Guid.NewGuid(), Title = "Sommerlarp", Slug = "sommerlarp", IsPublished = true, StartDate = DateTime.UtcNow.AddDays(60) };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80m };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Muster", Email = Mail, CryptCode = Code,
            ParticipantCategoryId = cat.Id, Status = status, PaidAmount = paid,
            PaymentPeriodStartedAt = periodStarted ? DateTime.UtcNow.AddDays(-1) : null,
        };
        db.Registrations.Add(reg);
        db.SaveChanges();
        return reg;
    }

    private static (TicketPortalController ctrl, IEmailService mail) Controller(AppDbContext db)
    {
        var mail = Substitute.For<IEmailService>();
        var templates = Substitute.For<IEmailTemplateService>();
        templates.PaymentRequest(default!, default!, default!, default!, default!, default!, default!)
            .ReturnsForAnyArgs(new EmailContent("Zahlungsaufforderung", "<p>IBAN DE12…</p>"));
        var ctrl = new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, new EmailOutboxService(db, mail),
            templates, Substitute.For<IEmailConfigService>(), new PaymentRecipientService(db))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        return (ctrl, mail);
    }

    private static Task<IActionResult> Request(TicketPortalController ctrl, string code = Code)
        => ctrl.RequestPaymentData(new PaymentDataRequestBody(Mail, code), CancellationToken.None);

    [Fact]
    public async Task OpenPayment_SendsPaymentRequestToBookingAddress()
    {
        using var db = CreateDb();
        var reg = Seed(db);
        var (ctrl, mail) = Controller(db);

        var result = await Request(ctrl);

        Assert.IsType<OkObjectResult>(result);
        var entry = Assert.Single(db.EmailOutbox);
        Assert.Equal(Mail, entry.To);
        Assert.Equal("PaymentRequest", entry.EmailType);
        Assert.Equal(reg.Id, entry.RegistrationId);
        Assert.StartsWith("Zahlungsdaten neu angefordert", entry.Label);
        // sofort verschickt (nicht nur in den Postausgang gelegt)
        await mail.Received(1).SendAsync(Mail, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), reg.Id);
    }

    [Fact]
    public async Task FailedMail_IsReported_AndDoesNotStartTheCooldown()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, mail) = Controller(db);
        var broken = true;
        mail.SendAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(_ =>
            broken ? Task.FromException(new EmailSendException(EmailFailure.Server, "Interner Grund")) : Task.CompletedTask);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<ObjectResult>(await Request(ctrl)).StatusCode);
        broken = false;
        Assert.IsType<OkObjectResult>(await Request(ctrl));
        Assert.Equal(["Failed", "Sent"], db.EmailOutbox.Select(e => e.Status).ToList().Order());
    }

    [Fact]
    public async Task SecondRequestWithinCooldown_IsRejected()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, _) = Controller(db);

        await Request(ctrl);
        var second = await Request(ctrl);

        Assert.Equal(StatusCodes.Status429TooManyRequests, Assert.IsType<ObjectResult>(second).StatusCode);
        Assert.Single(db.EmailOutbox);
    }

    [Theory]
    [InlineData("Pending", true, null)]       // noch nicht bestätigt
    [InlineData("Confirmed", false, null)]    // Zahlungsfrist nie gestartet
    [InlineData("Paid", true, 80.0)]          // bezahlt
    [InlineData("PartialPayment", true, 80.0)] // nichts mehr offen
    [InlineData("Cancelled", true, null)]
    public async Task NoOpenPayment_IsConflict_AndSendsNothing(string status, bool periodStarted, double? paid)
    {
        using var db = CreateDb();
        Seed(db, status, periodStarted, (decimal?)paid);
        var (ctrl, _) = Controller(db);

        Assert.IsType<ConflictObjectResult>(await Request(ctrl));
        Assert.Empty(db.EmailOutbox);
    }

    [Fact]
    public async Task WrongCode_IsNotFound()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, _) = Controller(db);

        Assert.IsType<NotFoundObjectResult>(await Request(ctrl, "FALSCH99"));
        Assert.Empty(db.EmailOutbox);
    }

    [Theory]
    [InlineData("Confirmed", true)]
    [InlineData("Paid", false)]
    public async Task MyBooking_ShowsButtonOnlyWithOpenPayment(string status, bool expected)
    {
        using var db = CreateDb();
        Seed(db, status, paid: status == "Paid" ? 80m : null);
        var (ctrl, _) = Controller(db);

        var ok = Assert.IsType<OkObjectResult>(await ctrl.GetMyBooking(Mail, Code, CancellationToken.None));
        var json = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value));
        Assert.Equal(expected, json.RootElement.GetProperty("CanRequestPaymentData").GetBoolean());
    }
}
