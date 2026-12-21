using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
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
            throw Fail(EmailFailure.Server, L.T("mailsystem.smtp.invalidSender"));
        if (!MailboxAddress.TryParse(to, out var recipient))
            throw Fail(EmailFailure.Message, L.T("mailsystem.smtp.invalidRecipient"));

        var message = new MimeMessage();
        message.From.Add(from);
        message.To.Add(recipient);
        message.Subject = subject;
        var body = new BodyBuilder();
        body.HtmlBody = InlineImages.Embed(body, htmlBody);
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
                AuthenticationException => L.T("mailsystem.smtp.authRejected"),
                SslHandshakeException => L.T("mailsystem.smtp.noEncryption"),
                OperationCanceledException or TimeoutException => L.T("mailsystem.smtp.noResponse"),
                _ => L.T("mailsystem.smtp.unreachable"),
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
                SmtpErrorCode.SenderNotAccepted => Fail(EmailFailure.Server, L.T("mailsystem.smtp.senderNotAccepted", ("code", code)), ex),
                // 421: Der Server macht zu (z. B. Wartung), das gilt auch für die nächsten Mails
                _ when ex.StatusCode == SmtpStatusCode.ServiceNotAvailable =>
                    Fail(EmailFailure.Server, L.T("mailsystem.smtp.serviceNotAvailable", ("code", code)), ex),
                SmtpErrorCode.RecipientNotAccepted => Fail(EmailFailure.Message, L.T("mailsystem.smtp.recipientNotAccepted", ("code", code)), ex),
                _ => Fail(EmailFailure.Message, L.T("mailsystem.smtp.rejected", ("code", code)), ex),
            };
        }
        catch (Exception ex) when (ex is ServiceNotConnectedException or ServiceNotAuthenticatedException)
        {
            throw Fail(EmailFailure.Server, L.T("mailsystem.smtp.otherAuthRequired"), ex);
        }
        catch (NotSupportedException ex)
        {
            throw Fail(EmailFailure.Message, L.T("mailsystem.smtp.notSupported"), ex);
        }
        catch (Exception ex)
        {
            throw Fail(EmailFailure.Unclear, L.T("mailsystem.smtp.connectionLost"), ex);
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
                message.Subject = L.T("mailsystem.smtpTest.subject");
                message.Body = new TextPart("html")
                {
                    Text = $"<p>{L.T("mailsystem.smtpTest.body")}</p>",
                };
                await client.SendAsync(message, ct);
            }
            await client.DisconnectAsync(true, ct);
            return new SmtpTestResult(true, "ok", string.IsNullOrWhiteSpace(sendTo)
                ? L.T("mailsystem.smtpTest.connected", ("host", smtp.Host), ("port", smtp.Port), ("username", smtp.Username))
                : L.T("mailsystem.smtpTest.sent", ("to", sendTo.Trim())));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SMTP-Verbindungstest fehlgeschlagen (Schritt {Step}).", step);
            var message = ex switch
            {
                AuthenticationException => L.T("mailsystem.smtpTest.authRejected", ("username", smtp.Username), ("detail", ex.Message)),
                SslHandshakeException => L.T("mailsystem.smtpTest.tlsFailed", ("host", smtp.Host), ("port", smtp.Port), ("detail", ex.Message)),
                SmtpCommandException sce when step == "send" => L.T("mailsystem.smtpTest.sendRejected", ("status", sce.StatusCode.ToString()), ("from", smtp.From), ("detail", ex.Message)),
                ParseException => L.T("mailsystem.smtpTest.invalidAddress", ("detail", ex.Message)),
                _ when step == "connect" => L.T("mailsystem.smtpTest.noConnection", ("host", smtp.Host), ("port", smtp.Port), ("detail", ex.Message)),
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
        if (string.IsNullOrEmpty(host)) return (null, L.T("mailsystem.smtp.notConfigured"));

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
                return (null, L.T("mailsystem.smtp.passwordUndecryptable"));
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
