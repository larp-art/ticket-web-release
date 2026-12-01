using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace LarpArt.Infrastructure.Services;

// Liest die SMTP-Konfiguration primär aus SiteSettings (im Admin-UI unter Einstellungen ->
// Konfiguration -> Admin editierbar), fällt für jedes einzelne Feld auf IConfiguration
// (.env/secrets/Email__Password) zurück, falls im UI noch nichts gesetzt wurde — so bricht eine
// bestehende Installation ohne UI-Konfiguration nicht. Das im UI gesetzte Passwort liegt per
// ASP.NET Data Protection verschlüsselt in der DB (SiteSettings.EmailPasswordEncrypted), nie im
// Klartext.
public class SmtpEmailService(
    AppDbContext db,
    IConfiguration config,
    IDataProtectionProvider dataProtection,
    ILogger<SmtpEmailService> logger) : IEmailService
{
    // Zeitgrenzen: zusammen unter einer Minute (Timeout der Reverse-Proxys), siehe EmailOutboxController.SendAll
    static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(2);

    // Nur in Tests ersetzt
    protected virtual ISmtpClient CreateClient() => new SmtpClient();

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default, Guid? registrationId = null)
    {
        EmailSendException Fail(EmailFailure kind, string message, Exception? ex = null)
        {
            // Einzelheiten stehen nur im Server-Log, die Meldung zeigt der Postausgang
            logger.LogError(ex, "E-Mail an {To} nicht gesendet ({Kind}): {Message}", to, kind, message);
            return new EmailSendException(kind, message, ex);
        }

        var (smtp, error) = await ResolveAsync(null, ct);
        if (smtp == null) throw Fail(EmailFailure.Server, error!);
        if (!MailboxAddress.TryParse(smtp.From, out var from))
            throw Fail(EmailFailure.Server, "Die eingestellte Absenderadresse ist ungültig.");
        if (!MailboxAddress.TryParse(to, out var recipient))
            throw Fail(EmailFailure.Message, "Die Empfängeradresse ist ungültig.");

        var message = new MimeMessage();
        message.From.Add(from);
        message.To.Add(recipient);
        message.Subject = subject;
        var body = new BodyBuilder { HtmlBody = htmlBody };
        await AttachTicketCodesAsync(body, htmlBody, registrationId, ct);
        message.Body = body.ToMessageBody();

        using var client = CreateClient();
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(ConnectTimeout);
            await client.ConnectAsync(smtp.Host, smtp.Port, SecureOption(smtp.Port), limit.Token);
            await client.AuthenticateAsync(smtp.Username, smtp.Password, limit.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            throw Fail(EmailFailure.Server, ex switch
            {
                AuthenticationException => "Der Mailserver lehnt die Anmeldung ab. Bitte Benutzername und Passwort in den Einstellungen prüfen.",
                SslHandshakeException => "Keine verschlüsselte Verbindung zum Mailserver. Bitte Server und Port in den Einstellungen prüfen.",
                OperationCanceledException or TimeoutException => "Der Mailserver antwortet nicht.",
                _ => "Der Mailserver ist nicht erreichbar.",
            }, ex);
        }

        try
        {
            using var limit = new CancellationTokenSource(SendTimeout);
            await client.SendAsync(message, limit.Token);
        }
        catch (SmtpCommandException ex)
        {
            var code = (int)ex.StatusCode;
            throw ex.ErrorCode switch
            {
                SmtpErrorCode.SenderNotAccepted => Fail(EmailFailure.Server, $"Der Mailserver nimmt die Absenderadresse nicht an ({code}).", ex),
                // 421: Der Server macht zu (z. B. Wartung), das gilt auch für die nächsten Mails
                _ when ex.StatusCode == SmtpStatusCode.ServiceNotAvailable =>
                    Fail(EmailFailure.Server, $"Der Mailserver nimmt gerade keine E-Mails an ({code}).", ex),
                SmtpErrorCode.RecipientNotAccepted => Fail(EmailFailure.Message, $"Der Mailserver nimmt die Empfängeradresse nicht an ({code}).", ex),
                _ => Fail(EmailFailure.Message, $"Der Mailserver hat die E-Mail abgelehnt ({code}).", ex),
            };
        }
        catch (Exception ex) when (ex is ServiceNotConnectedException or ServiceNotAuthenticatedException)
        {
            throw Fail(EmailFailure.Server, "Der Mailserver verlangt eine andere Anmeldung.", ex);
        }
        catch (NotSupportedException ex)
        {
            throw Fail(EmailFailure.Message, "Der Mailserver unterstützt diese E-Mail nicht (z. B. Sonderzeichen in der Adresse).", ex);
        }
        catch (Exception ex)
        {
            throw Fail(EmailFailure.Unclear, "Die Verbindung zum Mailserver ist abgerissen. Ob die E-Mail angekommen ist, ist unklar.", ex);
        }

        // Ab hier ist die Mail angenommen: Scheitert nur noch das Trennen, darf sie nicht als fehlgeschlagen gelten
        try
        {
            using var limit = new CancellationTokenSource(DisconnectTimeout);
            await client.DisconnectAsync(true, limit.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "E-Mail an {To} gesendet, das Trennen der Verbindung schlug fehl.", to);
            return;
        }
        logger.LogInformation("E-Mail an {To} gesendet.", to);
    }

    // Verbindungstest fürs Admin-UI (SettingsController.TestEmailSmtp): baut die Verbindung genauso auf wie SendAsync,
    // meldet aber genauer, an welchem Schritt es scheitert. overrides: noch nicht
    // gespeicherte Formularwerte, leere Felder = gespeicherter Wert. sendTo: optional zusätzlich eine Testmail senden
    // (prüft auch, ob der Server die Absenderadresse annimmt).
    public async Task<SmtpTestResult> TestAsync(SmtpOverrides? overrides, string? sendTo, CancellationToken ct = default)
    {
        var (smtp, error) = await ResolveAsync(overrides, ct);
        if (smtp == null) return new SmtpTestResult(false, "config", error!);

        using var client = new SmtpClient { Timeout = 15000 };
        var step = "connect";
        try
        {
            await client.ConnectAsync(smtp.Host, smtp.Port, SecureOption(smtp.Port), ct);
            step = "auth";
            await client.AuthenticateAsync(smtp.Username, smtp.Password, ct);
            if (!string.IsNullOrWhiteSpace(sendTo))
            {
                step = "send";
                var message = new MimeMessage();
                message.From.Add(MailboxAddress.Parse(smtp.From));
                message.To.Add(MailboxAddress.Parse(sendTo.Trim()));
                message.Subject = "Testmail";
                message.Body = new TextPart("html")
                {
                    Text = "<p>Diese Testmail wurde über Einstellungen → Konfiguration → Admin ausgelöst. Der E-Mail-Versand funktioniert.</p>",
                };
                await client.SendAsync(message, ct);
            }
            await client.DisconnectAsync(true, ct);
            return new SmtpTestResult(true, "ok", string.IsNullOrWhiteSpace(sendTo)
                ? $"Verbindung zu {smtp.Host}:{smtp.Port} und Anmeldung als {smtp.Username} erfolgreich."
                : $"Testmail an {sendTo.Trim()} gesendet.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SMTP-Verbindungstest fehlgeschlagen (Schritt {Step}).", step);
            var message = ex switch
            {
                AuthenticationException => $"Anmeldung als {smtp.Username} abgelehnt — Benutzername oder Passwort falsch. ({ex.Message})",
                SslHandshakeException => $"TLS-Verbindung zu {smtp.Host}:{smtp.Port} fehlgeschlagen — passt der Port (465 = SSL, 587 = STARTTLS)? ({ex.Message})",
                SmtpCommandException sce when step == "send" => $"Server hat die Testmail abgelehnt ({sce.StatusCode}) — wird die Absenderadresse {smtp.From} für dieses Konto akzeptiert? ({ex.Message})",
                ParseException => $"Ungültige E-Mail-Adresse. ({ex.Message})",
                _ when step == "connect" => $"Keine Verbindung zu {smtp.Host}:{smtp.Port}. ({ex.Message})",
                _ => ex.Message,
            };
            return new SmtpTestResult(false, step, message);
        }
    }

    // Port 465 = implicit SSL (SMTPS), 587 = STARTTLS
    static SecureSocketOptions SecureOption(int port) =>
        port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;

    async Task<(ResolvedSmtp? Smtp, string? Error)> ResolveAsync(SmtpOverrides? o, CancellationToken ct)
    {
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);

        var host = Blank(o?.Host) ?? settings?.EmailHost ?? config["Email:Host"];
        if (string.IsNullOrEmpty(host)) return (null, "Kein SMTP-Server konfiguriert.");

        var port = o?.Port ?? settings?.EmailPort
            ?? (int.TryParse(config["Email:Port"], out var p) ? p : 465);
        var user = Blank(o?.Username) ?? settings?.EmailUsername ?? config["Email:Username"] ?? "";
        var from = Blank(o?.From) ?? settings?.EmailFrom ?? config["Email:From"] ?? user;

        string pass;
        if (!string.IsNullOrEmpty(o?.Password))
        {
            pass = o.Password;
        }
        else if (!string.IsNullOrEmpty(settings?.EmailPasswordEncrypted))
        {
            try
            {
                pass = dataProtection.CreateProtector(SiteSettings.EmailPasswordProtectorPurpose).Unprotect(settings.EmailPasswordEncrypted);
            }
            catch (Exception ex)
            {
                // Passiert z.B. nach einem Wechsel der Data-Protection-Keys (verlorenes
                // Volume) — lieber sichtbar fehlschlagen als mit leerem Passwort senden.
                logger.LogError(ex, "Konnte gespeichertes SMTP-Passwort nicht entschlüsseln.");
                return (null, "Gespeichertes SMTP-Passwort lässt sich nicht entschlüsseln (Data-Protection-Schlüssel gewechselt?) — Passwort bitte neu eingeben und speichern.");
            }
        }
        else
        {
            pass = config["Email:Password"] ?? "";
        }

        return (new ResolvedSmtp(host, port, user, pass, from), null);
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    record ResolvedSmtp(string Host, int Port, string Username, string Password, string From);

    // Ticketkennung (QR-Code/Strichcode) als eingebettete Bilder — siehe TicketCodeEmail. Nur für die Anmeldung, zu der
    // die Mail gehört: sonst könnte jemand über einen Verweis cid:ticketcode-…-<fremde Id> in einer Vorlage oder einem
    // Namensfeld den Code eines fremden Tickets in seine Mail holen.
    private async Task AttachTicketCodesAsync(BodyBuilder body, string htmlBody, Guid? ownRegistrationId, CancellationToken ct)
    {
        if (ownRegistrationId == null) return;
        foreach (var match in TicketCodeEmail.CidPattern.Matches(htmlBody).DistinctBy(m => m.Groups[1].Value))
        {
            var registrationId = Guid.Parse(match.Groups[3].Value);
            if (registrationId != ownRegistrationId) continue;
            var token = await db.Registrations.AsNoTracking()
                .Where(r => r.Id == registrationId)
                .Select(r => (Guid?)r.CheckInToken)
                .FirstOrDefaultAsync(ct);
            if (token == null) continue;

            var digits = TicketCode.Encode(token.Value);
            var png = match.Groups[2].Value == "qr" ? TicketCodeRenderer.QrPng(digits) : TicketCodeRenderer.BarcodePng(digits);
            var resource = body.LinkedResources.Add($"{match.Groups[1].Value}.png", png, new ContentType("image", "png"));
            resource.ContentId = match.Groups[1].Value;
        }
    }
}

public record SmtpOverrides(string? Host, int? Port, string? Username, string? Password, string? From);
public record SmtpTestResult(bool Success, string Step, string Message);
