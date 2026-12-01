using System.Globalization;
using System.Web;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// Erinnerungen vor dem Ende einer Preisstufe (Event.StageReminderMode, E-Mail-Regel "PaymentStageReminder"): an bestätigte bzw.
// teilbezahlte Tickets ohne festgeschriebenen Preis, deren Preis nach der Stufe steigt und bei denen noch etwas offen ist.
// Gesendet wird ab StageReminderDays Tage vor dem Stufenende bis zum letzten Tag der Stufe (so holt ein späterer Lauf nach,
// was ein Ausfall verpasst hat), je Ticket und Stufe höchstens einmal (PaymentStageReminderLog).
public class PaymentStageReminders(AppDbContext db, IEmailOutboxService outbox, IEmailConfigService emailConfig, IConfiguration config)
{
    public const string RuleKey = "PaymentStageReminder";

    // Stufe, für die heute erinnert wird (null = keine)
    public static PriceStage? StageToRemind(Event ev, DateOnly today)
    {
        if (ev.StageReminderMode == StageReminderModes.Off || !EventModules.PriceStagesOn(ev)) return null;
        var stages = PriceStages.For(ev);
        var candidates = ev.StageReminderMode == StageReminderModes.FirstStage ? stages.Take(1) : stages;
        return candidates.FirstOrDefault(s => today >= s.EndsOn.AddDays(-Math.Max(1, ev.StageReminderDays)) && today <= s.EndsOn);
    }

    public async Task<int> RunAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var rule = await emailConfig.GetRuleAsync(RuleKey, ct);
        if (!rule.Enabled) return 0;
        var today = PriceStages.Today(nowUtc);
        var events = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .Where(e => e.PaymentPolicy == PaymentPolicies.Stages && e.StageReminderMode != StageReminderModes.Off
                && e.PriceStagesJson != null && e.StartDate > nowUtc.AddDays(-1))
            .ToListAsync(ct);
        if (events.Count == 0) return 0;

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var queued = 0;
        foreach (var ev in events)
        {
            if (StageToRemind(ev, today) is not { } stage) continue;
            var regs = await db.Registrations
                .Where(r => r.EventId == ev.Id && !r.IsDeleted && (r.Status == "Confirmed" || r.Status == "PartialPayment")
                    && r.StagePriceLocked == null
                    && !db.PaymentStageReminderLogs.Any(l => l.RegistrationId == r.Id && l.StageId == stage.Id))
                .ToListAsync(ct);
            foreach (var reg in regs)
            {
                var selfService = await db.RegistrationAddons
                    .Where(a => a.RegistrationId == reg.Id && a.Status == "Booked").Select(a => a.AdditionalBookingId).ToListAsync(ct);
                var total = RegistrationPricing.BuildPriceItems(reg, ev, selfService, today).Sum(p => p.Price);
                var open = total - (reg.PaidTowardsPrice ?? 0);
                var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
                var price = PriceStages.TicketPrice(reg, ev, category, today);
                // Nichts offen oder der Preis steigt nach dieser Stufe nicht: keine Erinnerung
                if (open <= 0 || price.Price is not { } now || price.NextPrice is not { } next || next <= now) continue;

                var content = Compose(ev, reg, category, stage, now, next, open, siteUrl);
                await outbox.QueueAsync(to: reg.Email, subject: content.Subject, htmlBody: content.Html,
                    label: $"Erinnerung Preisstufe — {reg.FirstName} {reg.LastName}", registrationId: reg.Id,
                    emailType: RuleKey, sendImmediately: rule.SendImmediately, ct: ct);
                db.PaymentStageReminderLogs.Add(new PaymentStageReminderLog { RegistrationId = reg.Id, StageId = stage.Id });
                await db.SaveChangesAsync(ct);
                queued++;
            }
        }
        return queued;
    }

    static (string Subject, string Html) Compose(Event ev, Registration reg, EventParticipantCategory? category, PriceStage stage,
        decimal price, decimal next, decimal open, string siteUrl)
    {
        static string E(string? s) => HttpUtility.HtmlEncode(s ?? "");
        var de = CultureInfo.GetCultureInfo("de-DE");
        var until = stage.EndsOn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        var portalUrl = $"{siteUrl}/meine-buchung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}";
        var subject = $"Noch bis {until}: {price.ToString("0.00", de)} € für {ev.Title}";
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; padding: 24px; color: #222;">
              <p>Hallo {E(reg.FirstName)},</p>
              <p>für <strong>{E(ev.Title)}</strong> gilt noch bis einschließlich <strong>{until}</strong> der Preis von
                 <strong>{price.ToString("0.00", de)} €</strong> für dein Ticket{(category != null ? $" ({E(category.Name)})" : "")}.
                 Danach steigt er auf {next.ToString("0.00", de)} €.</p>
              <p>Offen sind derzeit <strong>{open.ToString("0.00", de)} €</strong>. Entscheidend ist der Eingang der vollständigen Zahlung.</p>
              <p>Zahlungsdaten und den aktuellen Stand findest du unter <a href="{E(portalUrl)}">Meine Buchung</a>.</p>
            </body></html>
            """;
        return (subject, html);
    }
}

public class PaymentStageReminderWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<PaymentStageReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("PaymentStageReminders:Worker", true)) return;
        try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var count = await scope.ServiceProvider.GetRequiredService<PaymentStageReminders>().RunAsync(DateTime.UtcNow, stoppingToken);
                if (count > 0) logger.LogInformation("Preisstufen: {Count} Erinnerung(en) in den Postausgang gelegt", count);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "Preisstufen: Erinnerungslauf fehlgeschlagen");
            }
            try { await Task.Delay(TimeSpan.FromHours(1), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
