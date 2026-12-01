using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using System.Text.RegularExpressions;
using System.Web;

namespace LarpArt.Api.Services;

// Daten einer Anmeldung für die Platzhalter einer Infomail. PaymentDeadlineDays: Frist aus der Zahlungsvorlage.
// PayPalMeName: PayPal-Empfänger der Veranstaltung (nur wenn sie PayPal anbietet) für {{paypal_link}}.
// SiteUrl: Adresse der Instanz für die Knöpfe und Links zum Ticket.
public sealed record InfomailContext(
    Registration Reg, Event Ev, EventParticipantCategory? Category,
    IReadOnlyCollection<Guid> BookedAddonIds, int? PaymentDeadlineDays, string? PayPalMeName = null,
    string SiteUrl = "");

// Platzhalter einer Infomail füllen — derselbe Weg für Versand, Vorschau und Testmail.
public static class InfomailRenderer
{
    private static readonly Dictionary<string, string> StatusLabels = new()
    {
        ["Pending"] = "Eingegangen", ["Confirmed"] = "Bestätigt", ["Waitlisted"] = "Warteliste",
        ["Paid"] = "Bezahlt", ["PartialPayment"] = "Teilzahlung",
        ["Cancelled"] = "Storniert", ["Transferred"] = "Übertragen",
    };

