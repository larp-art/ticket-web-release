using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Infrastructure.Services;

public class EmailOutboxService(AppDbContext db, IEmailService emailService) : IEmailOutboxService
{
    public async Task QueueAsync(string to, string subject, string htmlBody, string label,
        Guid? registrationId = null, string? emailType = null, bool sendImmediately = false, CancellationToken ct = default)
    {
        if (registrationId.HasValue && emailType == "StatusChange")
        {
            await db.EmailOutbox
                .Where(e => e.RegistrationId == registrationId
                         && e.EmailType == "StatusChange"
                         && e.Status == "Pending")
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
            Status = "Pending",
            CreatedAt = DateTime.UtcNow,
        };
        db.EmailOutbox.Add(entry);
        await db.SaveChangesAsync(ct);

        if (sendImmediately)
        {
            try
            {
                await emailService.SendAsync(to, subject, htmlBody, registrationId: registrationId);
                entry.Status = "Sent";
                entry.SentAt = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                entry.Status = "Failed";
                entry.Error = ex.Message;
            }
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<int> GetPendingCountAsync(CancellationToken ct = default)
        => await db.EmailOutbox.CountAsync(e => e.Status == "Pending", ct);
}
