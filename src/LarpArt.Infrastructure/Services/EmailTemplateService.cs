using System.Globalization;
using LarpArt.Application.Interfaces;

namespace LarpArt.Infrastructure.Services;

public class EmailTemplateService : IEmailTemplateService
{
    // Beträge in E-Mails müssen immer als "100,00 €" erscheinen, unabhängig von der
    // Server-/Container-Kultur (die z.B. auf dem Testserver/im CI-Testlauf invariant/en-US ist, nicht
    // de-DE) — deshalb hier explizit statt über die ambiente CultureInfo bei $"{x:0.00}".
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    public EmailContent RegistrationConfirmation(
        string eventTitle, string firstName, string cryptCode,
        string portalUrl, bool needsApplication, string applicationUrl, DateTime createdAt,
        int? ticketNumber = null, bool waitlisted = false, IReadOnlyList<string>? waitlistedAddons = null)
    {
        // Zusatzbuchungen, die bei der Anmeldung schon voll waren: stehen auf ihrer eigenen Warteliste
        var addonWaitlistSection = waitlistedAddons is { Count: > 0 } ? $"""
            <div style="background:#fff4e0;border-left:4px solid #b06a00;padding:16px;margin:24px 0;border-radius:4px;">
              <p style="margin:0 0 6px 0;font-weight:bold;color:#7a4a00;">Warteliste für Zusatzbuchungen</p>
              <p style="margin:0 0 8px 0;color:#7a4a00;font-size:0.95em;">Diese Zusatzbuchungen sind derzeit ausgebucht. Du stehst auf der Warteliste und rückst automatisch nach, sobald ein Platz frei wird — bis dahin werden sie nicht berechnet:</p>
              <ul style="margin:0;padding-left:20px;color:#7a4a00;">{string.Concat(waitlistedAddons.Select(n => $"<li>{System.Net.WebUtility.HtmlEncode(n)}</li>"))}</ul>
            </div>
            """ : "";
        // Anmeldung in eine ausgebuchte Kategorie (Warteliste der Veranstaltung aktiv): eigener Titel und Hinweis
        var heading = waitlisted ? "Anmeldung auf Warteliste" : "Anmeldebestätigung";
        var intro = waitlisted
            ? "deine Anmeldung ist bei uns eingegangen. Die gewählte Kategorie ist derzeit ausgebucht – du stehst auf der <strong>Warteliste</strong>. Wir melden uns, sobald ein Platz für dich frei wird."
            : "deine Anmeldung ist bei uns eingegangen und wird geprüft. Sobald sie bearbeitet wurde, erhältst du eine weitere Nachricht.";
        var applicationSection = needsApplication ? $"""
            <div style="background:#f0e8d0;border-left:4px solid #7a5500;padding:16px;margin:24px 0;border-radius:4px;">
              <p style="margin:0 0 6px 0;font-weight:bold;color:#5a3c00;">Charakter-Bewerbung erforderlich</p>
              <p style="margin:0 0 14px 0;color:#5a3c00;font-size:0.95em;">
                Da du keinen Standardcharakter spielst, bitten wir dich, eine kurze Charakter-Bewerbung einzureichen.
              </p>
              <a href="{applicationUrl}"
                 style="display:inline-block;background:#7a5500;color:#fff;padding:10px 20px;border-radius:5px;text-decoration:none;font-weight:bold;">
                Charakter-Bewerbung einreichen →
              </a>
            </div>
            """ : "";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{eventTitle}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{heading}</h2>
              <p>Hallo {firstName},</p>
              <p>{intro}</p>
              {addonWaitlistSection}
              <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px;margin:24px 0;border-radius:4px;">
                {(ticketNumber.HasValue ? $"<p style=\"margin:0 0 4px 0;font-size:0.85em;color:#888;\">Ticketnummer: <strong style=\"color:#555;\">#{ticketNumber}</strong></p>" : "")}
                <p style="margin:0 0 8px 0;font-weight:bold;">Dein persönlicher Zugangscode:</p>
                <code style="font-size:1.3em;letter-spacing:0.15em;color:#8b0000;">{cryptCode}</code>
              </div>
              <p>Mit diesem Code und deiner E-Mail-Adresse kannst du den Status deiner Buchung jederzeit einsehen:</p>
              <a href="{portalUrl}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:8px 0;">
                Buchungsstatus ansehen →
              </a>
              {applicationSection}
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <table style="font-size:0.9em;color:#555;width:100%;">
                {(ticketNumber.HasValue ? $"<tr><td style=\"padding:4px 0;width:140px;\"><strong>Ticketnummer:</strong></td><td>#{ticketNumber}</td></tr>" : "")}
                <tr><td style="padding:4px 0;width:140px;"><strong>Veranstaltung:</strong></td><td>{eventTitle}</td></tr>
                <tr><td style="padding:4px 0;"><strong>Eingegangen:</strong></td><td>{createdAt:dd.MM.yyyy HH:mm} Uhr</td></tr>
                {(needsApplication ? "<tr><td style=\"padding:4px 0;\"><strong>Bewerbungsstatus:</strong></td><td>Noch nicht eingereicht</td></tr>" : "")}
              </table>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">Bitte bewahre diesen Code sicher auf. Er ist dein einziger Zugang zum Buchungsportal.</p>
            </body></html>
            """;

        return new EmailContent($"{heading} – {eventTitle}", html);
    }

    public EmailContent? StatusChange(
        string eventTitle, string firstName, string cryptCode,
        string status, string? transferNote, string portalUrl,
        string? applicationStatusLabel = null, int? ticketNumber = null, string? ticketCodeHtml = null)
    {
        var (subject, headline, body) = status switch
        {
            "Waitlisted" => (
                $"Warteliste – {eventTitle}",
                "Du bist auf der Warteliste.",
                "Leider sind aktuell keine freien Plätze verfügbar. Wir benachrichtigen dich sofort, sobald ein Platz für dich frei wird."
            ),
            "Paid" => (
                $"Zahlung eingegangen – {eventTitle}",
                "Deine Zahlung ist eingegangen.",
                "Wir haben den vollständigen Betrag erhalten. Du musst nichts weiter tun."
            ),
            "PartialPayment" => (
                $"Teilzahlung eingegangen – {eventTitle}",
                "Deine Teilzahlung ist eingegangen.",
                "Wir haben eine Teilzahlung erhalten. Bitte stelle sicher, dass der Restbetrag rechtzeitig überwiesen wird."
            ),
            "Cancelled" => (
                $"Anmeldung storniert – {eventTitle}",
                "Deine Anmeldung wurde storniert.",
                "Deine Anmeldung wurde von uns storniert. Wenn du Fragen dazu hast, melde dich gerne bei uns."
            ),
            "Transferred" => (
                $"Ticket übertragen – {eventTitle}",
                "Dein Ticket wurde als übertragen markiert.",
                $"Dein Ticket wurde übertragen an: {transferNote ?? "–"}."
            ),
            _ => (null, null, null)
        };

        if (subject == null) return null;

        var appRow = applicationStatusLabel != null
            ? $"<tr><td style=\"padding:4px 0;\"><strong>Bewerbungsstatus:</strong></td><td>{applicationStatusLabel}</td></tr>"
            : "";
        var ticketRow = ticketNumber.HasValue
            ? $"<tr><td style=\"padding:4px 0;width:140px;\"><strong>Ticketnummer:</strong></td><td>#{ticketNumber}</td></tr>"
            : "";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{eventTitle}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{headline}</h2>
              <p>Hallo {firstName},</p>
              <p>{body}</p>
              {ticketCodeHtml}
              <a href="{portalUrl}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">
                Buchungsstatus ansehen →
              </a>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <table style="font-size:0.9em;color:#555;width:100%;">
                {ticketRow}
                <tr><td style="padding:4px 0;width:140px;"><strong>Veranstaltung:</strong></td><td>{eventTitle}</td></tr>
                <tr><td style="padding:4px 0;"><strong>Neuer Status:</strong></td><td>{headline}</td></tr>
                {appRow}
              </table>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">
                Mit deinem Zugangscode <code style="letter-spacing:0.1em;">{cryptCode}</code> kannst du deine Buchung jederzeit einsehen.
              </p>
            </body></html>
            """;

        return new EmailContent(subject, html);
    }

