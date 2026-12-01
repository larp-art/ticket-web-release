using LarpArt.Api.Authorization;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/admin/email-outbox")]
[EventAccess(OutboxRights, GlobalRoles = OutboxRoles, Route = EventRoute.Any)]
public class EmailOutboxController(AppDbContext db, IEmailService emailService, IPermissionService permissions) : ControllerBase
{
    private const string OutboxRoles = "Admin,Kassenwart,Registrar,Ticketverwaltung";
    private const EventRights OutboxRights = EventRights.Tickets | EventRights.Payments | EventRights.Applications | EventRights.Infomails;

    // Wartende Mails, die diese Person sehen und verschicken darf. Ohne Rolle für alle Veranstaltungen nur die zu Anmeldungen
    // freigegebener Veranstaltungen: mit "Tickets" oder "Zahlungen" alle, sonst nur die der Bewerbungen bzw. die Infomails.
    private async Task<IQueryable<EmailOutbox>> PendingAsync(CancellationToken ct)
    {
        var pending = db.EmailOutbox.Where(e => e.Status == "Pending");
        if (await EventVisibility.IdsAsync(permissions, User, EventRights.Tickets | EventRights.Payments, OutboxRoles, ct) is not { } all)
            return pending;
        var applications = await EventVisibility.IdsAsync(permissions, User, EventRights.Applications, OutboxRoles, ct) ?? [];
        var infomails = await EventVisibility.IdsAsync(permissions, User, EventRights.Infomails, OutboxRoles, ct) ?? [];
        return pending.Where(e => db.Registrations.Any(r => r.Id == e.RegistrationId && (all.Contains(r.EventId)
            || (applications.Contains(r.EventId) && (e.EmailType == "ApplicationRequired" || e.EmailType == "ApplicationDecision"))
            || (infomails.Contains(r.EventId) && e.EmailType != null && e.EmailType.StartsWith("Infomail:")))));
    }

    [HttpGet("count")]
    public async Task<IActionResult> GetCount(CancellationToken ct)
    {
        var count = await (await PendingAsync(ct)).CountAsync(ct);
        return Ok(new { count });
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var items = await (await PendingAsync(ct))
            .OrderBy(e => e.CreatedAt)
            .Select(e => new { e.Id, e.To, e.Subject, e.Label, e.RegistrationId, e.CreatedAt })
            .ToListAsync(ct);
        return Ok(items);
    }

    [HttpPost("dispatches")]
    public async Task<IActionResult> SendAll(CancellationToken ct)
    {
        var pending = await (await PendingAsync(ct))
            .OrderBy(e => e.CreatedAt)
            .ToListAsync(ct);

        if (pending.Count == 0) return Ok(new { sent = 0, failed = 0 });

        int sent = 0, failed = 0;
        foreach (var item in pending)
        {
            try
            {
                await emailService.SendAsync(item.To, item.Subject, item.HtmlBody, ct, item.RegistrationId);
                item.Status = "Sent";
                item.SentAt = DateTime.UtcNow;
                sent++;
            }
            catch (Exception ex)
            {
                item.Status = "Failed";
                item.Error = ex.Message;
                failed++;
            }
            await db.SaveChangesAsync(ct);
        }

        return Ok(new { sent, failed });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        var item = await (await PendingAsync(ct)).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (item == null) return NotFound();
        db.EmailOutbox.Remove(item);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
