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
    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default, Guid? registrationId = null)
    {
        var (smtp, error) = await ResolveAsync(null, ct);
        if (smtp == null)
        {
            logger.LogWarning("E-Mail an {To} wird nicht gesendet: {Error}", to, error);
            return;
        }

        try
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(smtp.From));
            message.To.Add(MailboxAddress.Parse(to));
            message.Subject = subject;
            var body = new BodyBuilder { HtmlBody = htmlBody };
            await AttachTicketCodesAsync(body, htmlBody, registrationId, ct);
            message.Body = body.ToMessageBody();

            using var client = new SmtpClient();
            await client.ConnectAsync(smtp.Host, smtp.Port, SecureOption(smtp.Port), ct);
            await client.AuthenticateAsync(smtp.Username, smtp.Password, ct);
            await client.SendAsync(message, ct);
            await client.DisconnectAsync(true, ct);

            logger.LogInformation("E-Mail an {To} gesendet.", to);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Fehler beim Senden der E-Mail an {To}.", to);
        }
    }

    // Verbindungstest fürs Admin-UI (SettingsController.TestEmailSmtp): baut die Verbindung genauso auf wie SendAsync,
    // meldet aber zurück, an welchem Schritt es scheitert — SendAsync schluckt Fehler bewusst (Versand darf z.B. eine
    // Anmeldung nicht abbrechen), ein falsches Passwort fällt dort nur im Server-Log auf. overrides: noch nicht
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
