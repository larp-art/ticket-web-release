using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Services;
using Xunit;

namespace LarpArt.Tests;

public class EmailTemplateServiceTests
{
    private readonly EmailTemplateService _sut = new();

    // ── RegistrationConfirmation ───────────────────────────────────────────

    [Fact]
    public void RegistrationConfirmation_SubjectContainsEventTitle()
    {
        var result = _sut.RegistrationConfirmation(
            "Sommercon", "Max", "ABCD1234",
            "https://example.com/meine-buchung", false, "", DateTime.UtcNow);

        Assert.Contains("Sommercon", result.Subject);
    }

    [Fact]
    public void RegistrationConfirmation_HtmlContainsCryptCode()
    {
        var result = _sut.RegistrationConfirmation(
            "Wintercon", "Anna", "ZZZZ9999",
            "https://example.com/meine-buchung", false, "", DateTime.UtcNow);

        Assert.Contains("ZZZZ9999", result.HtmlBody);
    }

    [Fact]
    public void RegistrationConfirmation_WithTicketNumber_ShowsTicketNumber()
    {
        var result = _sut.RegistrationConfirmation(
            "Con", "Max", "CODE",
            "https://example.com", false, "", DateTime.UtcNow, ticketNumber: 42);

        Assert.Contains("#42", result.HtmlBody);
    }

    [Fact]
    public void RegistrationConfirmation_WithoutTicketNumber_NoTicketRow()
    {
        var result = _sut.RegistrationConfirmation(
            "Con", "Max", "CODE",
            "https://example.com", false, "", DateTime.UtcNow, ticketNumber: null);

        Assert.DoesNotContain("Ticketnummer", result.HtmlBody);
    }

    [Fact]
    public void RegistrationConfirmation_NeedsApplication_ShowsApplicationSection()
    {
        var result = _sut.RegistrationConfirmation(
            "Con", "Max", "CODE",
            "https://example.com", needsApplication: true,
            applicationUrl: "https://example.com/bewerbung", DateTime.UtcNow);

        Assert.Contains("Charakter-Bewerbung", result.HtmlBody);
    }

    [Fact]
    public void RegistrationConfirmation_NoApplication_NoApplicationSection()
    {
        var result = _sut.RegistrationConfirmation(
            "Con", "Max", "CODE",
            "https://example.com", needsApplication: false,
            applicationUrl: "", DateTime.UtcNow);

        Assert.DoesNotContain("Charakter-Bewerbung erforderlich", result.HtmlBody);
    }

