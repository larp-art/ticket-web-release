using System.Web;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// Mails rund um eine Anmeldung (Bestätigung, Statuswechsel) — gemeinsam genutzt von der
// Ticketverwaltung (RegistrationsController) und der Check-In-App (CheckInV2Controller).
public class RegistrationMailer(
    AppDbContext db,
    IConfiguration config,
    IEmailOutboxService emailOutbox,
    IEmailTemplateService emailTemplates,
    IEmailConfigService emailConfig)
{
    public async Task QueueConfirmationEmailAsync(Event ev, Registration reg, CancellationToken ct, IReadOnlyList<string>? waitlistedAddons = null)
    {
        var rule = await emailConfig.GetRuleAsync("Confirmation", ct);
        if (!rule.Enabled) return;

        var (_, portalUrl, applicationUrl) = await BuildUrlsAsync(reg, ct);
        var needsApplication = await RequiresApplicationAsync(reg.CharacterType, ct);

        if (needsApplication && reg.ApplicationRequestedAt == null)
        {
            reg.ApplicationRequestedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        var content = emailTemplates.RegistrationConfirmation(
            ev.Title, reg.FirstName, reg.CryptCode,
            portalUrl, needsApplication, applicationUrl, reg.CreatedAt, reg.TicketNumber,
            waitlisted: reg.Status == "Waitlisted", waitlistedAddons: waitlistedAddons);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: $"{(reg.Status == "Waitlisted" ? "Anmeldung auf Warteliste" : "Anmeldebestätigung")} — {reg.FirstName} {reg.LastName}",
            registrationId: reg.Id, emailType: "Confirmation",
            sendImmediately: rule.SendImmediately, ct: ct);
    }

    public async Task QueueStatusEmailAsync(Registration reg, CancellationToken ct)
    {
        var key = $"StatusChange:{reg.Status}";
        var rule = await emailConfig.GetRuleAsync(key, ct);
        if (!rule.Enabled) return;

        var (_, portalUrl, _) = await BuildUrlsAsync(reg, ct);
        var appStatusLabel = await GetApplicationStatusLabelAsync(reg, ct);
        var ev = reg.Event!;

        // Ticketkennung geht nur mit "Zahlung eingegangen" raus — erst dann gilt das Ticket am Einlass
        var ticketCodeHtml = reg.Status == "Paid" && TicketCode.InEmail(ev)
            ? TicketCodeEmail.Html(reg.Id, ev.TicketCodeFormat, reg.TicketNumber)
            : null;

        var content = emailTemplates.StatusChange(
            ev.Title, reg.FirstName, reg.CryptCode,
            reg.Status, reg.TransferNote, portalUrl, appStatusLabel, reg.TicketNumber, ticketCodeHtml);

        if (content == null) return;

        var statusLabels = new Dictionary<string, string>
        {
            ["Pending"] = "Eingegangen", ["Confirmed"] = "Bestätigt", ["Waitlisted"] = "Warteliste",
            ["Paid"] = "Bezahlt", ["PartialPayment"] = "Teilzahlung",
            ["Cancelled"] = "Storniert", ["Transferred"] = "Übertragen",
        };
        var statusLabel = statusLabels.GetValueOrDefault(reg.Status, reg.Status);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: $"Status: {statusLabel} — {reg.FirstName} {reg.LastName}",
            registrationId: reg.Id, emailType: "StatusChange",
            sendImmediately: rule.SendImmediately, ct: ct);
    }

    public async Task<(string siteUrl, string portalUrl, string applicationUrl)> BuildUrlsAsync(Registration reg, CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var portalUrl = $"{siteUrl}/meine-buchung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}";
        var applicationUrl = $"{siteUrl}/bewerbung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}";
        return (siteUrl, portalUrl, applicationUrl);
    }

    public async Task<bool> RequiresApplicationAsync(string? characterType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(characterType)) return false;
        var type = await db.CharacterTypeOptions.FirstOrDefaultAsync(t => t.Name == characterType, ct);
        return type?.RequiresApplication ?? false;
    }

    public async Task<string?> GetApplicationStatusLabelAsync(Registration reg, CancellationToken ct)
    {
        if (!await RequiresApplicationAsync(reg.CharacterType, ct)) return null;

        // Bei mehreren Bewerbungen zählt die maßgebliche: zugelassen vor angenommen vor in Prüfung vor abgelehnt
        var app = await db.CharacterApplications
            .Where(a => a.RegistrationId == reg.Id)
            .OrderByDescending(a => a.IsAdmitted)
            .ThenBy(a => a.Status == "Accepted" ? 0 : a.Status == "Pending" ? 1 : 2)
            .ThenByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return app?.Status switch
        {
            "Pending"  => "Ausstehend (wird geprüft)",
            "Accepted" => app.IsAdmitted ? "✓ Zugelassen" : "✓ Angenommen, Zulassung offen",
            "Rejected" => "✗ Abgelehnt",
            _          => "Noch nicht eingereicht",
        };
    }
}
