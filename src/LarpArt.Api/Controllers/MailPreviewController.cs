using LarpArt.Application.Interfaces;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Einstellungen → Sprachen &amp; Texte → E-Mail-Vorschau: jede automatische E-Mail mit Beispieldaten, in jeder Sprache, mit
/// den angepassten Texten der Instanz. Zum Prüfen von Übersetzungen und Anpassungen, ohne eine Anmeldung durchzuspielen.
/// </summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/texts/admin/mails")]
public class MailPreviewController(IEmailTemplateService templates) : ControllerBase
{
    /// <summary>Die Vorschauen in fester Reihenfolge. Der Name steht unter texts.mails.{id}.</summary>
    public static readonly IReadOnlyList<string> Ids =
    [
        "registration", "registrationWaitlist", "registrationApplication", "confirmed", "paymentRequest",
        "statusPaid", "statusPartialPayment", "statusWaitlisted", "statusCancelled", "statusTransferred",
        "applicationRequired", "applicationAccepted", "applicationAdmitted", "applicationRejected",
        "registrationDeleted", "eventInvitation", "userInvitation", "accessCodes", "dataExport",
    ];

    [HttpGet]
    public IActionResult List() => Ok(Ids.Select(id => new { id, name = L.T("texts.mails." + id) }));

    [HttpGet("{id}")]
    public IActionResult Preview(string id, [FromQuery] string? language, [FromQuery] bool keys = false)
    {
        if (!Ids.Contains(id)) return NotFound(new { error = L.T("texts.unknownMail") });
        using (L.Use(Languages.IsActive(language) ? language : L.Language))
        {
            var (mail, used) = RenderTraced(id, keys);
            return Ok(new { subject = mail.Subject, html = mail.HtmlBody, language = L.Language, keys = used });
        }
    }

    /// <summary>
    /// Rendert die Vorschau und nennt ihre Textbausteine in der Reihenfolge, in der sie in der Mail vorkommen. Mit
    /// <paramref name="showKeys"/> steht in der Mail an jeder Stelle der Schlüssel statt des Textes. Beispieldaten und
    /// Formate (Datum, Betrag) sind keine Bausteine der Mail und bleiben, wie sie sind.
    /// </summary>
    public (EmailContent Mail, IReadOnlyList<string> Keys) RenderTraced(string id, bool showKeys)
    {
        using var trace = L.Trace(showKeys, "texts.sample.", "format.");
        return (Render(id), trace.Keys);
    }

    /// <summary>Rendert eine Vorschau in der laufenden Sprache. Die Beispieldaten sind selbst Texte (texts.sample.*).</summary>
    public EmailContent Render(string id)
    {
        static string S(string key) => L.T("texts.sample." + key);
        const string site = "https://example.org", code = "K7M2-QX9P";
        const int ticket = 42;
        var portal = $"{site}/meine-buchung?code={code}";
        var application = $"{site}/bewerbung?code={code}";
        var eventTitle = S("event");
        var siteName = S("siteName");
        var first = S("firstName");
        var last = S("lastName");
        var created = new DateTime(2026, 3, 14, 18, 30, 0);
        IReadOnlyList<PriceItem> prices = [new(S("ticketType"), 75m), new(S("addon"), 12.5m)];
        var payment = new PaymentRequestData(
            S("paymentSubject"), S("paymentIntro"), S("accountHolder"), "DE00 1234 5678 9012 3456 78", "GENODEF1XXX",
            S("bank"), "{{veranstaltung}} – {{vorname}} {{nachname}} – {{ticketnummer}}", 14, S("paymentFooter"));

        return id switch
        {
            "registration" => templates.RegistrationConfirmation(eventTitle, first, code, portal, false, application, created, ticket, siteName: siteName),
            "registrationWaitlist" => templates.RegistrationConfirmation(eventTitle, first, code, portal, false, application, created, ticket,
                waitlisted: true, waitlistedAddons: [S("addon")], siteName: siteName),
            "registrationApplication" => templates.RegistrationConfirmation(eventTitle, first, code, portal, true, application, created, ticket, siteName: siteName),
            "confirmed" => templates.ConfirmedEmail(eventTitle, first, last, code, portal, prices, payment, ticket, registrationDate: created, siteName: siteName),
            "paymentRequest" => templates.PaymentRequest(eventTitle, first, last, code, portal, prices, payment, ticket, registrationDate: created),
            "statusPaid" => templates.StatusChange(eventTitle, first, code, "Paid", null, portal, ticketNumber: ticket)!,
            "statusPartialPayment" => templates.StatusChange(eventTitle, first, code, "PartialPayment", null, portal, ticketNumber: ticket)!,
            "statusWaitlisted" => templates.StatusChange(eventTitle, first, code, "Waitlisted", null, portal, ticketNumber: ticket)!,
            "statusCancelled" => templates.StatusChange(eventTitle, first, code, "Cancelled", null, portal, ticketNumber: ticket)!,
            "statusTransferred" => templates.StatusChange(eventTitle, first, code, "Transferred", S("transferTo"), portal, ticketNumber: ticket)!,
            "applicationRequired" => templates.ApplicationRequired(eventTitle, first, S("characterType"), application, code),
            "applicationAccepted" => templates.ApplicationReview(first, S("characterType"), true, null, portal, admission: false),
            "applicationAdmitted" => templates.ApplicationAdmitted(first, S("characterName"), S("characterType"), portal),
            "applicationRejected" => templates.ApplicationReview(first, S("characterType"), false, S("rejectionNote"), portal),
            "registrationDeleted" => templates.RegistrationDeleted(eventTitle, first, code),
            "eventInvitation" => templates.EventInvitationEmail(eventTitle, "beispiel", site, S("invitationMessage")),
            "userInvitation" => templates.UserInvitationEmail($"{site}/einladung?token=…", created.AddDays(7), "orga@example.org"),
            "accessCodes" => templates.AccessCodes(first, [new AccessCodeItem(eventTitle, created.AddMonths(3), code, ticket, "Confirmed", portal)]),
            "dataExport" => templates.DataExportLink(first, $"{site}/api/…", created.AddDays(1)),
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
    }
}
