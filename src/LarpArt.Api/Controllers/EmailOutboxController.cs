using LarpArt.Api.Authorization;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/admin/email-outbox")]
[EventAccess(OutboxRights, GlobalRoles = OutboxRoles, Route = EventRoute.Any)]
public class EmailOutboxController(AppDbContext db, IEmailService emailService, IPermissionService permissions) : ControllerBase
{
    private const string OutboxRoles = "Admin,Kassenwart,Registrar,Ticketverwaltung";
    private const EventRights OutboxRights = EventRights.Tickets | EventRights.Payments | EventRights.Applications | EventRights.Infomails;

    // Ein Aufruf von "Alle senden" verschickt nur einen Stapel, damit er sicher unter 60 Sekunden bleibt (Timeout der
    // Reverse-Proxys): Nach BatchTime beginnt keine neue Mail, eine einzelne dauert höchstens 47 Sekunden (SmtpEmailService).
    // Die Oberfläche ruft weiter auf, bis nichts mehr wartet.
    public const int BatchSize = 20;
    private static readonly TimeSpan BatchTime = TimeSpan.FromSeconds(10);

    // Nicht mehr erledigte Mails, die diese Person sehen und verschicken darf. Ohne Rolle für alle Veranstaltungen nur die zu Anmeldungen
    // freigegebener Veranstaltungen: mit "Tickets" oder "Zahlungen" alle, sonst nur die der Bewerbungen bzw. die Infomails.
    // Fehlgeschlagene und unklare zählen nur mit, wenn sie sich erneut einreihen lassen (nie z. B. Anmeldecodes: Der Code steht
    // im Betreff).
    private async Task<IQueryable<EmailOutbox>> OpenAsync(CancellationToken ct)
    {
        var open = db.EmailOutbox.Where(e => e.Status == "Pending" || ((e.Status == "Failed" || e.Status == "Unclear") && !e.NoResend));
        if (await EventVisibility.IdsAsync(permissions, User, EventRights.Tickets | EventRights.Payments, OutboxRoles, ct) is not { } all)
            return open;
        var applications = await EventVisibility.IdsAsync(permissions, User, EventRights.Applications, OutboxRoles, ct) ?? [];
        var infomails = await EventVisibility.IdsAsync(permissions, User, EventRights.Infomails, OutboxRoles, ct) ?? [];
        return open.Where(e => db.Registrations.Any(r => r.Id == e.RegistrationId && (all.Contains(r.EventId)
            || (applications.Contains(r.EventId) && e.EmailType != null && (e.EmailType == "ApplicationRequired" || e.EmailType.StartsWith("ApplicationDecision")))
            || (infomails.Contains(r.EventId) && e.EmailType != null && e.EmailType.StartsWith("Infomail:")))));
    }

    private async Task<IQueryable<EmailOutbox>> PendingAsync(CancellationToken ct) =>
        (await OpenAsync(ct)).Where(e => e.Status == "Pending");

    /// <summary>count = wartende Mails, failed = fehlgeschlagene oder unterbrochene.</summary>
    [HttpGet("count")]
    public async Task<IActionResult> GetCount(CancellationToken ct)
    {
        await EmailOutboxDelivery.ReleaseInterruptedAsync(db, ct);
        var counts = await (await OpenAsync(ct)).GroupBy(e => e.Status == "Pending").Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return Ok(new { count = counts.Where(c => c.Key).Sum(c => c.Count), failed = counts.Where(c => !c.Key).Sum(c => c.Count) });
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        await EmailOutboxDelivery.ReleaseInterruptedAsync(db, ct);
        var items = await (await OpenAsync(ct))
            .OrderBy(e => e.CreatedAt)
            .Select(e => new { e.Id, e.To, e.Subject, e.Label, e.RegistrationId, e.CreatedAt, e.Status, e.Error })
            .ToListAsync(ct);
        return Ok(items);
    }

    /// <summary>Den nächsten Stapel wartender Mails verschicken. remaining = wie viele danach noch warten. Fehlgeschlagene
    /// werden nicht von selbst wiederholt. Ist der Mailserver nicht nutzbar, endet der Versand nach der ersten Mail
    /// (stopped, Grund in error), die übrigen warten weiter.</summary>
    [HttpPost("dispatches")]
    public async Task<IActionResult> SendAll(CancellationToken ct)
    {
        var batch = await (await PendingAsync(ct)).OrderBy(e => e.CreatedAt).Take(BatchSize).ToListAsync(ct);

        int sent = 0, failed = 0;
        EmailSendException? failure = null;
        var started = Stopwatch.StartNew();
        foreach (var item in batch)
        {
            if (started.Elapsed >= BatchTime || ct.IsCancellationRequested) break;
            if (!await EmailOutboxDelivery.TryClaimAsync(db, item)) continue;
            failure = await EmailOutboxDelivery.SendClaimedAsync(db, emailService, item);
            if (failure == null) sent++;
            else failed++;
            if (failure?.Kind == EmailFailure.Server) break;
        }

        var stopped = failure?.Kind == EmailFailure.Server;
        return Ok(new { sent, failed, remaining = await (await PendingAsync(ct)).CountAsync(ct), stopped, error = stopped ? failure!.Message : null });
    }

    /// <summary>Fehlgeschlagene Mails wieder einreihen, danach gehen sie mit "Alle senden" raus. Ohne id alle fehlgeschlagenen.
    /// Unterbrochene (Unclear) nur einzeln, weil sie schon angekommen sein können.</summary>
    [HttpPost("requeue")]
    public async Task<IActionResult> Requeue([FromQuery] Guid? id, CancellationToken ct)
    {
        var open = await OpenAsync(ct);
        var items = await (id == null
            ? open.Where(e => e.Status == "Failed")
            : open.Where(e => e.Id == id && e.Status != "Pending")).ToListAsync(ct);
        if (id != null && items.Count == 0) return NotFound();
        foreach (var item in items)
        {
            item.Status = "Pending";
            item.Error = null;
        }
        return await SaveAsync(ct) ?? Ok(new { count = items.Count });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        var item = await (await OpenAsync(ct)).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (item == null) return NotFound();
        db.EmailOutbox.Remove(item);
        return await SaveAsync(ct) ?? NoContent();
    }

    private async Task<IActionResult?> SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { error = "Der Postausgang hat sich gerade geändert, zum Beispiel weil eine E-Mail verschickt wird. Bitte versuche es noch einmal." });
        }
    }
}