    public EmailContent ApplicationRequired(
        string eventTitle, string firstName, string characterType,
        string applicationUrl, string cryptCode)
    {
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{eventTitle}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">Charakter-Bewerbung erforderlich</h2>
              <p>Hallo {firstName},</p>
              <p>dein Charaktertyp <strong>{characterType}</strong> erfordert eine Bewerbung. Bitte reiche sie über den folgenden Link ein:</p>
              <a href="{applicationUrl}"
                 style="display:inline-block;background:#7a5500;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">
                Charakter-Bewerbung einreichen →
              </a>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">Zugangscode: <code>{cryptCode}</code></p>
            </body></html>
            """;

        return new EmailContent($"Charakter-Bewerbung erforderlich – {eventTitle}", html);
    }

    public EmailContent ApplicationAdmitted(string applicantName, string? title, string characterType, string? portalUrl)
    {
        static string Html(string? value) => System.Net.WebUtility.HtmlEncode(value ?? "");
        var titleText = string.IsNullOrWhiteSpace(title) ? "" : $" „{Html(title)}“";
        var typeText = string.IsNullOrWhiteSpace(characterType) ? "" : $" für den Charaktertyp <strong>{Html(characterType)}</strong>";
        var portalSection = portalUrl == null ? ""
            : $"""<a href="{Html(portalUrl)}" style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">Buchung ansehen →</a>""";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">Charakter-Bewerbung</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">✓ Zugelassen</h2>
              <p>Hallo {Html(applicantName)},</p>
              <p>deine Bewerbung{titleText}{typeText} ist <strong style="color:#1a6a1a;">zugelassen</strong>. Mit diesem Charakter nimmst du an der Veranstaltung teil!</p>
              {portalSection}
            </body></html>
            """;

        return new EmailContent("Dein Charakter ist zugelassen!", html);
    }

    public EmailContent ApplicationReview(
        string applicantName, string characterType, bool accepted,
        string? note, string? portalUrl, bool? admission = null)
    {
        var statusText = !accepted ? "Abgelehnt"
            : admission switch { true => "Angenommen und zugelassen", false => "Angenommen, Zulassung offen", _ => "Angenommen" };
        var admissionSection = !accepted ? "" : admission switch
        {
            true => "<p>Du bist mit diesem Charakter <strong>zugelassen</strong>: Mit ihm nimmst du an der Veranstaltung teil.</p>",
            false => "<p><strong>Die Zulassung ist noch offen.</strong> Die Orga entscheidet später, mit welchem angenommenen Charakter du an der Veranstaltung teilnimmst, zum Beispiel nach einer Losung. Den aktuellen Stand siehst du in deiner Buchung.</p>",
            _ => "",
        };

        var noteSection = !string.IsNullOrWhiteSpace(note)
            ? $"<div style=\"background:#f4f4f4;border-left:4px solid #888;padding:12px 16px;margin:16px 0;border-radius:4px;\"><strong>Begründung:</strong> {note}</div>"
            : "";

        var portalSection = portalUrl != null
            ? $"""<a href="{portalUrl}" style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:16px 0;">Buchung ansehen →</a>"""
            : "";

        var subject = accepted
            ? "Deine Charakter-Bewerbung wurde angenommen!"
            : "Deine Charakter-Bewerbung wurde abgelehnt";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">Charakter-Bewerbung</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">{(accepted ? "✓" : "✗")} {statusText}</h2>
              <p>Hallo {applicantName},</p>
              {(accepted
                ? $"<p>wir freuen uns, dir mitteilen zu können, dass deine Bewerbung für den Charaktertyp <strong>{characterType}</strong> <strong style=\"color:#1a6a1a;\">angenommen</strong> wurde!</p>"
                : $"<p>leider müssen wir dir mitteilen, dass deine Bewerbung für den Charaktertyp <strong>{characterType}</strong> <strong style=\"color:#8b0000;\">nicht angenommen</strong> werden konnte.</p>"
              )}
              {admissionSection}
              {noteSection}
              {(!accepted ? "<p>Du kannst über dein Buchungsportal einen anderen Charaktertyp wählen und erneut bewerben.</p>" : "")}
              {portalSection}
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <table style="font-size:0.9em;color:#555;width:100%;">
                <tr><td style="padding:4px 0;width:140px;"><strong>Charaktertyp:</strong></td><td>{characterType}</td></tr>
                <tr><td style="padding:4px 0;"><strong>Status:</strong></td><td>{statusText}</td></tr>
              </table>
            </body></html>
            """;

        return new EmailContent(subject, html);
    }

    // Beide Mails zeigen das Zahlungsziel gleich: Zahlungsziel und/oder spätester Zahlungseingang.
    private static string DeadlineRows(PaymentDueDates due)
    {
        static string Row(string label, DateTime date) =>
            $"""<tr><td style="padding:6px 0;"><strong>{label}:</strong></td><td><strong style="color:#8b0000;">{date:dd.MM.yyyy}</strong></td></tr>""";
        return (due.Goal is { } goal ? Row("Zahlungsziel", goal) : "") + (due.FixedDeadline is { } fix ? Row("Spätester Zahlungseingang", fix) : "");
    }

    // Kontodaten nur, wenn die Veranstaltung Überweisung anbietet (Event.AllowBankTransfer)
    private static string BankRows(PaymentRequestData payment)
    {
        if (!payment.HasBankTransfer) return "";
        var bankRow = !string.IsNullOrWhiteSpace(payment.Bank)
            ? $"""<tr><td style="padding:6px 0;"><strong>Bank:</strong></td><td>{payment.Bank}</td></tr>"""
            : "";
        return $"""
            <tr><td style="padding:6px 0;width:150px;"><strong>Kontoinhaber:</strong></td><td>{payment.Kontoinhaber}</td></tr>
            <tr><td style="padding:6px 0;"><strong>IBAN:</strong></td><td><code style="letter-spacing:0.1em;">{payment.Iban}</code></td></tr>
            <tr><td style="padding:6px 0;"><strong>BIC:</strong></td><td>{payment.Bic}</td></tr>
            {bankRow}
            """;
    }

    // Knopf "Mit PayPal bezahlen" mit vorausgefülltem offenen Betrag. paypal.me kann keinen Verwendungszweck vorbelegen,
    // deshalb der Hinweis, ihn als Nachricht anzugeben. Den Zahlungseingang markiert die Orga weiter von Hand.
    private static string PayPalBlock(PaymentRequestData payment, decimal amountDue, string? purpose, int? ticketNumber, string cryptCode)
    {
        var url = payment.PayPalUrl(amountDue);
        if (url == null) return "";
        var reference = System.Net.WebUtility.HtmlEncode(purpose ?? (ticketNumber.HasValue ? $"Ticket #{ticketNumber}" : cryptCode));
        var lead = payment.HasBankTransfer ? "Oder bezahle per PayPal:" : "Bezahle bitte per PayPal:";
        return $"""
            <div style="margin-top:16px;padding-top:12px;border-top:1px solid #e3d6b0;">
              <p style="margin:0 0 10px 0;color:#5a3c00;">{lead}</p>
              <a href="{url}"
                 style="display:inline-block;background:#0070ba;color:#fff;padding:10px 20px;border-radius:5px;text-decoration:none;font-weight:bold;">
                Mit PayPal bezahlen ({amountDue.ToString("0.00", De)}&nbsp;€)
              </a>
              <p style="margin:10px 0 0 0;color:#5a3c00;font-size:0.9em;">Bitte gib bei PayPal als Nachricht an: <code style="letter-spacing:0.05em;">{reference}</code></p>
            </div>
            """;
    }

    public EmailContent ConfirmedEmail(
        string eventTitle, string firstName, string lastName, string cryptCode,
        string portalUrl,
        IReadOnlyList<PriceItem> priceItems,
        PaymentRequestData? payment,
        int? ticketNumber = null,
        decimal? paidAmount = null,
        decimal? vatPercent = null,
        DateTime? registrationDate = null)
    {
        // ── Preisaufschlüsselung ───────────────────────────────────────────────
        var priceSection = "";
        if (priceItems.Count > 0)
        {
            var total = priceItems.Sum(p => p.Price);
            var rows = string.Concat(priceItems.Select(p =>
                $"""<tr><td style="padding:5px 0;color:#333;">{p.Name}</td><td style="text-align:right;padding:5px 0;color:#333;white-space:nowrap;">{p.Price.ToString("0.00", De)}&nbsp;€</td></tr>"""));

            var totalRow = priceItems.Count > 1
                ? $"""
                  <tr>
                    <td colspan="2"><hr style="border:none;border-top:1px solid #ccc;margin:6px 0;"></td>
                  </tr>
                  <tr>
                    <td style="padding:4px 0;font-weight:bold;">Gesamt</td>
                    <td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{total.ToString("0.00", De)}&nbsp;€</td>
                  </tr>
                  """
                : "";

            // Angezeigte Preise sind Bruttopreise (inkl. MwSt.) — nur ein erklärender Hinweis,
            // keine gesonderte Netto/Brutto-Aufschlüsselung wie bei der Zahlungsaufforderung.
            var vatNote = vatPercent.HasValue && vatPercent.Value > 0
                ? $"""<tr><td colspan="2" style="padding:4px 0 0 0;color:#777;font-size:0.8em;">inkl. {vatPercent.Value.ToString("0.##", De)}&nbsp;% MwSt.</td></tr>"""
                : "";

            priceSection = $"""
                <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px 20px;margin:24px 0;border-radius:4px;">
                  <p style="margin:0 0 12px 0;font-weight:bold;">Deine Buchung</p>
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
            var deadline = due.Effective?.ToString("dd.MM.yyyy");

            string Replace(string s) => s
                .Replace("{{vorname}}", firstName)
                .Replace("{{nachname}}", lastName)
                .Replace("{{veranstaltung}}", eventTitle)
                .Replace("{{betrag}}", amountDue > 0 ? $"{amountDue.ToString("0.00", De)} €" : "")
                .Replace("{{frist}}", deadline ?? "")
                .Replace("{{code}}", cryptCode)
                .Replace("{{ticketnummer}}", ticketNumber?.ToString() ?? "");

            var introHtml = !string.IsNullOrWhiteSpace(payment.IntroText)
                ? $"""<p style="margin:0 0 16px 0;color:#5a3c00;">{Replace(payment.IntroText).Replace("\n", "<br>")}</p>"""
                : "";

            var amountLabel = paidAmount.HasValue && paidAmount.Value > 0 ? "Restbetrag:" : "Betrag:";
            var amountRow = amountDue > 0
                ? $"""<tr><td style="padding:6px 0;width:150px;"><strong>{amountLabel}</strong></td><td style="font-size:1.1em;font-weight:bold;color:#222;">{amountDue.ToString("0.00", De)}&nbsp;€</td></tr>"""
                : "";
            var verwendungszweck = payment.Purpose(firstName, lastName, eventTitle, amountDue, deadline, cryptCode, ticketNumber);
            var vwzRow = verwendungszweck != null && payment.HasBankTransfer
                ? $"""<tr><td style="padding:6px 0;"><strong>Verwendungszweck:</strong></td><td><code style="letter-spacing:0.05em;">{verwendungszweck}</code></td></tr>"""
                : "";
            var deadlineRow = DeadlineRows(due);
            var footerHtml = !string.IsNullOrWhiteSpace(payment.FooterText)
                ? $"""<p style="margin-top:16px;color:#5a3c00;font-size:0.9em;">{Replace(payment.FooterText).Replace("\n", "<br>")}</p>"""
                : "";

            paymentSection = $"""
                <div style="background:#f8f4e8;border-left:4px solid #8b6000;padding:20px;margin:24px 0;border-radius:4px;">
                  <p style="margin:0 0 12px 0;font-weight:bold;color:#5a3c00;">Zahlungshinweis</p>
                  {introHtml}
                  <table style="font-size:0.95em;color:#333;width:100%;border-collapse:collapse;">
                    {amountRow}
                    {BankRows(payment)}
                    {vwzRow}
                    {deadlineRow}
                  </table>
                  {PayPalBlock(payment, amountDue, verwendungszweck, ticketNumber, cryptCode)}
                  {footerHtml}
                </div>
                """;
        }

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{eventTitle}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">Anmeldung bestätigt!</h2>
              <p>Hallo {firstName},</p>
              <p>wir freuen uns, dich bei <strong>{eventTitle}</strong> begrüßen zu dürfen. Weitere Informationen erhältst du rechtzeitig vor dem Event.</p>
              {priceSection}
              {paymentSection}
              <a href="{portalUrl}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:8px 0;">
                Buchung ansehen →
              </a>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;margin-top:24px;">
                {(ticketNumber.HasValue ? $"Ticketnummer: <strong style=\"color:#555;\"># {ticketNumber}</strong> &nbsp;·&nbsp; " : "")}Zugangscode: <code style="letter-spacing:0.1em;">{cryptCode}</code>
              </p>
            </body></html>
            """;

        return new EmailContent($"Anmeldung bestätigt – {eventTitle}", html);
    }

    public EmailContent EventInvitationEmail(string eventTitle, string eventSlug, string siteUrl, string? customMessage = null)
    {
        var registrationUrl = $"{siteUrl.TrimEnd('/')}/events/{eventSlug}/anmelden";
        var msg = string.IsNullOrWhiteSpace(customMessage)
            ? $"Du wurdest zur Veranstaltung <strong>{System.Web.HttpUtility.HtmlEncode(eventTitle)}</strong> eingeladen."
            : System.Web.HttpUtility.HtmlEncode(customMessage);
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">{System.Web.HttpUtility.HtmlEncode(eventTitle)}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">Einladung</h2>
              <p>{msg}</p>
              <p>Klicke auf den folgenden Link, um dich direkt anzumelden:</p>
              <p style="text-align:center;margin:2rem 0;">
                <a href="{registrationUrl}"
                   style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;">
                  Jetzt anmelden →
                </a>
              </p>
              <p style="font-size:0.85rem;color:#999;">Oder kopiere diesen Link in deinen Browser:<br/>
                <a href="{registrationUrl}" style="color:#8b0000;">{registrationUrl}</a>
              </p>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;">Diese Einladung ist persönlich und nicht übertragbar.</p>
            </body></html>
            """;
        return new EmailContent($"Einladung: {eventTitle}", html);
    }

    public EmailContent UserInvitationEmail(string invitationUrl, DateTime expiresAt, string? invitedByEmail = null)
    {
        var byLine = string.IsNullOrWhiteSpace(invitedByEmail)
            ? ""
            : $"<p>Du wurdest von <strong>{System.Web.HttpUtility.HtmlEncode(invitedByEmail)}</strong> eingeladen.</p>";
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h1 style="color:#8b0000;margin-bottom:4px;">Einladung</h1>
              {byLine}
              <p>Klicke auf den folgenden Link, um dein Benutzerkonto anzulegen:</p>
              <p style="text-align:center;margin:2rem 0;">
                <a href="{invitationUrl}"
                   style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;">
                  Konto erstellen →
                </a>
              </p>
              <p style="font-size:0.85rem;color:#999;">Oder kopiere diesen Link in deinen Browser:<br/>
                <a href="{invitationUrl}" style="color:#8b0000;">{invitationUrl}</a>
              </p>
              <p style="font-size:0.85rem;color:#999;">Der Link ist gültig bis {expiresAt:dd.MM.yyyy}.</p>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;">Diese Einladung ist persönlich und nicht übertragbar.</p>
            </body></html>
            """;
        return new EmailContent("Einladung zur Registrierung", html);
    }

    // Feld unter "Deine Buchung": Preisstaffel der gebuchten Ticketart ab der laufenden Stufe, die aktuelle hervorgehoben
    private static string PriceStageSection(PriceStageInfo? info)
    {
        if (info == null || info.Lines.Count < 2) return "";
        string Esc(string s) => System.Net.WebUtility.HtmlEncode(s);
        var rows = string.Concat(info.Lines.Select(l =>
        {
            var when = l.Until is { } until ? $"bis {until.ToString("dd.MM.yyyy", De)}" : "danach";
            var label = l.Label != null ? $" ({Esc(l.Label)})" : "";
            var price = l.Price is { } p ? $"{p.ToString("0.00", De)}&nbsp;€" : "–";
            var style = l.Current ? "font-weight:bold;color:#222;" : "color:#555;";
            var mark = l.Current ? " &nbsp;← aktuell" : "";
            return $"""<tr><td style="padding:4px 0;{style}">{when}{label}{mark}</td><td style="text-align:right;padding:4px 0;white-space:nowrap;{style}">{price}</td></tr>""";
        }));
        return $"""
            <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px 20px;margin:0 0 24px 0;border-radius:4px;" data-price-stages>
              <p style="margin:0 0 10px 0;font-weight:bold;">Preisstaffel für {Esc(info.CategoryName)}</p>
              <table style="width:100%;border-collapse:collapse;font-size:0.95em;">
                {rows}
              </table>
              <p style="margin:10px 0 0 0;font-size:0.85em;color:#555;">Es gilt der Preis der Stufe, in der deine Zahlung vollständig eingegangen ist. Teilzahlungen sichern den Preis nicht.</p>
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
        var deadline = due.Effective?.ToString("dd.MM.yyyy");

        string Replace(string s) => s
            .Replace("{{vorname}}", firstName)
            .Replace("{{nachname}}", lastName)
            .Replace("{{veranstaltung}}", eventTitle)
            .Replace("{{betrag}}", amountDue > 0 ? $"{amountDue.ToString("0.00", De)} €" : "")
            .Replace("{{frist}}", deadline ?? "")
            .Replace("{{code}}", cryptCode)
            .Replace("{{ticketnummer}}", ticketNumber?.ToString() ?? "");

        var priceSection = "";
        if (priceItems.Count > 0)
        {
            var rows = string.Concat(priceItems.Select(p =>
                $"""<tr><td style="padding:5px 0;color:#333;">{p.Name}</td><td style="text-align:right;padding:5px 0;color:#333;white-space:nowrap;">{p.Price.ToString("0.00", De)}&nbsp;€</td></tr>"""));

            var vatRows = "";
            if (vatPercent.HasValue && vatPercent.Value > 0)
            {
                var netto = Math.Round(total / (1 + vatPercent.Value / 100m), 2);
                var vatAmount = total - netto;
                vatRows = $"""
                    <tr><td colspan="2"><hr style="border:none;border-top:1px solid #ccc;margin:6px 0;"></td></tr>
                    <tr><td style="padding:3px 0;color:#555;font-size:0.88em;">Nettobetrag</td><td style="text-align:right;padding:3px 0;color:#555;font-size:0.88em;white-space:nowrap;">{netto.ToString("0.00", De)}&nbsp;€</td></tr>
                    <tr><td style="padding:3px 0;color:#555;font-size:0.88em;">MwSt. ({vatPercent.Value.ToString("0.##", De)}&nbsp;%)</td><td style="text-align:right;padding:3px 0;color:#555;font-size:0.88em;white-space:nowrap;">{vatAmount.ToString("0.00", De)}&nbsp;€</td></tr>
                    <tr><td style="padding:4px 0;font-weight:bold;">Brutto gesamt</td><td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{total.ToString("0.00", De)}&nbsp;€</td></tr>
                    """;
            }
            else if (priceItems.Count > 1)
            {
                vatRows = $"""
                    <tr><td colspan="2"><hr style="border:none;border-top:1px solid #ccc;margin:6px 0;"></td></tr>
                    <tr><td style="padding:4px 0;font-weight:bold;">Gesamt</td><td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{total.ToString("0.00", De)}&nbsp;€</td></tr>
                    """;
            }

            // Schon Bezahltes (z.B. vor einer Nachbuchung) ausweisen, damit der Restbetrag nachvollziehbar ist
            var paidRows = paidAmount is > 0
                ? $"""
                    <tr><td style="padding:4px 0;color:#333;">Bereits bezahlt</td><td style="text-align:right;padding:4px 0;color:#333;white-space:nowrap;">−{paidAmount.Value.ToString("0.00", De)}&nbsp;€</td></tr>
                    <tr><td style="padding:4px 0;font-weight:bold;">Noch offen</td><td style="text-align:right;padding:4px 0;font-weight:bold;white-space:nowrap;">{amountDue.ToString("0.00", De)}&nbsp;€</td></tr>
                    """
                : "";

            priceSection = $"""
                <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px 20px;margin:24px 0;border-radius:4px;">
                  <p style="margin:0 0 12px 0;font-weight:bold;">Deine Buchung</p>
                  <table style="width:100%;border-collapse:collapse;font-size:0.95em;">
                    {rows}
                    {vatRows}
                    {paidRows}
                  </table>
                </div>
                """;
        }

        var introHtml = !string.IsNullOrWhiteSpace(payment.IntroText)
            ? $"""<p style="color:#5a3c00;margin:0 0 16px 0;">{Replace(payment.IntroText).Replace("\n", "<br>")}</p>"""
            : "";
        var amountLabel = paidAmount.HasValue && paidAmount.Value > 0 ? "Restbetrag:" : "Betrag:";
        var amountRow = amountDue > 0
            ? $"""<tr><td style="padding:6px 0;width:150px;"><strong>{amountLabel}</strong></td><td style="font-size:1.1em;font-weight:bold;color:#222;">{amountDue.ToString("0.00", De)}&nbsp;€</td></tr>"""
            : "";
        var vwz = payment.Purpose(firstName, lastName, eventTitle, amountDue, deadline, cryptCode, ticketNumber);
        var vwzRow = vwz != null && payment.HasBankTransfer
            ? $"""<tr><td style="padding:6px 0;"><strong>Verwendungszweck:</strong></td><td><code style="letter-spacing:0.05em;">{vwz}</code></td></tr>"""
            : "";
        var deadlineRow = DeadlineRows(due);
        var footerHtml = !string.IsNullOrWhiteSpace(payment.FooterText)
            ? $"""<p style="margin-top:16px;color:#5a3c00;font-size:0.9em;">{Replace(payment.FooterText).Replace("\n", "<br>")}</p>"""
            : "";

        var subject = !string.IsNullOrWhiteSpace(payment.Subject)
            ? Replace(payment.Subject)
            : $"Zahlungsaufforderung – {eventTitle}";

        if (isTest) subject = $"[TEST] {subject}";

        var testBannerTop = isTest ? """
            <div style="background:#7b2d00;color:#fff;padding:14px 20px;margin:-24px -24px 24px -24px;text-align:center;font-weight:bold;font-size:1em;letter-spacing:0.05em;">
              ⚠️ TESTMAIL — Diese E-Mail wurde zu Testzwecken versendet und hat keine Wirkung.
            </div>
            """ : "";

        var testBannerBottom = isTest ? """
            <div style="background:#7b2d00;color:#fff;padding:14px 20px;margin:24px -24px -24px -24px;text-align:center;font-weight:bold;font-size:1em;letter-spacing:0.05em;">
              ⚠️ TESTMAIL — Ende der Testnachricht. Diese E-Mail wurde zu Testzwecken versendet.
            </div>
            """ : "";

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              {testBannerTop}
              <h1 style="color:#8b0000;margin-bottom:4px;">{eventTitle}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">Zahlungsaufforderung</h2>
              <p>Hallo {firstName},</p>
              {priceSection}
              {PriceStageSection(priceStages)}
              <div style="background:#f8f4e8;border-left:4px solid #8b6000;padding:20px;margin:24px 0;border-radius:4px;">
                <p style="margin:0 0 12px 0;font-weight:bold;color:#5a3c00;">Zahlungshinweis</p>
                {introHtml}
                <table style="font-size:0.95em;color:#333;width:100%;border-collapse:collapse;">
                  {amountRow}
                  {BankRows(payment)}
                  {vwzRow}
                  {deadlineRow}
                </table>
                {PayPalBlock(payment, amountDue, vwz, ticketNumber, cryptCode)}
                {footerHtml}
              </div>
              <a href="{portalUrl}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:12px 24px;border-radius:5px;text-decoration:none;font-weight:bold;margin:8px 0;">
                Buchung ansehen →
              </a>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;margin-top:24px;">
                {(ticketNumber.HasValue ? $"Ticketnummer: <strong style=\"color:#555;\"># {ticketNumber}</strong> &nbsp;·&nbsp; " : "")}Zugangscode: <code style="letter-spacing:0.1em;">{cryptCode}</code>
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
              <h1 style="color:#8b0000;margin-bottom:4px;">{eventTitle}</h1>
              <h2 style="font-weight:normal;color:#555;margin-top:0;">Anmeldung entfernt</h2>
              <p>Hallo {firstName},</p>
              <p>deine Anmeldung für <strong>{eventTitle}</strong> wurde von uns entfernt. Wenn du Fragen dazu hast, melde dich gerne bei uns.</p>
              <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
              <p style="font-size:0.8em;color:#999;margin-top:24px;">Dein Zugangscode: <code style="letter-spacing:0.1em;">{cryptCode}</code></p>
            </body></html>
            """;

        return new EmailContent($"Anmeldung entfernt – {eventTitle}", html);
    }

    public EmailContent AccessCodes(string firstName, IReadOnlyList<AccessCodeItem> items)
    {
        // Vom Besucher selbst angefordert — Namen/Titel deshalb kodiert, nicht roh eingesetzt.
        static string H(string? v) => System.Net.WebUtility.HtmlEncode(v ?? "");
        var statusLabels = new Dictionary<string, string>
        {
            ["Pending"] = "Eingegangen", ["Confirmed"] = "Bestätigt", ["Waitlisted"] = "Warteliste",
            ["Paid"] = "Bezahlt", ["PartialPayment"] = "Teilzahlung",
            ["Cancelled"] = "Storniert", ["Transferred"] = "Übertragen",
        };
        var rows = string.Concat(items.Select(i => $"""
            <div style="background:#f4f4f4;border-left:4px solid #8b0000;padding:16px;margin:16px 0;border-radius:4px;">
              <p style="margin:0 0 2px 0;font-weight:bold;">{H(i.EventTitle)}</p>
              <p style="margin:0 0 10px 0;font-size:0.85em;color:#888;">
                {i.EventStart.ToString("dd.MM.yyyy", De)}{(i.TicketNumber.HasValue ? $" · Ticket #{i.TicketNumber}" : "")} · {H(statusLabels.GetValueOrDefault(i.Status, i.Status))}
              </p>
              <p style="margin:0 0 10px 0;">Zugangscode: <code style="font-size:1.2em;letter-spacing:0.15em;color:#8b0000;">{H(i.CryptCode)}</code></p>
              <a href="{H(i.PortalUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:8px 18px;border-radius:5px;text-decoration:none;font-weight:bold;font-size:0.9em;">
                Buchung ansehen →
              </a>
            </div>
            """));

        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h2 style="color:#8b0000;margin-bottom:4px;">Deine Zugangscodes</h2>
              <p>Hallo {H(firstName)},</p>
              <p>du hast auf „Meine Buchung“ deine Zugangscodes angefordert. Hier sind alle Buchungen zu dieser E-Mail-Adresse:</p>
              {rows}
              <p style="font-size:0.8em;color:#999;margin-top:24px;">Du hast das nicht angefordert? Dann kannst du diese E-Mail einfach ignorieren — an deinen Buchungen ändert sich nichts.</p>
            </body></html>
            """;

        return new EmailContent(items.Count == 1 ? $"Dein Zugangscode – {items[0].EventTitle}" : "Deine Zugangscodes", html);
    }

    public EmailContent DataExportLink(string firstName, string downloadUrl, DateTime expiresAtUtc)
    {
        static string H(string? v) => System.Net.WebUtility.HtmlEncode(v ?? "");
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
              <h2 style="color:#8b0000;margin-bottom:4px;">Deine gespeicherten Daten</h2>
              <p>Hallo {H(firstName)},</p>
              <p>du hast auf „Meine Buchung“ eine Auskunft über deine bei uns gespeicherten Daten angefordert. Über den folgenden Link kannst du sie einmal herunterladen (ZIP mit einer JSON- und einer HTML-Datei):</p>
              <a href="{H(downloadUrl)}"
                 style="display:inline-block;background:#8b0000;color:#fff;padding:10px 22px;border-radius:5px;text-decoration:none;font-weight:bold;margin:12px 0;">
                Daten herunterladen →
              </a>
              <p style="font-size:0.9em;color:#555;">Der Link gilt bis {expiresAtUtc:dd.MM.yyyy HH:mm} Uhr (UTC) und nur für einen Download. Danach kannst du auf „Meine Buchung“ eine neue Auskunft anfordern.</p>
              <p style="font-size:0.8em;color:#999;margin-top:24px;">Du hast das nicht angefordert? Dann kannst du diese E-Mail einfach ignorieren — ohne den Link kommt niemand an die Daten.</p>
            </body></html>
            """;
        return new EmailContent("Deine gespeicherten Daten", html);
    }
}