    // ── StatusChange ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("Waitlisted", "Warteliste")]
    [InlineData("Paid", "Zahlung eingegangen")]
    [InlineData("PartialPayment", "Teilzahlung")]
    [InlineData("Cancelled", "storniert")]
    [InlineData("Transferred", "übertragen")]
    public void StatusChange_KnownStatus_ReturnsEmailWithCorrectSubject(string status, string expectedSubjectPart)
    {
        var result = _sut.StatusChange(
            "Herbstcon", "Max", "CODE", status, "Empfänger GmbH",
            "https://example.com");

        Assert.NotNull(result);
        Assert.Contains(expectedSubjectPart, result!.Subject, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StatusChange_UnknownStatus_ReturnsNull()
    {
        var result = _sut.StatusChange(
            "Con", "Max", "CODE", "UnbekanntXYZ", null, "https://example.com");

        Assert.Null(result);
    }

    [Fact]
    public void StatusChange_Confirmed_ReturnsNull()
    {
        var result = _sut.StatusChange(
            "Con", "Max", "CODE", "Confirmed", null, "https://example.com");

        Assert.Null(result);
    }

    [Fact]
    public void StatusChange_WithTicketNumber_ShowsTicketInHtml()
    {
        var result = _sut.StatusChange(
            "Con", "Max", "CODE", "Paid", null,
            "https://example.com", ticketNumber: 7);

        Assert.NotNull(result);
        Assert.Contains("#7", result!.HtmlBody);
    }

    // ── ConfirmedEmail ─────────────────────────────────────────────────────

    [Fact]
    public void ConfirmedEmail_SubjectContainsEventTitle()
    {
        var result = _sut.ConfirmedEmail(
            "Sommercon", "Max", "Müller", "CODE",
            "https://example.com", [], null);

        Assert.Contains("Sommercon", result.Subject);
    }

    [Fact]
    public void ConfirmedEmail_WithPriceItems_ShowsTotal()
    {
        var items = new List<PriceItem>
        {
            new("Ticket", 80m),
            new("Catering", 20m),
        };

        var result = _sut.ConfirmedEmail(
            "Con", "Max", "Müller", "CODE", "https://example.com",
            items, null);

        Assert.Contains("100,00", result.HtmlBody);
    }

    [Fact]
    public void ConfirmedEmail_WithPaymentData_ShowsIban()
    {
        var payment = new PaymentRequestData(
            "Zahlungsaufforderung", "", "Org e.V.",
            "DE12345678901234567890", "COBADEFFXXX", null, null, 14, null);

        var result = _sut.ConfirmedEmail(
            "Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], payment);

        Assert.Contains("DE12345678901234567890", result.HtmlBody);
    }

    // ── PaymentRequest ────────────────────────────────────────────────────

    [Fact]
    public void PaymentRequest_TemplateVariablesAreReplaced()
    {
        var payment = new PaymentRequestData(
            "Zahlung für {{veranstaltung}}",
            "Hallo {{vorname}},",
            "Org e.V.", "DE12345678901234567890", "COBADEFFXXX",
            null, "{{vorname}} {{nachname}} – {{veranstaltung}}", 14, null);

        var result = _sut.PaymentRequest(
            "Herbstcon", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 60m)], payment);

        Assert.Contains("Herbstcon", result.Subject);
        Assert.Contains("Max", result.HtmlBody);
        Assert.Contains("Müller", result.HtmlBody);
        Assert.DoesNotContain("{{vorname}}", result.HtmlBody);
        Assert.DoesNotContain("{{nachname}}", result.HtmlBody);
        Assert.DoesNotContain("{{veranstaltung}}", result.HtmlBody);
    }

    [Fact]
    public void PaymentRequest_WithTicketNumber_ReplacesTicketnummerVariable()
    {
        var payment = new PaymentRequestData(
            "Zahlung", "", "Org e.V.",
            "DE12345678901234567890", "COBADEFFXXX",
            null, "Ticket #{{ticketnummer}}", 14, null);

        var result = _sut.PaymentRequest(
            "Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 50m)], payment, ticketNumber: 15);

        Assert.Contains("Ticket #15", result.HtmlBody);
        Assert.DoesNotContain("{{ticketnummer}}", result.HtmlBody);
    }

    private static PaymentRequestData Payment(string mode, int? days, DateTime? date) =>
        new PaymentRequestData("Zahlung", "Bis {{frist}}.", "Org e.V.", "DE12345678901234567890", "COBADEFFXXX", null, null, days, null)
            with { DeadlineMode = mode, DeadlineDate = date, EventStart = new DateTime(2027, 7, 18, 0, 0, 0, DateTimeKind.Utc) };

    private (string confirmed, string request) BothMails(PaymentRequestData payment, DateTime registered)
    {
        List<PriceItem> items = [new("Ticket", 50m)];
        return (_sut.ConfirmedEmail("Con", "Max", "M", "CODE", "https://x", items, payment, registrationDate: registered).HtmlBody,
                _sut.PaymentRequest("Con", "Max", "M", "CODE", "https://x", items, payment, registrationDate: registered).HtmlBody);
    }

    [Fact]
    public void Deadline_days_appears_in_both_mails_from_registration_date()
    {
        var (confirmed, request) = BothMails(Payment("Days", 14, null), new DateTime(2027, 5, 1));
        foreach (var html in new[] { confirmed, request })
        {
            Assert.Matches(@"Zahlungsziel:</strong></td><td><strong[^>]*>15\.05\.2027", html);
            Assert.DoesNotContain("Spätester Zahlungseingang", html);
        }
        Assert.Contains("Bis 15.05.2027.", request);
    }

    [Fact]
    public void Deadline_date_appears_in_both_mails_without_goal()
    {
        var (confirmed, request) = BothMails(Payment("Date", 14, new DateTime(2027, 7, 1)), new DateTime(2027, 5, 1));
        foreach (var html in new[] { confirmed, request })
        {
            Assert.Matches(@"Spätester Zahlungseingang:</strong></td><td><strong[^>]*>01\.07\.2027", html);
            Assert.DoesNotContain("Zahlungsziel:", html);
        }
        Assert.Contains("Bis 01.07.2027.", request);
    }

    [Fact]
    public void Deadline_both_shows_only_goal_by_default_when_goal_is_earlier()
    {
        var (confirmed, request) = BothMails(Payment("Both", 14, new DateTime(2027, 7, 1)), new DateTime(2027, 5, 1));
        foreach (var html in new[] { confirmed, request })
        {
            Assert.Matches(@"Zahlungsziel:</strong></td><td><strong[^>]*>15\.05\.2027", html);
            Assert.DoesNotContain("Spätester Zahlungseingang", html);
        }
    }

    [Fact]
    public void Deadline_both_shows_goal_and_deadline_when_asked_to_always_show()
    {
        var (confirmed, request) = BothMails(Payment("Both", 14, new DateTime(2027, 7, 1)) with { DeadlineAlwaysShowDate = true }, new DateTime(2027, 5, 1));
        foreach (var html in new[] { confirmed, request })
        {
            Assert.Matches(@"Zahlungsziel:</strong></td><td><strong[^>]*>15\.05\.2027", html);
            Assert.Matches(@"Spätester Zahlungseingang:</strong></td><td><strong[^>]*>01\.07\.2027", html);
        }
        Assert.Contains("Bis 15.05.2027.", request);
    }

    [Fact]
    public void Deadline_both_omits_goal_when_fixed_deadline_is_earlier()
    {
        var (confirmed, request) = BothMails(Payment("Both", 14, new DateTime(2027, 7, 1)), new DateTime(2027, 6, 25));
        foreach (var html in new[] { confirmed, request })
        {
            Assert.DoesNotContain("Zahlungsziel:", html);
            Assert.Matches(@"Spätester Zahlungseingang:</strong></td><td><strong[^>]*>01\.07\.2027", html);
        }
    }

    [Fact]
    public void PaymentRequest_DeadlineDaysCalculated()
    {
        var payment = new PaymentRequestData(
            "Zahlung", "", "Org e.V.",
            "DE12345678901234567890", "COBADEFFXXX",
            null, null, 30, null);

        var before = DateTime.UtcNow.AddDays(30).ToString("dd.MM.yyyy");

        var result = _sut.PaymentRequest(
            "Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 50m)], payment);

        Assert.Contains(before, result.HtmlBody);
    }

    [Fact]
    public void PaymentRequest_AlreadyPaid_RequestsOnlyTheRemainder()
    {
        var payment = new PaymentRequestData(
            "Zahlung", "Bitte überweise {{betrag}}.", "Org e.V.",
            "DE12345678901234567890", "COBADEFFXXX",
            null, null, 14, null);

        var result = _sut.PaymentRequest(
            "Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Ticket", 100m), new PriceItem("Bettwäsche (nachgebucht)", 20m)], payment,
            paidAmount: 100m);

        Assert.Contains("Bitte überweise 20,00 €.", result.HtmlBody);
        Assert.Contains("−100,00&nbsp;€", result.HtmlBody);
        Assert.Matches(@"Noch offen</td><td[^>]*>20,00&nbsp;€", result.HtmlBody);
        Assert.Matches(@"Restbetrag:</strong></td><td[^>]*>20,00&nbsp;€", result.HtmlBody);
    }

    [Fact]
    public void AccessCodes_ListsEveryBookingWithCodeAndLink_AndEncodesNames()
    {
        var items = new List<AccessCodeItem>
        {
            new("Ildensang II", new DateTime(2026, 7, 10), "ABCD1234", 17, "Paid", "https://sidequest-larp.de/meine-buchung?email=a%40b.de&code=ABCD1234"),
            new("Ildensang III", new DateTime(2027, 7, 9), "WXYZ9876", null, "Confirmed", "https://sidequest-larp.de/meine-buchung?email=a%40b.de&code=WXYZ9876"),
        };

        var content = _sut.AccessCodes("<Marleen>", items);

        Assert.Equal("Deine Zugangscodes", content.Subject);
        Assert.Contains("ABCD1234", content.HtmlBody);
        Assert.Contains("WXYZ9876", content.HtmlBody);
        Assert.Contains("Ticket #17", content.HtmlBody);
        Assert.Contains("Bezahlt", content.HtmlBody);
        Assert.Contains("10.07.2026", content.HtmlBody);
        Assert.Contains("code=WXYZ9876", content.HtmlBody);
        Assert.Contains("&lt;Marleen&gt;", content.HtmlBody);
        Assert.DoesNotContain("<Marleen>", content.HtmlBody);
    }

    [Fact]
    public void AccessCodes_SingleBooking_NamesEventInSubject()
    {
        var content = _sut.AccessCodes("Max", [new("Testcon", DateTime.Today, "CODE", null, "Pending", "https://x/meine-buchung")]);

        Assert.Equal("Dein Zugangscode – Testcon", content.Subject);
    }

    [Fact]
    public void RegistrationConfirmation_Waitlisted_SaysWaitingList()
    {
        var content = _sut.RegistrationConfirmation("Testcon", "Max", "CODE", "https://x/meine-buchung", false, "", DateTime.UtcNow, 7, waitlisted: true);

        Assert.Equal("Anmeldung auf Warteliste – Testcon", content.Subject);
        Assert.Contains("Warteliste", content.HtmlBody);
        Assert.Contains("CODE", content.HtmlBody);
    }

    [Fact]
    public void RegistrationConfirmation_Normal_IsUnchanged()
    {
        var content = _sut.RegistrationConfirmation("Testcon", "Max", "CODE", "https://x/meine-buchung", false, "", DateTime.UtcNow);

        Assert.Equal("Anmeldebestätigung – Testcon", content.Subject);
        Assert.DoesNotContain("Warteliste", content.HtmlBody);
    }
}
