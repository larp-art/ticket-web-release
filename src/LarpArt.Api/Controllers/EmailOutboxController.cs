using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/admin/email-outbox")]
[Authorize(Roles = "Admin,Kassenwart,Registrar,Ticketverwaltung")]
public class EmailOutboxController(AppDbContext db, IEmailService emailService) : ControllerBase
{
    [HttpGet("count")]
    public async Task<IActionResult> GetCount(CancellationToken ct)
    {
        var count = await db.EmailOutbox.CountAsync(e => e.Status == "Pending", ct);
        return Ok(new { count });
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var items = await db.EmailOutbox
            .Where(e => e.Status == "Pending")
            .OrderBy(e => e.CreatedAt)
            .Select(e => new { e.Id, e.To, e.Subject, e.Label, e.RegistrationId, e.CreatedAt })
            .ToListAsync(ct);
        return Ok(items);
    }

    [HttpPost("dispatches")]
    public async Task<IActionResult> SendAll(CancellationToken ct)
    {
        var pending = await db.EmailOutbox
            .Where(e => e.Status == "Pending")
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
        var item = await db.EmailOutbox.FindAsync([id], ct);
        if (item == null) return NotFound();
        db.EmailOutbox.Remove(item);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