    private static string Money(decimal value) => value.ToString("F2", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " €";

    // showCode: Zugangscode ({{code}}) nur einsetzen, wenn die Person ihn auch in der Ticketverwaltung sehen darf
    // (er erlaubt Stornieren/Übertragen unter "Meine Buchung") — beim Versand an die Teilnehmenden selbst immer.
    public static string SubstituteVariables(string html, InfomailContext ctx, bool showCode)
    {
        var (reg, ev, cat) = (ctx.Reg, ctx.Ev, ctx.Category);
        static string E(string? v) => HttpUtility.HtmlEncode(v ?? "");
        // Der Link zum Ticket enthält den Zugangscode. Ohne Recht darauf führt er nur zur Eingabe von E-Mail und Code.
        var access = showCode ? $"?email={HttpUtility.UrlEncode(reg.Email)}&code={HttpUtility.UrlEncode(reg.CryptCode)}" : "";
        var characterLink = CharacterEditing.For(ev, reg, DateTime.UtcNow).Open ? $"{ctx.SiteUrl}/charakter-anpassen{access}" : null;
        // Zuerst die Links: Steht so ein Platzhalter in einer Angabe der Person (z. B. im Namen), bleibt er einfach Text
        return SubstituteLinks(html, $"{ctx.SiteUrl}/meine-buchung{access}", characterLink)
            .Replace("{{vorname}}", E(reg.FirstName))
            .Replace("{{nachname}}", E(reg.LastName))
            .Replace("{{email}}", E(reg.Email))
            // Schnellerfassung an der Tür kann ohne Geburtsdatum anlegen (Standardwert 01.01.0001)
            .Replace("{{geburtsdatum}}", reg.BirthDate.Year > 1 ? reg.BirthDate.ToString("dd.MM.yyyy") : "")
            .Replace("{{adresse}}", E(reg.Address))
            .Replace("{{veranstaltung}}", E(ev.Title))
            .Replace("{{veranstaltung_untertitel}}", E(ev.Subtitle))
            .Replace("{{veranstaltung_start}}", ev.StartDate.ToString("dd.MM.yyyy"))
            .Replace("{{veranstaltung_ende}}", ev.EndDate.ToString("dd.MM.yyyy"))
            .Replace("{{veranstaltung_ort}}", E(ev.Location?.Name))
            .Replace("{{ticketnummer}}", reg.TicketNumber?.ToString() ?? "")
            .Replace("{{tickettyp}}", E(cat?.Name))
            .Replace("{{status}}", E(StatusLabels.GetValueOrDefault(reg.Status, reg.Status)))
            .Replace("{{code}}", showCode ? E(reg.CryptCode) : "(Zugangscode)")
            .Replace("{{charakter_name}}", E(reg.CharacterName))
            .Replace("{{charakter_typ}}", E(reg.CharacterType))
            .Replace("{{charakter_gruppe}}", E(reg.CharacterGroup))
            .Replace("{{zugeteilte_gruppe}}", E(reg.AssignedGroup))
            .Replace("{{zugeteilter_raum}}", E(reg.AssignedRoom))
            .Replace("{{betrag}}", TotalAmount(ctx) is var total and > 0 ? Money(total) : "")
            // PayPal-Link über den offenen Betrag wie in der Zahlungsaufforderung; leer ohne PayPal oder wenn nichts offen ist
            .Replace("{{paypal_link}}", ctx.PayPalMeName != null && reg.Status is not ("Cancelled" or "Transferred" or "Waitlisted")
                && TotalAmount(ctx) - (reg.PaidTowardsPrice ?? 0) is var open and > 0 ? E(PayPalMe.Url(ctx.PayPalMeName, open)) : "")
            // Wie {{betrag}} ohne Barzahlerzuschlag und Kaution (beides ist kein Guthaben auf den Ticketpreis)
            .Replace("{{bezahlt}}", reg.PaidTowardsPrice is { } paid ? Money(paid) : "")
            // Dasselbe Zahlungsziel wie in der Zahlungsaufforderung
            // Leer, solange die Zahlungsfrist nicht läuft (weder bestätigt noch zur Zahlung aufgefordert)
            .Replace("{{frist}}", reg.PaymentPeriodStartedAt is { } start
                ? PaymentDue.ForEvent(ev, start, ctx.PaymentDeadlineDays).Effective?.ToString("dd.MM.yyyy") ?? "" : "");
    }

    // Knöpfe und Links zum Ticket; characterLink null = Anpassen nicht freigeschaltet, dann bleiben Knopf und Link weg.
    public static string SubstituteLinks(string html, string ticketLink, string? characterLink) => html
        .Replace("{{ticket_button}}", Button(ticketLink, "Zum Ticket"))
        .Replace("{{ticket_link}}", HttpUtility.HtmlEncode(ticketLink))
        .Replace("{{charakter_button}}", characterLink == null ? "" : Button(characterLink, "Charakter anpassen"))
        .Replace("{{charakter_link}}", HttpUtility.HtmlEncode(characterLink ?? ""));

    private static string Button(string url, string label) =>
        $"<a href=\"{HttpUtility.HtmlAttributeEncode(url)}\" style=\"display:inline-block;background:#8b0000;color:#ffffff;padding:12px 24px;"
        + $"margin:4px 8px 4px 0;border-radius:5px;text-decoration:none;font-family:sans-serif;font-weight:bold;\">{label}</a>";

    // Betreff ist Klartext: substitute liefert HTML-kodierte Werte, deshalb einmal hin und zurück. Knöpfe gibt es dort nicht.
    public static string Subject(string subject, Func<string, string> substitute) =>
        Regex.Replace(HttpUtility.HtmlDecode(substitute(HttpUtility.HtmlEncode(Regex.Replace(subject, @"\{\{(ticket|charakter)_button\}\}", "")))),
            @"[\r\n]+", " ").Trim();

    // Gesamtpreis wie unter "Meine Buchung": Kategorie, Zusatzbuchungen (bei der Anmeldung und nachgebucht), abzüglich Rabatt.
    private static decimal TotalAmount(InfomailContext ctx)
    {
        var (reg, ev, cat) = (ctx.Reg, ctx.Ev, ctx.Category);
        var total = PriceStages.TicketPrice(reg, ev, cat, PriceStages.Today()).Price ?? 0m;
        var ids = new HashSet<Guid>(ctx.BookedAddonIds);
        if (!string.IsNullOrEmpty(reg.AdditionalBookingIdsJson))
        {
            try { ids.UnionWith(System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson) ?? []); }
            catch { }
        }
        total += ev.AdditionalBookings.Where(b => ids.Contains(b.Id) && b.Price > 0).Sum(b => b.Price!.Value);
        total += reg.AddonCancellationFee is > 0 ? reg.AddonCancellationFee.Value : 0;
        total -= RegistrationPricing.EffectiveDiscount(reg, total);
        total += reg.LateFeeAmount ?? 0;
        return total;
    }
}
