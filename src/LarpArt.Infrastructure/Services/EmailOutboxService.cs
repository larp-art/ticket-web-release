using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Infrastructure.Services;

public class EmailOutboxService(AppDbContext db, IEmailService emailService) : IEmailOutboxService
{
    public async Task<EmailSendException?> QueueAsync(string to, string subject, string htmlBody, string label,
        Guid? registrationId = null, string? emailType = null, bool sendImmediately = false, CancellationToken ct = default,
        bool noResend = false)
    {
        if (registrationId.HasValue && emailType != null && !noResend)
        {
            // Eine neue Statusmail ersetzt die noch wartende. Dazu ersetzt jede neue Mail fehlgeschlagene gleicher Art an dieselbe
            // Person: Erneut eingereiht kämen sie sonst doppelt oder mit altem Stand an.
            var statusChange = emailType == "StatusChange";
            await db.EmailOutbox
                .Where(e => e.RegistrationId == registrationId && e.EmailType == emailType
                         && ((e.Status == "Failed" && (statusChange || e.To == to)) || (e.Status == "Pending" && statusChange)))
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, "Superseded"), ct);
        }

        var entry = new EmailOutbox
        {
            Id = Guid.NewGuid(),
            To = to,
            Subject = subject,
            HtmlBody = htmlBody,
            Label = label,
            RegistrationId = registrationId,
            EmailType = emailType,
            // Gleich beansprucht, damit "Alle senden" sie nicht ein zweites Mal verschickt
            Status = sendImmediately ? "Sending" : "Pending",
            ClaimedAt = sendImmediately ? DateTime.UtcNow : null,
            NoResend = noResend,
            CreatedAt = DateTime.UtcNow,
        };
        db.EmailOutbox.Add(entry);
        await db.SaveChangesAsync(ct);

        return sendImmediately ? await EmailOutboxDelivery.SendClaimedAsync(db, emailService, entry) : null;
    }

    public async Task<int> GetPendingCountAsync(CancellationToken ct = default)
        => await db.EmailOutbox.CountAsync(e => e.Status == "Pending", ct);
}
