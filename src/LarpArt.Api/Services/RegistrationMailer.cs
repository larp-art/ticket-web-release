using System.Web;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using LarpArt.Localization;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// Mails rund um eine Anmeldung (Bestätigung, Statuswechsel) — gemeinsam genutzt von der
// Ticketverwaltung (RegistrationsController) und der Check-In-App (CheckInV2Controller).
public class RegistrationMailer(
    AppDbContext db,
    IConfiguration config,
    IEmailOutboxService emailOutbox,
    IEmailTemplateService emailTemplates,
    IEmailConfigService emailConfig,
    SiteIdentity? siteIdentity = null)
{
    /// <summary>Name der Webseite bzw. Orga für die Bestätigungsmails (SiteIdentity, in Light ersetzt).</summary>
    public Task<string?> SiteNameAsync(CancellationToken ct) => (siteIdentity ?? new SiteIdentity(db)).NameAsync(ct);

    /// <summary>
    /// Stellt bis zum Dispose auf die Sprache der Anmeldung um (ohne Angabe die Standardsprache der Instanz): Betreff und Text
    /// einer Nachricht an diese Person darin aufbauen. Die Bezeichnung im Postausgang gehört davor, sie liest die Orga.
    /// </summary>
    public static IDisposable LanguageOf(Registration reg) => L.Use(reg.Language);

    /// <summary>Wie LanguageOf für ein Konto (ApplicationUser.Language).</summary>
    public static IDisposable LanguageOf(ApplicationUser user) => L.Use(user.Language);

    public async Task QueueConfirmationEmailAsync(Event ev, Registration reg, CancellationToken ct, IReadOnlyList<string>? waitlistedAddons = null)
    {
        var rule = await emailConfig.GetRuleAsync("Confirmation", ct);
        if (!rule.Enabled) return;

        var (_, portalUrl, applicationUrl) = await BuildUrlsAsync(reg, ct);
        // Bewerbungsveranstaltung: Wer sich bewirbt (Anmeldung mit ApplicationRequestedAt, noch nicht bestätigt), bekommt den
        // Link zur Bewerbung mit eigenem Text. Neuanmeldungen an der Tür und Übernahmen brauchen keine.
        var eventApplication = ev.IsApplicationEvent && reg.ApplicationRequestedAt != null && reg.Status == "Pending";
        var needsApplication = eventApplication || await RequiresApplicationAsync(reg.CharacterType, ct);

        if (needsApplication && reg.ApplicationRequestedAt == null)
        {
            reg.ApplicationRequestedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        var label = L.T(reg.Status == "Waitlisted" ? "mailsystem.label.confirmationWaitlisted" : "mailsystem.label.confirmation", ("name", $"{reg.FirstName} {reg.LastName}"));
        var siteName = await SiteNameAsync(ct);
        EmailContent content;
        using (LanguageOf(reg))
            content = emailTemplates.RegistrationConfirmation(
                EventText.Title(ev), reg.FirstName, reg.CryptCode,
                portalUrl, needsApplication, applicationUrl, reg.CreatedAt, reg.TicketNumber,
                waitlisted: reg.Status == "Waitlisted", waitlistedAddons: waitlistedAddons?.Select(L.Content).ToList(), eventApplication: eventApplication,
                siteName: siteName);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: label,
            registrationId: reg.Id, emailType: "Confirmation",
            sendImmediately: rule.SendImmediately, ct: ct);
    }

    /// <summary>
    /// "Anmeldung bestätigt" mit Zahlungsdaten, dazu die eigene Zahlungsaufforderung, wenn deren Regel an ist. Braucht
    /// reg.Event mit Ticketarten und Zusatzbuchungen. Aus der Ticketverwaltung (Status "Bestätigt") und aus der Zulassung einer
    /// Bewerbung in einer Bewerbungsveranstaltung.
    /// </summary>
    public async Task QueueConfirmedEmailAsync(Registration reg, IPaymentRecipientService paymentRecipients, CancellationToken ct)
    {
        var rule = await emailConfig.GetRuleAsync("StatusChange:Confirmed", ct);
        if (!rule.Enabled) return;

        var (_, portalUrl, _) = await BuildUrlsAsync(reg, ct);
        var ev = reg.Event!;

        var selfServiceIds = await SelfServiceAddonIdsAsync(reg.Id, ct);
        // Bezeichnungen im Postausgang in der Sprache der Anfrage (Orga); alles ab hier in der Sprache der Anmeldung
        var name = $"{reg.FirstName} {reg.LastName}";
        var confirmedLabel = L.T("mailsystem.label.confirmed", ("name", name));
        var paymentLabel = L.T("mailsystem.label.paymentRequest", ("name", name));
        using var language = LanguageOf(reg);
        var eventTitle = EventText.Title(ev);
        var items = RegistrationPricing.BuildPriceItems(reg, ev, selfServiceIds);

        // Zahlungstemplate laden (optional). Bei 0 € (kostenlose Ticketart, Rabatt über den ganzen Preis) gibt es nichts zu
        // überweisen: weder Zahlungshinweis in der Bestätigung noch eine eigene Zahlungsaufforderung.
        var payment = items.Sum(p => p.Price) <= 0 ? null : await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);
        if (payment != null) payment = payment.ForEvent(ev);

        var content = emailTemplates.ConfirmedEmail(
            eventTitle, reg.FirstName, reg.LastName, reg.CryptCode,
            portalUrl, items, payment, reg.TicketNumber, reg.PaidTowardsPrice, EventModules.EffectiveVatPercent(ev),
            registrationDate: reg.PaymentPeriodStartedAt, siteName: await SiteNameAsync(ct));

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: confirmedLabel,
            registrationId: reg.Id, emailType: "StatusChange",
            sendImmediately: rule.SendImmediately, ct: ct);

        // Optionale separate Zahlungsaufforderung (wenn Regel aktiv und IBAN konfiguriert)
        if (payment != null)
        {
            var payRule = await emailConfig.GetRuleAsync("PaymentRequest", ct);
            if (payRule.Enabled)
            {
                var payContent = emailTemplates.PaymentRequest(
                    eventTitle, reg.FirstName, reg.LastName, reg.CryptCode,
                    portalUrl, items, payment, reg.TicketNumber, reg.PaidTowardsPrice, EventModules.EffectiveVatPercent(ev),
                    registrationDate: reg.PaymentPeriodStartedAt, priceStages: PriceStages.ForMail(reg, ev));

                await emailOutbox.QueueAsync(
                    to: reg.Email, subject: payContent.Subject, htmlBody: payContent.HtmlBody,
                    label: paymentLabel,
                    registrationId: reg.Id, emailType: "PaymentRequest",
                    sendImmediately: payRule.SendImmediately, ct: ct);
            }
        }
    }

    /// <summary>
    /// Zahlungsaufforderung an die Person der Anmeldung, in deren Sprache: Preiszeilen, Vorlagentexte und Veranstaltungstitel
    /// werden darin aufgebaut. payment: schon mit ForEvent auf die Veranstaltung eingestellt.
    /// </summary>
    public EmailContent PaymentRequestFor(Registration reg, Event ev, string portalUrl, IEnumerable<Guid>? selfServiceIds,
        PaymentRequestData payment, DateTime? registrationDate, bool isTest = false)
    {
        using (LanguageOf(reg))
            return emailTemplates.PaymentRequest(
                EventText.Title(ev), reg.FirstName, reg.LastName, reg.CryptCode,
                portalUrl, RegistrationPricing.BuildPriceItems(reg, ev, selfServiceIds), payment, reg.TicketNumber, reg.PaidTowardsPrice,
                EventModules.EffectiveVatPercent(ev), isTest: isTest,
                registrationDate: registrationDate, priceStages: PriceStages.ForMail(reg, ev));
    }

    public Task<List<Guid>> SelfServiceAddonIdsAsync(Guid registrationId, CancellationToken ct) =>
        db.RegistrationAddons
            .Where(ra => ra.RegistrationId == registrationId && ra.Status == "Booked")
            .Select(ra => ra.AdditionalBookingId)
            .ToListAsync(ct);

    public async Task QueueStatusEmailAsync(Registration reg, CancellationToken ct)
    {
        var key = $"StatusChange:{reg.Status}";
        var rule = await emailConfig.GetRuleAsync(key, ct);
        if (!rule.Enabled) return;

        var (_, portalUrl, _) = await BuildUrlsAsync(reg, ct);
        var label = L.T("mailsystem.label.statusChange", ("status", Labels.RegistrationStatus(reg.Status)), ("name", $"{reg.FirstName} {reg.LastName}"));
        using var language = LanguageOf(reg);
        var appStatusLabel = await GetApplicationStatusLabelAsync(reg, ct);
        var ev = reg.Event!;

        // Ticketkennung geht nur mit "Zahlung eingegangen" raus — erst dann gilt das Ticket am Einlass
        var ticketCodeHtml = reg.Status == "Paid" && TicketCode.InEmail(ev)
            ? TicketCodeEmail.Html(reg.Id, ev.TicketCodeFormat, reg.TicketNumber)
            : null;

        var content = emailTemplates.StatusChange(
            EventText.Title(ev), reg.FirstName, reg.CryptCode,
            reg.Status, reg.TransferNote, portalUrl, appStatusLabel, reg.TicketNumber, ticketCodeHtml);

        if (content == null) return;

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: label,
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
        // In Bewerbungsveranstaltungen zählt die angeforderte Bewerbung, sonst der Charaktertyp
        var eventApplication = reg.ApplicationRequestedAt != null && await ApplicationEvents.IsAsync(db, reg.EventId, ct);
        if (!eventApplication && !await RequiresApplicationAsync(reg.CharacterType, ct)) return null;

        // Bei mehreren Bewerbungen zählt die maßgebliche: zugelassen vor angenommen vor in Prüfung vor abgelehnt
        var app = await db.CharacterApplications
            .Where(a => a.RegistrationId == reg.Id)
            .OrderByDescending(a => a.IsAdmitted)
            .ThenBy(a => a.Status == "Accepted" ? 0 : a.Status == "Pending" ? 1 : 2)
            .ThenByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return app?.Status switch
        {
            "Pending"  => L.T("status.application.Pending"),
            "Accepted" => app.IsAdmitted ? L.T("status.application.Admitted") : L.T("status.application.AcceptedOpen"),
            "Rejected" => L.T("status.application.Rejected"),
            _          => L.T("status.application.Missing"),
        };
    }
}
