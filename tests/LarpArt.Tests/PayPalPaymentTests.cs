using System.Globalization;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// PayPal-Zahlungslinks als zusätzliche Zahlungsart: Normalisierung, Link mit Betrag, Mails, Zahlungsdaten je Event, "Meine Buchung"
public class PayPalPaymentTests
{
    [Theory]
    [InlineData("meinverein", "meinverein")]
    [InlineData("  @MeinVerein ", "MeinVerein")]
    [InlineData("paypal.me/meinverein", "meinverein")]
    [InlineData("https://paypal.me/meinverein", "meinverein")]
    [InlineData("https://www.paypal.me/meinverein/25EUR", "meinverein")]
    [InlineData("http://PayPal.Me/mein.verein-1?locale=de", "mein.verein-1")]
    [InlineData("https://www.paypal.com/paypalme/meinverein", "meinverein")]
    public void Normalize_AcceptsNameOrLink(string input, string expected) => Assert.Equal(expected, PayPalMe.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mein verein")]
    [InlineData("https://example.com/meinverein")]
    [InlineData("paypal.me/")]
    [InlineData("name<script>")]
    public void Normalize_RejectsInvalid(string? input) => Assert.Null(PayPalMe.Normalize(input));

    [Fact]
    public void Url_UsesDotAndTwoDecimals_RegardlessOfCulture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Equal("https://paypal.me/verein/12.50EUR", PayPalMe.Url("verein", 12.5m));
            Assert.Equal("https://paypal.me/verein/1234.00EUR", PayPalMe.Url("verein", 1234m));
            Assert.Equal("https://paypal.me/verein", PayPalMe.Url("verein"));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    // ── Mails ────────────────────────────────────────────────────────────

    static PaymentRequestData Payment(string? payPal, bool bank = true) => new(
        "Zahlung", "", "Org e.V.", "DE12345678901234567890", "COBADEFFXXX", null, "Ticket #{{ticketnummer}}", 14, null,
        PayPalMeName: payPal, BankTransfer: bank);

    [Fact]
    public void PaymentRequest_WithPayPal_ShowsButtonWithOpenAmount_AndPurposeHint()
    {
        var html = new EmailTemplateService().PaymentRequest("Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], Payment("verein"), ticketNumber: 7, paidAmount: 30m).HtmlBody;

        Assert.Contains("https://paypal.me/verein/50.00EUR", html);
        Assert.Contains("Mit PayPal bezahlen", html);
        Assert.Contains("als Nachricht an", html);
        Assert.Contains("Ticket 7", html);   // Verwendungszweck nur im SEPA-Zeichensatz, # entfällt
        Assert.Contains("DE12345678901234567890", html);   // Überweisung bleibt
    }

    [Fact]
    public void PaymentRequest_PayPalOnly_HidesBankDetails()
    {
        var html = new EmailTemplateService().PaymentRequest("Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], Payment("verein", bank: false)).HtmlBody;

        Assert.Contains("https://paypal.me/verein/80.00EUR", html);
        Assert.DoesNotContain("DE12345678901234567890", html);
        Assert.DoesNotContain("IBAN", html);
    }

    [Fact]
    public void PaymentRequest_WithoutPayPal_Unchanged()
    {
        var html = new EmailTemplateService().PaymentRequest("Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], Payment(null)).HtmlBody;

        Assert.DoesNotContain("paypal", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DE12345678901234567890", html);
    }

    [Fact]
    public void ConfirmedEmail_PayPalOnly_ShowsPaymentSection()
    {
        var html = new EmailTemplateService().ConfirmedEmail("Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 45m)], Payment("verein", bank: false)).HtmlBody;

        Assert.Contains("https://paypal.me/verein/45.00EUR", html);
        Assert.DoesNotContain("DE12345678901234567890", html);
    }

    // ── Zahlungsdaten je Veranstaltung ───────────────────────────────────

    static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    static async Task<(Event ev, EventParticipantCategory cat)> Seed(AppDbContext db, bool bank, bool payPal)
    {
        var bankRecipient = new PaymentRecipient { Id = Guid.NewGuid(), Name = "Konto", Kontoinhaber = "Org e.V.", Iban = "DE12345678901234567890", Bic = "COBADEFFXXX" };
        db.PaymentRecipients.Add(bankRecipient);
        db.PayPalRecipients.Add(new PayPalRecipient { Id = Guid.NewGuid(), Name = "Verein", PayPalMeName = "verein" });
        db.SiteSettings.Add(new SiteSettings
        {
            Id = Guid.NewGuid(), DefaultPaymentRecipientId = bankRecipient.Id,
            PaymentRequestTemplateJson = """{"subject":"Zahlung","introText":"","verwendungszweck":"Ticket #{{ticketnummer}}","deadlineDays":14}""",
        });
        var ev = new Event { Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true, StartDate = DateTime.UtcNow.AddDays(60),
            AllowBankTransfer = bank, AllowPayPal = payPal };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80m };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        return (ev, cat);
    }

    [Fact]
    public async Task BuildPaymentRequestData_DefaultEvent_BankOnlyAsBefore()
    {
        using var db = CreateDb();
        var (_, cat) = await Seed(db, bank: true, payPal: false);

        var data = await new PaymentRecipientService(db).BuildPaymentRequestDataAsync(cat.Id);

        Assert.NotNull(data);
        Assert.True(data.HasBankTransfer);
        Assert.Null(data.PayPalMeName);
    }

    [Fact]
    public async Task BuildPaymentRequestData_PayPalOnly_UsesFirstPayPalRecipient_WithoutBankDetails()
    {
        using var db = CreateDb();
        var (_, cat) = await Seed(db, bank: false, payPal: true);

        var data = await new PaymentRecipientService(db).BuildPaymentRequestDataAsync(cat.Id);

        Assert.NotNull(data);
        Assert.False(data.HasBankTransfer);
        Assert.Equal("verein", data.PayPalMeName);
    }

    // PayPal-Empfänger je Ticketart gilt nur mit "perCategoryPaymentRecipients"; sonst der der Veranstaltung
    [Theory]
    [InlineData(true, "helfer")]
    [InlineData(false, "orga")]
    public async Task BuildPaymentRequestData_PayPalRecipientPerCategory(bool perCategory, string expected)
    {
        using var db = CreateDb();
        var (ev, cat) = await Seed(db, bank: false, payPal: true);
        var orga = new PayPalRecipient { Id = Guid.NewGuid(), Name = "Orga", PayPalMeName = "orga", SortOrder = 1 };
        var helfer = new PayPalRecipient { Id = Guid.NewGuid(), Name = "Helfer", PayPalMeName = "helfer", SortOrder = 2 };
        db.PayPalRecipients.AddRange(orga, helfer);
        ev.PayPalRecipientId = orga.Id;
        ev.ModuleConfigJson = perCategory ? """{"perCategoryPaymentRecipients":true}""" : null;
        cat.PayPalRecipientId = helfer.Id;
        await db.SaveChangesAsync();

        var data = await new PaymentRecipientService(db).BuildPaymentRequestDataAsync(cat.Id);

        Assert.Equal(expected, data?.PayPalMeName);
    }

    // Je Ticketart "nur PayPal" (NoBankTransfer) bzw. "kein PayPal" (NoPayPal); greift nur mit "pro Ticketart" und nur,
    // solange die Veranstaltung die andere Zahlungsart anbietet
    [Theory]
    [InlineData(true, true, true, false, false, false)]  // nur PayPal
    [InlineData(true, true, false, true, true, true)]    // kein PayPal
    [InlineData(true, false, true, false, true, false)]  // Veranstaltung ohne PayPal: "nur PayPal" wirkt nicht
    [InlineData(false, true, false, true, false, false)] // Veranstaltung ohne Überweisung: "kein PayPal" wirkt nicht
    public async Task BuildPaymentRequestData_PaymentMethodsPerCategory(bool bank, bool payPal, bool noBank, bool noPayPal,
        bool expectBank, bool expectNoPayPal)
    {
        foreach (var perCategory in new[] { true, false })
        {
            using var db = CreateDb();
            var (ev, cat) = await Seed(db, bank, payPal);
            ev.ModuleConfigJson = perCategory ? """{"perCategoryPaymentRecipients":true}""" : null;
            cat.NoBankTransfer = noBank;
            cat.NoPayPal = noPayPal;
            await db.SaveChangesAsync();

            var data = await new PaymentRecipientService(db).BuildPaymentRequestDataAsync(cat.Id);

            Assert.NotNull(data);
            // Ohne "pro Ticketart" gelten die Zahlungsarten der Veranstaltung unverändert
            Assert.Equal(perCategory ? expectBank : bank, data.HasBankTransfer);
            Assert.Equal(perCategory ? !expectNoPayPal && payPal : payPal, data.PayPalMeName != null);
        }
    }

    [Fact]
    public async Task MyBooking_PayPalButton_WithOpenAmountAfterPaymentRequest()
    {
        using var db = CreateDb();
        var (ev, cat) = await Seed(db, bank: true, payPal: true);
        db.Registrations.Add(new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = "max@example.com", Address = "x",
            BirthDate = new DateTime(1990, 1, 1), ParticipantCategoryId = cat.Id, CryptCode = "TESTCODE", Status = "PartialPayment",
            PaidAmount = 30m, TicketNumber = 12, PaymentPeriodStartedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        var ctrl = new TicketPortalController(db, Substitute.For<IConfiguration>(), Substitute.For<IEmailService>(),
            Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(),
            new PaymentRecipientService(db));

        var result = Assert.IsType<OkObjectResult>(await ctrl.GetMyBooking("max@example.com", "TESTCODE", CancellationToken.None));

        var payPal = JsonDocument.Parse(JsonSerializer.Serialize(result.Value)).RootElement.GetProperty("PayPal");
        Assert.Equal("https://paypal.me/verein/50.00EUR", payPal.GetProperty("Url").GetString());
        Assert.Equal("Ticket 12", payPal.GetProperty("Reference").GetString());
    }
}
