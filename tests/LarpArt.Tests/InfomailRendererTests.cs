using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using Xunit;

namespace LarpArt.Tests;

// Infomails: jeder Platzhalter bekommt den Wert der jeweiligen Anmeldung.
public class InfomailRendererTests
{
    private static (Event ev, EventParticipantCategory cat, Registration reg) Sample()
    {
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Con & Co", Subtitle = "Teil 2", Slug = "con",
            StartDate = new DateTime(2026, 7, 18, 23, 30, 0, DateTimeKind.Utc), EndDate = new DateTime(2026, 7, 21, 0, 0, 0, DateTimeKind.Utc),
            Location = new Location { Name = "Burg" },
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 100m };
        ev.ParticipantCategories.Add(cat);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = cat.Id, FirstName = "Ada", LastName = "O'Neil <b>",
            Email = "ada@test.local", CryptCode = "ABC123", TicketNumber = 7, Status = "PartialPayment",
            BirthDate = new DateTime(1990, 3, 15, 0, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2026, 4, 20, 0, 0, 0, DateTimeKind.Utc),
            PaymentPeriodStartedAt = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            CharacterName = "Elara", AssignedGroup = "Nord", AssignedRoom = "Zimmer 7",
        };
        return (ev, cat, reg);
    }

    private static string Render(string html, Event ev, EventParticipantCategory cat, Registration reg, IReadOnlyCollection<Guid>? addons = null, int? days = null, bool showCode = true) =>
        InfomailRenderer.SubstituteVariables(html, new InfomailContext(reg, ev, cat, addons ?? [], days), showCode);

    [Fact]
    public void Fills_person_event_and_ticket_values_and_encodes_html()
    {
        var (ev, cat, reg) = Sample();
        Assert.Equal("Ada O&#39;Neil &lt;b&gt;", Render("{{vorname}} {{nachname}}", ev, cat, reg));
        Assert.Equal("Con &amp; Co / Teil 2 / 18.07.2026 / 21.07.2026 / Burg", Render("{{veranstaltung}} / {{veranstaltung_untertitel}} / {{veranstaltung_start}} / {{veranstaltung_ende}} / {{veranstaltung_ort}}", ev, cat, reg));
        Assert.Equal("7 SC Teilzahlung ABC123", Render("{{ticketnummer}} {{tickettyp}} {{status}} {{code}}", ev, cat, reg));
        Assert.Equal("Elara Nord Zimmer 7", Render("{{charakter_name}} {{zugeteilte_gruppe}} {{zugeteilter_raum}}", ev, cat, reg));
        Assert.Equal("15.03.1990", Render("{{geburtsdatum}}", ev, cat, reg));
    }

    [Fact]
    public void Each_registration_gets_its_own_values()
    {
        var (ev, cat, reg) = Sample();
        var other = new Registration { Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = cat.Id, FirstName = "Bea", CryptCode = "ZZZ999" };
        Assert.Equal("Ada ABC123", Render("{{vorname}} {{code}}", ev, cat, reg));
        Assert.Equal("Bea ZZZ999", Render("{{vorname}} {{code}}", ev, cat, other));
    }

    [Fact]
    public void PayPal_link_with_open_amount_only_when_event_offers_paypal()
    {
        var (ev, cat, reg) = Sample();
        reg.PaidAmount = 40m;
        Assert.Equal("https://paypal.me/verein/60.00EUR",
            InfomailRenderer.SubstituteVariables("{{paypal_link}}", new InfomailContext(reg, ev, cat, [], null, "verein"), showCode: true));
        Assert.Equal("", Render("{{paypal_link}}", ev, cat, reg));
        reg.PaidAmount = 100m;
        Assert.Equal("", InfomailRenderer.SubstituteVariables("{{paypal_link}}", new InfomailContext(reg, ev, cat, [], null, "verein"), showCode: true));
    }

    [Fact]
    public void Code_only_with_right()
    {
        var (ev, cat, reg) = Sample();
        Assert.Equal("(Zugangscode)", Render("{{code}}", ev, cat, reg, showCode: false));
    }

    [Fact]
    public void Missing_birth_date_stays_empty()
    {
        var (ev, cat, reg) = Sample();
        reg.BirthDate = default;
        Assert.Equal("", Render("{{geburtsdatum}}", ev, cat, reg));
    }

    [Fact]
    public void Amount_includes_addons_and_discount()
    {
        var (ev, cat, reg) = Sample();
        var atSignup = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Essen", Price = 30m };
        var later = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Bett", Price = 20m };
        ev.AdditionalBookings.Add(atSignup);
        ev.AdditionalBookings.Add(later);
        reg.AdditionalBookingIdsJson = System.Text.Json.JsonSerializer.Serialize(new List<Guid> { atSignup.Id });
        reg.DiscountAmount = 10m;
        Assert.Equal("140,00 €", Render("{{betrag}}", ev, cat, reg, addons: [later.Id]));
    }

    [Fact]
    public void Paid_excludes_surcharge_and_deposit()
    {
        var (ev, cat, reg) = Sample();
        reg.PaidAmount = 125m;
        reg.PaidSurcharge = 5m;
        reg.PaidDeposit = 20m;
        Assert.Equal("100,00 €", Render("{{bezahlt}}", ev, cat, reg));
    }

    [Fact]
    public void Deadline_uses_event_settings()
    {
        var (ev, cat, reg) = Sample();
        Assert.Equal("", Render("{{frist}}", ev, cat, reg));
        Assert.Equal("15.05.2026", Render("{{frist}}", ev, cat, reg, days: 14));
        ev.PaymentDeadlineMode = PaymentDeadlineModes.Date;
        ev.PaymentDeadlineDate = new DateTime(2026, 6, 30, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("30.06.2026", Render("{{frist}}", ev, cat, reg, days: 14));
        ev.PaymentDeadlineMode = PaymentDeadlineModes.Both;
        Assert.Equal("15.05.2026", Render("{{frist}}", ev, cat, reg, days: 14));
        reg.PaymentPeriodStartedAt = new DateTime(2026, 6, 25, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("30.06.2026", Render("{{frist}}", ev, cat, reg, days: 14));
        // Frist läuft noch nicht (weder bestätigt noch zur Zahlung aufgefordert): leer
        reg.PaymentPeriodStartedAt = null;
        Assert.Equal("", Render("{{frist}}", ev, cat, reg, days: 14));
    }

    [Fact]
    public void Subject_is_filled_as_plain_text()
    {
        var (ev, cat, reg) = Sample();
        var subject = InfomailRenderer.Subject("Infos & mehr für {{vorname}} {{nachname}}: {{veranstaltung}}", html => Render(html, ev, cat, reg));
        Assert.Equal("Infos & mehr für Ada O'Neil <b>: Con & Co", subject);
    }

    [Fact]
    public void Subject_cannot_contain_line_breaks()
    {
        var (ev, cat, reg) = Sample();
        reg.FirstName = "Ada\r\nBcc: x@y.z";
        Assert.Equal("Hallo Ada Bcc: x@y.z", InfomailRenderer.Subject("Hallo {{vorname}}", html => Render(html, ev, cat, reg)));
    }

    [Theory]
    [InlineData("<a href=\"https://x.de/meine-buchung?code={{code}}\">l</a>", "code={{code}}")]
    [InlineData("<a href=\"mailto:{{email}}\">l</a>", "mailto:{{email}}")]
    [InlineData("<a href=\"tel:+4930123\">l</a>", "tel:+4930123")]
    public void Sanitizer_keeps_placeholders_and_link_targets(string html, string expected) =>
        Assert.Contains(expected, ContentSanitizer.SanitizeHtml(html));

    [Fact]
    public void Sanitizer_still_blocks_javascript_links() =>
        Assert.DoesNotContain("javascript", ContentSanitizer.SanitizeHtml("<a href=\"javascript:alert(1)\">l</a>"));
}
