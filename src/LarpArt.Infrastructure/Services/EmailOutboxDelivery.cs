using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Infrastructure.Services;

// Versand aus dem Postausgang: erst beanspruchen (Sending), dann verschicken, dann das Ergebnis speichern. Ab dem Beanspruchen
// ohne das Token der Anfrage: Bricht der Browser ab, soll eine angenommene Mail trotzdem als gesendet gelten.
public static class EmailOutboxDelivery
{
    // Deutlich länger als ein einzelner Versand dauern kann (Zeitgrenzen in SmtpEmailService)
    public static readonly TimeSpan ClaimTimeout = TimeSpan.FromMinutes(10);

    public const string InterruptedMessage = "Der Versand wurde unterbrochen. Ob die E-Mail angekommen ist, ist unklar.";

    // false: inzwischen von einem anderen Vorgang beansprucht, entfernt oder zurückgezogen
    public static async Task<bool> TryClaimAsync(AppDbContext db, EmailOutbox entry)
    {
        entry.Status = "Sending";
        entry.ClaimedAt = DateTime.UtcNow;
        return await TrySaveAsync(db, entry);
    }

    // Beanspruchte Mail verschicken. Wirft bei Versandfehlern nicht, gibt sie zurück (null = angenommen).
    public static async Task<EmailSendException?> SendClaimedAsync(AppDbContext db, IEmailService emailService, EmailOutbox entry)
    {
        var failure = await SendAsync(emailService, entry, entry.HtmlBody, entry.RegistrationId);
        await TrySaveAsync(db, entry);
        return failure;
    }

    // Mail mit einmaligem Link: verschickt html, im Protokolleintrag (den der Aufrufer speichert) steht der Text ohne Link
    public static Task<EmailSendException?> SendOnceAsync(IEmailService emailService, EmailOutbox log, string html)
    {
        log.NoResend = true;
        return SendAsync(emailService, log, html, registrationId: null);
    }

    // Beim Versand hängen geblieben (z. B. Neustart): nicht wieder einreihen, die Mail kann angekommen sein. Das entscheidet ein
    // Mensch im Postausgang.
    public static async Task ReleaseInterruptedAsync(AppDbContext db, CancellationToken ct)
    {
        var before = DateTime.UtcNow - ClaimTimeout;
        foreach (var entry in await db.EmailOutbox.Where(e => e.Status == "Sending" && (e.ClaimedAt == null || e.ClaimedAt < before)).ToListAsync(ct))
        {
            Complete(entry, new EmailSendException(EmailFailure.Unclear, InterruptedMessage));
            await TrySaveAsync(db, entry);
        }
    }

    static async Task<EmailSendException?> SendAsync(IEmailService emailService, EmailOutbox entry, string html, Guid? registrationId)
    {
        EmailSendException? failure = null;
        try
        {
            await emailService.SendAsync(entry.To, entry.Subject, html, CancellationToken.None, registrationId);
        }
        catch (EmailSendException ex)
        {
            failure = ex;
        }
        catch (Exception ex)
        {
            failure = new EmailSendException(EmailFailure.Message, "Die E-Mail konnte nicht verschickt werden.", ex);
        }
        Complete(entry, failure);
        return failure;
    }

    static void Complete(EmailOutbox entry, EmailSendException? failure)
    {
        entry.Status = failure switch { null => "Sent", { Kind: EmailFailure.Unclear } => "Unclear", _ => "Failed" };
        entry.SentAt = failure == null ? DateTime.UtcNow : null;
        entry.Error = failure?.Message;
        entry.ClaimedAt = null;
    }

    static async Task<bool> TrySaveAsync(AppDbContext db, EmailOutbox entry)
    {
        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.Entry(entry).State = EntityState.Detached;
            return false;
        }
    }
}
