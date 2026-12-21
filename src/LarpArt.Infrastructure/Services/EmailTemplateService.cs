using LarpArt.Application.Interfaces;
using LarpArt.Localization;

namespace LarpArt.Infrastructure.Services;

public class EmailTemplateService : IEmailTemplateService
{
    // Beträge in E-Mails richten sich nach der Sprache der Nachricht (L.Amount), nicht nach der Server-/Container-Kultur
    // (die z.B. auf dem Testserver/im CI-Testlauf invariant/en-US ist): deutsch immer "100,00 €".
    private static string Money(decimal value) => L.T("mail.common.moneyHtml", ("amount", L.Amount(value)));

    // Eingaben von Teilnehmenden und Orga (Namen, Veranstaltungstitel, Ticketarten, Zusatzbuchungen, Bankdaten, Begründungen)
    // sind Klartext: Sie kommen genau einmal kodiert ins HTML, auch als Wert in einem Textbaustein (L.T kodiert nicht).
    // Nur & < > " ' — Umlaute bleiben lesbar. Betreffzeilen sind Klartext und bleiben unkodiert.
    private static string H(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.AsSpan().IndexOfAny("&<>\"'") < 0) return value;
        var sb = new System.Text.StringBuilder(value.Length + 16);
        foreach (var c in value)
            sb.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => c.ToString(),
            });
        return sb.ToString();
    }

    // Link in href: nur http(s), im Attribut kodiert. Alles andere (javascript:, data:, leer) wird zu "#".
    private static string Url(string? url) =>
        url != null && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ? H(url)
            : "#";

    // Klartext mit Zeilenumbrüchen (Begründung, Vorlagentexte) als HTML
    private static string Multiline(string? value) => H(value).Replace("\r\n", "\n").Replace("\n", "<br>");

    private static string Greeting(string firstName) => L.T("mail.common.greeting", ("firstName", H(firstName)));

    private static string WithEvent(string subject, string eventTitle) =>
        L.T("mail.common.subjectWithEvent", ("subject", subject), ("eventTitle", eventTitle));

    // Name der Webseite bzw. Orga (SiteIdentity) über dem Titel der Veranstaltung: Teilnehmende sehen, von wem die Mail kommt,
    // auch wenn der Absender eine Plattform-Adresse ist (Larp-Art-Light). Ohne Namen nichts.
    private static string SiteLine(string? siteName) => string.IsNullOrWhiteSpace(siteName) ? ""
        : $"""<p style="margin:0 0 4px 0;color:#777;font-size:0.95em;font-weight:bold;">{H(siteName.Trim())}</p>""";

    private static string OrganizerRow(string? siteName) => string.IsNullOrWhiteSpace(siteName) ? ""
        : $"<tr><td style=\"padding:4px 0;width:140px;\"><strong>{L.T("mail.common.organizerLabel")}</strong></td><td>{H(siteName.Trim())}</td></tr>";

    public EmailContent RegistrationConfirmation(
        string eventTitle, string firstName, string cryptCode,
        string portalUrl, bool needsApplication, string applicationUrl, DateTime createdAt,
        int? ticketNumber = null, bool waitlisted = false, IReadOnlyList<string>? waitlistedAddons = null,
        bool eventApplication = false, string? siteName = null)
    {
        // Zusatzbuchungen, die bei der Anmeldung schon voll waren: stehen auf ihrer eigenen Warteliste
        var addonWaitlistSection = waitlistedAddons is { Count: > 0 } ? $"""
            <div style="background:#fff4e0;border-left:4px solid #b06a00;padding:16px;margin:24px 0;border-radius:4px;">
              <p style="margin:0 0 6px 0;font-weight:bold;color:#7a4a00;">{L.T("mail.registration.addonWaitlist.title")}</p>
              <p style="margin:0 0 8px 0;color:#7a4a00;font-size:0.95em;">{L.T("mail.registration.addonWaitlist.text")}</p>
              <ul style="margin:0;padding-left:20px;color:#7a4a00;">{string.Concat(waitlistedAddons.Select(n => $"<li>{H(n)}</li>"))}</ul>
            </div>
            """ : "";
        // Anmeldung in eine ausgebuchte Kategorie (Warteliste der Veranstaltung aktiv): eigener Titel und Hinweis
        // Bewerbungsveranstaltung: Die Anmeldung ist die Bewerbung um einen Platz, verbindlich wird sie erst mit der Zulassung
        var heading = waitlisted ? L.T("mail.registration.heading.waitlisted")
            : eventApplication ? L.T("mail.registration.heading.application")
            : L.T("mail.registration.heading.confirmation");
        var intro = waitlisted ? L.T("mail.registration.intro.waitlisted")
            : eventApplication ? L.T("mail.registration.intro.application")
            : L.T("mail.registration.intro.standard");
        var applicationSection = needsApplication && eventApplication ? $"""
            <div style="background:#f0e8d0;border-left:4px solid #7a5500;padding:16px;margin:24px 0;border-radius:4px;">
              <p style="margin:0 0 6px 0;font-weight:bold;color:#5a3c00;">{L.T("mail.application.submit.title")}</p>
              <p style="margin:0 0 14px 0;color:#5a3c00;font-size:0.95em;">
                {L.T("mail.application.submit.text")}
              </p>
              <a href="{Url(applicationUrl)}"
                 style="display:inline-block;background:#7a5500;color:#fff;padding:10px 20px;border-radius:5px;text-decoration:none;font-weight:bold;">
                {L.T("mail.application.submit.button")}
              </a>
            </div>
            """ : needsApplication ? $"""
            <div style="background:#f0e8d0;border-left:4px solid #7a5500;padding:16px;margin:24px 0;border-radius:4px;">
              <p style="margin:0 0 6px 0;font-weight:bold;color:#5a3c00;">{L.T("mail.application.required.headingCharacter")}</p>
              <p style="margin:0 0 14px 0;color:#5a3c00;font-size:0.95em;">
                {L.T("mail.application.submitCharacter.text")}
              </p>
              <a href="{Url(applicationUrl)}"
                 style="display:inline-block;background:#7a5500;color:#fff;padding:10px 20px;border-radius:5px;text-decoration:none;font-weight:bold;">
                {L.T("mail.application.submitCharacter.button")}
              </a>
            </div>
            """ : "";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              {SiteLine(siteName)}
              <h1 style="color:#8b0000;margin-bottom:4px;">{H(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{heading}</h2>
              <p>{Greeting(firstName)}</p>
              <p>{intro}</p>
              {addonWaitlistSection}
              <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px;margin:24px 0;border-radius:4px;">
                {(ticketNumber.HasValue ? $"<p style=\"margin:0 0 4px 0;font-size:0.85em;color:#888;\">{L.T("mail.common.ticketNumberLabel")} <strong style=\"color:#555;\">#{ticketNumber}</strong></p>" : "")}
                <p style="margin:0 0 8px 0;font-weight:bold;">{L.T("mail.registration.accessCodeTitle")}</p>
                <code style="font-size:1.3em;letter-spacing:0.15em;color:#8b0000;">{H(cryptCode)}</code>
              </div>
              <p>{L.T("mail.registration.portalHint")}</p>
              <a href="{Url(portalUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:8px 0;">
                {L.T("mail.common.viewBookingStatus")}
              </a>
              {applicationSection}
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <table style="font-size:0.9em;color:#555;width:100%;">
                {(ticketNumber.HasValue ? $"<tr><td style=\"padding:4px 0;width:140px;\"><strong>{L.T("mail.common.ticketNumberLabel")}</strong></td><td>#{ticketNumber}</td></tr>" : "")}
                <tr><td style="padding:4px 0;width:140px;"><strong>{L.T("mail.common.eventLabel")}</strong></td><td>{H(eventTitle)}</td></tr>
                {OrganizerRow(siteName)}
                <tr><td style="padding:4px 0;"><strong>{L.T("mail.registration.receivedLabel")}</strong></td><td>{L.T("mail.registration.receivedAt", ("dateTime", L.DateAndTime(createdAt)))}</td></tr>
                {(needsApplication ? $"<tr><td style=\"padding:4px 0;\"><strong>{L.T("mail.common.applicationStatusLabel")}</strong></td><td>{L.T("status.application.Missing")}</td></tr>" : "")}
              </table>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">{L.T("mail.registration.keepCodeSafe")}</p>
            </body></html>
            """;

        return new EmailContent(WithEvent(heading, eventTitle), html);
    }

    public EmailContent? StatusChange(
        string eventTitle, string firstName, string cryptCode,
        string status, string? transferNote, string portalUrl,
        string? applicationStatusLabel = null, int? ticketNumber = null, string? ticketCodeHtml = null)
    {
        var (subject, headline, body) = status switch
        {
            "Waitlisted" => (
                L.T("mail.status.waitlisted.subject", ("eventTitle", eventTitle)),
                L.T("mail.status.waitlisted.headline"),
                L.T("mail.status.waitlisted.body")
            ),
            "Paid" => (
                L.T("mail.status.paid.subject", ("eventTitle", eventTitle)),
                L.T("mail.status.paid.headline"),
                L.T("mail.status.paid.body")
            ),
            "PartialPayment" => (
                L.T("mail.status.partialPayment.subject", ("eventTitle", eventTitle)),
                L.T("mail.status.partialPayment.headline"),
                L.T("mail.status.partialPayment.body")
            ),
            "Cancelled" => (
                L.T("mail.status.cancelled.subject", ("eventTitle", eventTitle)),
                L.T("mail.status.cancelled.headline"),
                L.T("mail.status.cancelled.body")
            ),
            "Transferred" => (
                L.T("mail.status.transferred.subject", ("eventTitle", eventTitle)),
                L.T("mail.status.transferred.headline"),
                L.T("mail.status.transferred.body", ("recipient", H(transferNote ?? "–")))
            ),
            _ => ((string?)null, (string?)null, (string?)null)
        };

        if (subject == null) return null;

        var appRow = applicationStatusLabel != null
            ? $"<tr><td style=\"padding:4px 0;\"><strong>{L.T("mail.common.applicationStatusLabel")}</strong></td><td>{applicationStatusLabel}</td></tr>"
            : "";
        var ticketRow = ticketNumber.HasValue
            ? $"<tr><td style=\"padding:4px 0;width:140px;\"><strong>{L.T("mail.common.ticketNumberLabel")}</strong></td><td>#{ticketNumber}</td></tr>"
            : "";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{H(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{headline}</h2>
              <p>{Greeting(firstName)}</p>
              <p>{body}</p>
              {ticketCodeHtml}
              <a href="{Url(portalUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">
                {L.T("mail.common.viewBookingStatus")}
              </a>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <table style="font-size:0.9em;color:#555;width:100%;">
                {ticketRow}
                <tr><td style="padding:4px 0;width:140px;"><strong>{L.T("mail.common.eventLabel")}</strong></td><td>{H(eventTitle)}</td></tr>
                <tr><td style="padding:4px 0;"><strong>{L.T("mail.status.newStatusLabel")}</strong></td><td>{headline}</td></tr>
                {appRow}
              </table>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">
                {L.T("mail.status.accessCodeHint", ("code", $"<code style=\"letter-spacing:0.1em;\">{H(cryptCode)}</code>"))}
              </p>
            </body></html>
            """;

        return new EmailContent(subject, html);
    }

    public EmailContent ApplicationRequired(
        string eventTitle, string firstName, string characterType,
        string applicationUrl, string cryptCode, bool eventApplication = false)
    {
        // Bewerbungsveranstaltung: Die Bewerbung gilt der Teilnahme, nicht einem Charaktertyp
        var heading = eventApplication ? L.T("mail.application.required.headingEvent") : L.T("mail.application.required.headingCharacter");
        var reason = eventApplication
            ? L.T("mail.application.required.reasonEvent")
            : L.T("mail.application.required.reasonCharacter", ("characterType", H(characterType)));
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{H(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{heading}</h2>
              <p>{Greeting(firstName)}</p>
              <p>{reason}</p>
              <a href="{Url(applicationUrl)}"
                 style="display:inline-block;background:#7a5500;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">
                {(eventApplication ? L.T("mail.application.submit.button") : L.T("mail.application.submitCharacter.button"))}
              </a>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">{L.T("mail.common.accessCodeLabel")} <code>{H(cryptCode)}</code></p>
            </body></html>
            """;

        return new EmailContent(WithEvent(heading, eventTitle), html);
    }

    public EmailContent ApplicationAdmitted(string applicantName, string? title, string characterType, string? portalUrl,
        string? applicationEventTitle = null)
    {
        var titleText = string.IsNullOrWhiteSpace(title) ? "" : L.T("mail.application.admitted.titlePart", ("title", H(title)));
        var typeText = string.IsNullOrWhiteSpace(characterType) ? "" : L.T("mail.application.admitted.typePart", ("characterType", H(characterType)));
        var portalSection = portalUrl == null ? ""
            : $"""<a href="{Url(portalUrl)}" style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">{L.T("mail.common.viewBooking")}</a>""";
        // Bewerbungsveranstaltung: Die Zulassung ist die Zusage für die Teilnahme, die Anmeldung wird damit bestätigt
        var eventApplication = applicationEventTitle != null;
        var consequence = eventApplication
            ? L.T("mail.application.admitted.consequenceEvent")
            : L.T("mail.application.admitted.consequenceCharacter");

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{(eventApplication ? H(applicationEventTitle) : L.T("mail.application.kind.character"))}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{L.T("status.application.Admitted")}</h2>
              <p>{Greeting(applicantName)}</p>
              <p>{L.T("mail.application.admitted.text", ("title", titleText), ("type", typeText), ("consequence", consequence))}</p>
              {portalSection}
            </body></html>
            """;

        return new EmailContent(eventApplication
            ? L.T("mail.application.admitted.subjectEvent", ("eventTitle", applicationEventTitle))
            : L.T("mail.application.admitted.subjectCharacter"), html);
    }

    public EmailContent ApplicationReview(
        string applicantName, string characterType, bool accepted,
        string? note, string? portalUrl, bool? admission = null, string? applicationEventTitle = null)
    {
        // Bewerbungsveranstaltung: Die Bewerbung gilt der Teilnahme. Angenommen heißt dort noch nicht dabei, erst die Zulassung.
        var eventApplication = applicationEventTitle != null;
        var statusText = !accepted ? L.T("mail.application.review.status.rejected")
            : admission switch
            {
                true => L.T("mail.application.review.status.acceptedAdmitted"),
                false => L.T("mail.application.review.status.acceptedOpen"),
                _ => L.T("mail.application.review.status.accepted"),
            };
        var admissionText = !accepted ? null : (admission, eventApplication) switch
        {
            (true, true) => L.T("mail.application.review.admission.admittedEvent"),
            (false, true) => L.T("mail.application.review.admission.openEvent"),
            (true, false) => L.T("mail.application.review.admission.admittedCharacter"),
            (false, false) => L.T("mail.application.review.admission.openCharacter"),
            _ => null,
        };
        var admissionSection = admissionText == null ? "" : $"<p>{admissionText}</p>";
        var hasType = !string.IsNullOrWhiteSpace(characterType);
        var subjectOf = eventApplication ? L.T("mail.application.review.applicationForEvent", ("eventTitle", H(applicationEventTitle)))
            : hasType ? L.T("mail.application.review.applicationForType", ("characterType", H(characterType)))
            : L.T("mail.application.review.applicationPlain");

        var noteSection = !string.IsNullOrWhiteSpace(note)
            ? $"<div style=\"background:#f4f4f4;border-left:4px solid #888;padding:12px 16px;margin:16px 0;border-radius:4px;\"><strong>{L.T("mail.application.review.reasonLabel")}</strong> {Multiline(note)}</div>"
            : "";

        var portalSection = portalUrl != null
            ? $"""<a href="{Url(portalUrl)}" style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">{L.T("mail.common.viewBooking")}</a>"""
            : "";

        var kind = eventApplication ? L.T("mail.application.kind.event") : L.T("mail.application.kind.character");
        var subject = (accepted, eventApplication) switch
        {
            (true, true) => L.T("mail.application.review.subject.acceptedEvent"),
            (true, false) => L.T("mail.application.review.subject.acceptedCharacter"),
            (false, true) => L.T("mail.application.review.subject.rejectedEvent"),
            (false, false) => L.T("mail.application.review.subject.rejectedCharacter"),
        };

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{kind}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{(accepted ? "✓" : "✗")} {statusText}</h2>
              <p>{Greeting(applicantName)}</p>
              {(accepted
                ? $"<p>{L.T("mail.application.review.acceptedText", ("application", subjectOf))}</p>"
                : $"<p>{L.T("mail.application.review.rejectedText", ("application", subjectOf))}</p>"
              )}
              {admissionSection}
              {noteSection}
              {(!accepted && !eventApplication ? $"<p>{L.T("mail.application.review.retryHint")}</p>" : "")}
              {portalSection}
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <table style="font-size:0.9em;color:#555;width:100%;">
                {(hasType ? $"<tr><td style=\"padding:4px 0;width:140px;\"><strong>{L.T("mail.application.review.characterTypeLabel")}</strong></td><td>{H(characterType)}</td></tr>" : "")}
                <tr><td style="padding:4px 0;width:140px;"><strong>{L.T("mail.application.review.statusLabel")}</strong></td><td>{statusText}</td></tr>
              </table>
            </body></html>
            """;

        return new EmailContent(subject, html);
    }

    // Beide Mails zeigen das Zahlungsziel gleich: Zahlungsziel und/oder spätester Zahlungseingang.
    private static string DeadlineRows(PaymentDueDates due)
    {
        static string Row(string label, DateTime date) =>
            $"""<tr><td style="padding:6px 0;"><strong>{label}</strong></td><td><strong style="color:#8b0000;">{L.Date(date)}</strong></td></tr>""";
        return (due.Goal is { } goal ? Row(L.T("mail.payment.dueDateLabel"), goal) : "")
            + (due.FixedDeadline is { } fix ? Row(L.T("mail.payment.latestReceiptLabel"), fix) : "");
    }

    // Kontodaten nur, wenn die Veranstaltung Überweisung anbietet (Event.AllowBankTransfer). Alles in der Schrift der Mail,
    // keine Festbreitenschrift für IBAN oder Verwendungszweck.
    private static string BankRows(PaymentRequestData payment)
    {
        if (!payment.HasBankTransfer) return "";
        var bankRow = !string.IsNullOrWhiteSpace(payment.Bank)
            ? $"""<tr><td style="padding:6px 0;"><strong>{L.T("mail.payment.bankLabel")}</strong></td><td>{H(payment.Bank)}</td></tr>"""
            : "";
        return $"""
            <tr><td style="padding:6px 0;width:150px;"><strong>{L.T("mail.payment.accountHolderLabel")}</strong></td><td>{H(payment.Kontoinhaber)}</td></tr>
            <tr><td style="padding:6px 0;"><strong>IBAN:</strong></td><td style="white-space:nowrap;">{H(payment.Iban)}</td></tr>
            <tr><td style="padding:6px 0;"><strong>BIC:</strong></td><td>{H(payment.Bic)}</td></tr>
            {bankRow}
            """;
    }

    // Knopf "Mit PayPal bezahlen" mit vorausgefülltem offenen Betrag. paypal.me kann keinen Verwendungszweck vorbelegen,
    // deshalb der Hinweis, ihn als Nachricht anzugeben. Den Zahlungseingang markiert die Orga weiter von Hand.
    private static string PayPalBlock(PaymentRequestData payment, decimal amountDue, string? purpose, int? ticketNumber, string cryptCode)
    {
        var url = payment.PayPalUrl(amountDue);
        if (url == null) return "";
        var reference = H(purpose
            ?? (ticketNumber.HasValue ? L.T("mail.common.ticketReference", ("number", ticketNumber)) : cryptCode));
        var lead = payment.HasBankTransfer ? L.T("mail.payment.payPal.leadAlternative") : L.T("mail.payment.payPal.leadOnly");
        return $"""
            <div style="margin-top:16px;padding-top:12px;border-top:1px solid #e3d6b0;">
              <p style="margin:0 0 10px 0;color:#5a3c00;">{lead}</p>
              <a href="{Url(url)}"
                 style="display:inline-block;background:#0070ba;color:#fff;padding:10px 20px;border-radius:5px;text-decoration:none;font-weight:bold;">
                {L.T("mail.payment.payPal.button", ("amount", Money(amountDue)))}
              </a>
              <p style="margin:10px 0 0 0;color:#5a3c00;font-size:0.9em;">{L.T("mail.payment.payPal.messageHint", ("reference", $"<strong>{reference}</strong>"))}</p>
            </div>
            """;
    }

    // QR-Code für die Überweisung (TransferQr) über den offenen Betrag; leer ohne Überweisung oder bei ungültiger IBAN
    private static string TransferQrBlock(PaymentRequestData payment, decimal amountDue, string? purpose)
    {
        var src = TransferQr.PngDataUri(payment, amountDue, purpose);
        if (src == null) return "";
        return $"""
            <div style="margin-top:16px;padding-top:12px;border-top:1px solid #e3d6b0;">
              <p style="margin:0 0 10px 0;font-weight:bold;color:#5a3c00;">{L.T("mail.payment.transferQr.title")}</p>
              <img data-embed="png" src="{src}" alt="{L.T("mail.payment.transferQr.alt")}" width="180" height="180" style="display:block;width:180px;height:180px;">
              <p style="margin:10px 0 0 0;color:#5a3c00;font-size:0.85em;">{L.T("mail.payment.transferQr.hint", ("amount", Money(amountDue)))}</p>
            </div>
            """;
    }

    // Fußzeile unter Bestätigung und Zahlungsaufforderung: Ticketnummer (falls vergeben) und Zugangscode
    private static string CodeFooter(int? ticketNumber, string cryptCode) =>
        $"{(ticketNumber.HasValue ? $"{L.T("mail.common.ticketNumberLabel")} <strong style=\"color:#555;\"># {ticketNumber}</strong> &nbsp;·&nbsp; " : "")}{L.T("mail.common.accessCodeLabel")} <code style=\"letter-spacing:0.1em;\">{H(cryptCode)}</code>";

    public EmailContent ConfirmedEmail(
        string eventTitle, string firstName, string lastName, string cryptCode,
        string portalUrl,
        IReadOnlyList<PriceItem> priceItems,
        PaymentRequestData? payment,
        int? ticketNumber = null,
        decimal? paidAmount = null,
        decimal? vatPercent = null,
        DateTime? registrationDate = null,
        string? siteName = null)
    {
        // ── Preisaufschlüsselung ───────────────────────────────────────────────
        var priceSection = "";
        if (priceItems.Count > 0)
        {
            var total = priceItems.Sum(p => p.Price);
            var rows = string.Concat(priceItems.Select(p =>
                $"""<tr><td style="padding:5px 0;color:#333;">{H(p.Name)}</td><td style="text-align:right;padding:5px 0;color:#333;white-space:nowrap;">{Money(p.Price)}</td></tr>"""));

            var totalRow = priceItems.Count > 1
                ? $"""
                  <tr>
                    <td colspan="2"><hr style="border:none;border-top:1px solid #ccc;margin:6px 0;"></td>
                  </tr>
                  <tr>
                    <td style="padding:4px 0;font-weight:bold;">{L.T("mail.payment.total")}</td>
                    <td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{Money(total)}</td>
                  </tr>
                  """
                : "";

            // Angezeigte Preise sind Bruttopreise (inkl. MwSt.) — nur ein erklärender Hinweis,
            // keine gesonderte Netto/Brutto-Aufschlüsselung wie bei der Zahlungsaufforderung.
            var vatNote = vatPercent.HasValue && vatPercent.Value > 0
                ? $"""<tr><td colspan="2" style="padding:4px 0 0 0;color:#777;font-size:0.8em;">{L.T("mail.payment.vatIncluded", ("percent", L.Number(vatPercent.Value, "0.##")))}</td></tr>"""
                : "";

            priceSection = $"""
                <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px 20px;margin:24px 0;border-radius:4px;">
                  <p style="margin:0 0 12px 0;font-weight:bold;">{L.T("mail.payment.yourBooking")}</p>
                  <table style="width:100%;border-collapse:collapse;font-size:0.95em;">
                    {rows}
                    {totalRow}
                    {vatNote}
                  </table>
                </div>
                """;
        }

        // ── Zahlungshinweis ────────────────────────────────────────────────────
        var paymentSection = "";
        if (payment != null && (payment.HasBankTransfer || payment.PayPalMeName != null))
        {
            var total = priceItems.Sum(p => p.Price);
            var amountDue = paidAmount.HasValue ? Math.Max(0m, total - paidAmount.Value) : total;
            var due = payment.DueDates(registrationDate ?? DateTime.UtcNow);
            var deadline = due.Effective is { } effective ? L.Date(effective) : null;

            string Replace(string s) => s
                .Replace("{{vorname}}", firstName)
                .Replace("{{nachname}}", lastName)
                .Replace("{{veranstaltung}}", eventTitle)
                .Replace("{{betrag}}", amountDue > 0 ? L.Money(amountDue) : "")
                .Replace("{{frist}}", deadline ?? "")
                .Replace("{{code}}", cryptCode)
                .Replace("{{ticketnummer}}", ticketNumber?.ToString() ?? "");

            var introHtml = !string.IsNullOrWhiteSpace(payment.IntroText)
                ? $"""<p style="margin:0 0 16px 0;color:#5a3c00;">{Multiline(Replace(L.Content(payment.IntroText)))}</p>"""
                : "";

            var amountLabel = paidAmount.HasValue && paidAmount.Value > 0 ? L.T("mail.payment.remainingAmountLabel") : L.T("mail.payment.amountLabel");
            var amountRow = amountDue > 0
                ? $"""<tr><td style="padding:6px 0;width:150px;"><strong>{amountLabel}</strong></td><td style="font-size:1.1em;font-weight:bold;color:#222;">{Money(amountDue)}</td></tr>"""
                : "";
            var verwendungszweck = payment.Purpose(firstName, lastName, eventTitle, amountDue, deadline, cryptCode, ticketNumber);
            var vwzRow = verwendungszweck != null && payment.HasBankTransfer
                ? $"""<tr><td style="padding:6px 0;"><strong>{L.T("mail.payment.referenceLabel")}</strong></td><td>{H(verwendungszweck)}</td></tr>"""
                : "";
            var deadlineRow = DeadlineRows(due);
            var footerHtml = !string.IsNullOrWhiteSpace(payment.FooterText)
                ? $"""<p style="margin-top:16px;color:#5a3c00;font-size:0.9em;">{Multiline(Replace(L.Content(payment.FooterText)))}</p>"""
                : "";

            paymentSection = $"""
                <div style="background:#f8f4e8;border-left:4px solid #8b6000;padding:20px;margin:24px 0;border-radius:4px;">
                  <p style="margin:0 0 12px 0;font-weight:bold;color:#5a3c00;">{L.T("mail.payment.noteTitle")}</p>
                  {introHtml}
                  <table style="font-size:0.95em;color:#333;width:100%;border-collapse:collapse;">
                    {amountRow}
                    {BankRows(payment)}
                    {vwzRow}
                    {deadlineRow}
                  </table>
                  {TransferQrBlock(payment, amountDue, verwendungszweck)}
                  {PayPalBlock(payment, amountDue, verwendungszweck, ticketNumber, cryptCode)}
                  {footerHtml}
                </div>
                """;
        }

        var organizerTable = string.IsNullOrWhiteSpace(siteName) ? ""
            : $"""<table style="font-size:0.9em;color:#555;width:100%;">{OrganizerRow(siteName)}</table>""";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              {SiteLine(siteName)}
              <h1 style="color:#8b0000;margin-bottom:4px;">{H(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{L.T("mail.registration.confirmed.heading")}</h2>
              <p>{Greeting(firstName)}</p>
              <p>{L.T("mail.registration.confirmed.text", ("eventTitle", H(eventTitle)))}</p>
              {priceSection}
              {paymentSection}
              <a href="{Url(portalUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:8px 0;">
                {L.T("mail.common.viewBooking")}
              </a>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              {organizerTable}
              <p style="font-size:0.8em;color:#999;margin-top:24px;">
                {CodeFooter(ticketNumber, cryptCode)}
              </p>
            </body></html>
            """;

        return new EmailContent(L.T("mail.registration.confirmed.subject", ("eventTitle", eventTitle)), html);
    }

    public EmailContent EventInvitationEmail(string eventTitle, string eventSlug, string siteUrl, string? customMessage = null)
    {
        var registrationUrl = $"{siteUrl.TrimEnd('/')}/events/{eventSlug}/anmelden";
        var msg = string.IsNullOrWhiteSpace(customMessage)
            ? L.T("mail.invitation.event.text", ("eventTitle", H(eventTitle)))
            : H(customMessage);
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{H(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{L.T("mail.invitation.heading")}</h2>
              <p>{msg}</p>
              <p>{L.T("mail.invitation.event.linkHint")}</p>
              <p style="text-align:center;margin:2rem 0;">
                <a href="{Url(registrationUrl)}"
                   style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;">
                  {L.T("mail.invitation.event.button")}
                </a>
              </p>
              <p style="font-size:0.85rem;color:#999;">{L.T("mail.common.copyLink")}<br/>
                <a href="{Url(registrationUrl)}" style="color:#8b0000;">{H(registrationUrl)}</a>
              </p>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;">{L.T("mail.invitation.personal")}</p>
            </body></html>
            """;
        return new EmailContent(L.T("mail.invitation.event.subject", ("eventTitle", eventTitle)), html);
    }

    public EmailContent UserInvitationEmail(string invitationUrl, DateTime expiresAt, string? invitedByEmail = null)
    {
        var byLine = string.IsNullOrWhiteSpace(invitedByEmail)
            ? ""
            : $"<p>{L.T("mail.invitation.user.invitedBy", ("email", H(invitedByEmail)))}</p>";
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{L.T("mail.invitation.heading")}</h1>
              {byLine}
              <p>{L.T("mail.invitation.user.linkHint")}</p>
              <p style="text-align:center;margin:2rem 0;">
                <a href="{Url(invitationUrl)}"
                   style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;">
                  {L.T("mail.invitation.user.button")}
                </a>
              </p>
              <p style="font-size:0.85rem;color:#999;">{L.T("mail.common.copyLink")}<br/>
                <a href="{Url(invitationUrl)}" style="color:#8b0000;">{H(invitationUrl)}</a>
              </p>
              <p style="font-size:0.85rem;color:#999;">{L.T("mail.invitation.user.validUntil", ("date", L.Date(expiresAt)))}</p>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;">{L.T("mail.invitation.personal")}</p>
            </body></html>
            """;
        return new EmailContent(L.T("mail.invitation.user.subject"), html);
    }

    // Feld unter "Deine Buchung": Preisstaffel der gebuchten Ticketart ab der laufenden Stufe, die aktuelle hervorgehoben
    private static string PriceStageSection(PriceStageInfo? info)
    {
        if (info == null || info.Lines.Count < 2) return "";
        var rows = string.Concat(info.Lines.Select(l =>
        {
            var when = l.Until is { } until ? L.T("mail.payment.stages.until", ("date", L.Date(until))) : L.T("mail.payment.stages.after");
            var label = l.Label != null ? $" ({H(l.Label)})" : "";
            var price = l.Price is { } p ? Money(p) : "–";
            var style = l.Current ? "font-weight:bold;color:#222;" : "color:#555;";
            var mark = l.Current ? $" &nbsp;{L.T("mail.payment.stages.current")}" : "";
            return $"""<tr><td style="padding:4px 0;{style}">{when}{label}{mark}</td><td style="text-align:right;padding:4px 0;white-space:nowrap;{style}">{price}</td></tr>""";
        }));
        return $"""
            <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px 20px;margin:0 0 24px 0;border-radius:4px;" data-price-stages>
              <p style="margin:0 0 10px 0;font-weight:bold;">{L.T("mail.payment.stages.title", ("category", H(info.CategoryName)))}</p>
              <table style="width:100%;border-collapse:collapse;font-size:0.95em;">
                {rows}
              </table>
              <p style="margin:10px 0 0 0;font-size:0.85em;color:#555;">{L.T("mail.payment.stages.note")}</p>
            </div>
            """;
    }

    public EmailContent PaymentRequest(
        string eventTitle, string firstName, string lastName, string cryptCode,
        string portalUrl,
        IReadOnlyList<PriceItem> priceItems,
        PaymentRequestData payment,
        int? ticketNumber = null,
        decimal? paidAmount = null,
        decimal? vatPercent = null,
        bool isTest = false,
        DateTime? registrationDate = null,
        PriceStageInfo? priceStages = null)
    {
        var total = priceItems.Sum(p => p.Price);
        var amountDue = paidAmount.HasValue ? Math.Max(0m, total - paidAmount.Value) : total;
        var due = payment.DueDates(registrationDate ?? DateTime.UtcNow);
        var deadline = due.Effective is { } effective ? L.Date(effective) : null;

        string Replace(string s) => s
            .Replace("{{vorname}}", firstName)
            .Replace("{{nachname}}", lastName)
            .Replace("{{veranstaltung}}", eventTitle)
            .Replace("{{betrag}}", amountDue > 0 ? L.Money(amountDue) : "")
            .Replace("{{frist}}", deadline ?? "")
            .Replace("{{code}}", cryptCode)
            .Replace("{{ticketnummer}}", ticketNumber?.ToString() ?? "");

        var priceSection = "";
        if (priceItems.Count > 0)
        {
            var rows = string.Concat(priceItems.Select(p =>
                $"""<tr><td style="padding:5px 0;color:#333;">{H(p.Name)}</td><td style="text-align:right;padding:5px 0;color:#333;white-space:nowrap;">{Money(p.Price)}</td></tr>"""));

            var vatRows = "";
            if (vatPercent.HasValue && vatPercent.Value > 0)
            {
                var netto = Math.Round(total / (1 + vatPercent.Value / 100m), 2);
                var vatAmount = total - netto;
                vatRows = $"""
                    <tr><td colspan="2"><hr style="border:none;border-top:1px solid #ccc;margin:6px 0;"></td></tr>
                    <tr><td style="padding:3px 0;color:#555;font-size:0.88em;">{L.T("mail.payment.netAmount")}</td><td style="text-align:right;padding:3px 0;color:#555;font-size:0.88em;white-space:nowrap;">{Money(netto)}</td></tr>
                    <tr><td style="padding:3px 0;color:#555;font-size:0.88em;">{L.T("mail.payment.vat", ("percent", L.Number(vatPercent.Value, "0.##")))}</td><td style="text-align:right;padding:3px 0;color:#555;font-size:0.88em;white-space:nowrap;">{Money(vatAmount)}</td></tr>
                    <tr><td style="padding:4px 0;font-weight:bold;">{L.T("mail.payment.grossTotal")}</td><td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{Money(total)}</td></tr>
                    """;
            }
            else if (priceItems.Count > 1)
            {
                vatRows = $"""
                    <tr><td colspan="2"><hr style="border:none;border-top:1px solid #ccc;margin:6px 0;"></td></tr>
                    <tr><td style="padding:4px 0;font-weight:bold;">{L.T("mail.payment.total")}</td><td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{Money(total)}</td></tr>
                    """;
            }

            // Schon Bezahltes (z.B. vor einer Nachbuchung) ausweisen, damit der Restbetrag nachvollziehbar ist
            var paidRows = paidAmount is > 0
                ? $"""
                    <tr><td style="padding:4px 0;color:#333;">{L.T("mail.payment.alreadyPaid")}</td><td style="text-align:right;padding:4px 0;color:#333;white-space:nowrap;">−{Money(paidAmount.Value)}</td></tr>
                    <tr><td style="padding:4px 0;font-weight:bold;">{L.T("mail.payment.stillOpen")}</td><td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{Money(amountDue)}</td></tr>
                    """
                : "";

            priceSection = $"""
                <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px 20px;margin:24px 0;border-radius:4px;">
                  <p style="margin:0 0 12px 0;font-weight:bold;">{L.T("mail.payment.yourBooking")}</p>
                  <table style="width:100%;border-collapse:collapse;font-size:0.95em;">
                    {rows}
                    {vatRows}
                    {paidRows}
                  </table>
                </div>
                """;
        }

        var introHtml = !string.IsNullOrWhiteSpace(payment.IntroText)
            ? $"""<p style="color:#5a3c00;margin:0 0 16px 0;">{Multiline(Replace(L.Content(payment.IntroText)))}</p>"""
            : "";
        var amountLabel = paidAmount.HasValue && paidAmount.Value > 0 ? L.T("mail.payment.remainingAmountLabel") : L.T("mail.payment.amountLabel");
        var amountRow = amountDue > 0
            ? $"""<tr><td style="padding:6px 0;width:150px;"><strong>{amountLabel}</strong></td><td style="font-size:1.1em;font-weight:bold;color:#222;">{Money(amountDue)}</td></tr>"""
            : "";
        var vwz = payment.Purpose(firstName, lastName, eventTitle, amountDue, deadline, cryptCode, ticketNumber);
        var vwzRow = vwz != null && payment.HasBankTransfer
            ? $"""<tr><td style="padding:6px 0;"><strong>{L.T("mail.payment.referenceLabel")}</strong></td><td>{H(vwz)}</td></tr>"""
            : "";
        var deadlineRow = DeadlineRows(due);
        var footerHtml = !string.IsNullOrWhiteSpace(payment.FooterText)
            ? $"""<p style="margin-top:16px;color:#5a3c00;font-size:0.9em;">{Multiline(Replace(L.Content(payment.FooterText)))}</p>"""
            : "";

        var subject = !string.IsNullOrWhiteSpace(payment.Subject)
            ? Replace(L.Content(payment.Subject))
            : L.T("mail.payment.subject", ("eventTitle", eventTitle));

        if (isTest) subject = L.T("mail.payment.test.subject", ("subject", subject));

        var testBannerTop = isTest ? $"""
            <div style="background:#7b2d00;color:#fff;padding:14px 20px;margin:-24px -24px 24px -24px;text-align:center;font-weight:bold;font-size:1em;letter-spacing:0.05em;">
              {L.T("mail.payment.test.bannerTop")}
            </div>
            """ : "";

        var testBannerBottom = isTest ? $"""
            <div style="background:#7b2d00;color:#fff;padding:14px 20px;margin:24px -24px -24px -24px;text-align:center;font-weight:bold;font-size:1em;letter-spacing:0.05em;">
              {L.T("mail.payment.test.bannerBottom")}
            </div>
            """ : "";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              {testBannerTop}
              <h1 style="color:#8b0000;margin-bottom:4px;">{H(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{L.T("mail.payment.heading")}</h2>
              <p>{Greeting(firstName)}</p>
              {priceSection}
              {PriceStageSection(priceStages)}
              <div style="background:#f8f4e8;border-left:4px solid #8b6000;padding:20px;margin:24px 0;border-radius:4px;">
                <p style="margin:0 0 12px 0;font-weight:bold;color:#5a3c00;">{L.T("mail.payment.noteTitle")}</p>
                {introHtml}
                <table style="font-size:0.95em;color:#333;width:100%;border-collapse:collapse;">
                  {amountRow}
                  {BankRows(payment)}
                  {vwzRow}
                  {deadlineRow}
                </table>
                {TransferQrBlock(payment, amountDue, vwz)}
                {PayPalBlock(payment, amountDue, vwz, ticketNumber, cryptCode)}
                {footerHtml}
              </div>
              <a href="{Url(portalUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:8px 0;">
                {L.T("mail.common.viewBooking")}
              </a>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;margin-top:24px;">
                {CodeFooter(ticketNumber, cryptCode)}
              </p>
              {testBannerBottom}
            </body></html>
            """;

        return new EmailContent(subject, html);
    }

    public EmailContent RegistrationDeleted(
        string eventTitle, string firstName, string cryptCode)
    {
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{H(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{L.T("mail.registration.deleted.heading")}</h2>
              <p>{Greeting(firstName)}</p>
              <p>{L.T("mail.registration.deleted.text", ("eventTitle", H(eventTitle)))}</p>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;margin-top:24px;">{L.T("mail.registration.deleted.accessCodeLabel")} <code style="letter-spacing:0.1em;">{H(cryptCode)}</code></p>
            </body></html>
            """;

        return new EmailContent(WithEvent(L.T("mail.registration.deleted.heading"), eventTitle), html);
    }

    public EmailContent AccessCodes(string firstName, IReadOnlyList<AccessCodeItem> items)
    {
        var rows = string.Concat(items.Select(i => $"""
            <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px;margin:16px 0;border-radius:4px;">
              <p style="margin:0 0 2px 0;font-weight:bold;">{H(i.EventTitle)}</p>
              <p style="margin:0 0 10px 0;font-size:0.85em;color:#888;">
                {L.Date(i.EventStart)}{(i.TicketNumber.HasValue ? $" · {L.T("mail.common.ticketReference", ("number", i.TicketNumber))}" : "")} · {H(Labels.RegistrationStatus(i.Status))}
              </p>
              <p style="margin:0 0 10px 0;">{L.T("mail.common.accessCodeLabel")} <code style="font-size:1.2em;letter-spacing:0.15em;color:#8b0000;">{H(i.CryptCode)}</code></p>
              <a href="{Url(i.PortalUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:8px 18px;border-radius:5px;text-decoration:none;font-weight:bold;font-size:0.9em;">
                {L.T("mail.common.viewBooking")}
              </a>
            </div>
            """));

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h2 style="color:#8b0000;margin-bottom:4px;">{L.T("mail.accessCodes.heading")}</h2>
              <p>{Greeting(firstName)}</p>
              <p>{L.T("mail.accessCodes.text")}</p>
              {rows}
              <p style="font-size:0.8em;color:#999;margin-top:24px;">{L.T("mail.accessCodes.ignoreHint")}</p>
            </body></html>
            """;

        return new EmailContent(items.Count == 1
            ? L.T("mail.accessCodes.subjectSingle", ("eventTitle", items[0].EventTitle))
            : L.T("mail.accessCodes.heading"), html);
    }

    public EmailContent DataExportLink(string firstName, string downloadUrl, DateTime expiresAtUtc)
    {
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h2 style="color:#8b0000;margin-bottom:4px;">{L.T("mail.dataExport.heading")}</h2>
              <p>{Greeting(firstName)}</p>
              <p>{L.T("mail.dataExport.text")}</p>
              <a href="{Url(downloadUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:10px 22px;border-radius:5px;text-decoration:none;font-weight:bold;margin:12px 0;">
                {L.T("mail.dataExport.button")}
              </a>
              <p style="font-size:0.9em;color:#555;">{L.T("mail.dataExport.validity", ("dateTime", L.DateAndTime(expiresAtUtc)))}</p>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">{L.T("mail.dataExport.ignoreHint")}</p>
            </body></html>
            """;
        return new EmailContent(L.T("mail.dataExport.heading"), html);
    }
}
