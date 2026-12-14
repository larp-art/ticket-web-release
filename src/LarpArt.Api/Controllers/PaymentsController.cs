using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Zahlungen über alle Veranstaltungen hinweg — Grundlage für den Abgleich von Bankeingängen (z. B. Addon "Bankabgleich"), aber
/// bewusst allgemein gehalten. Sichtbar ist nur, wofür man "Bezahlt markieren" darf (Rollen-Matrix je Ticketkategorie).
/// Zahlung erfassen: POST /api/events/{slug}/registrations/{id}/payments (RegistrationsController.RecordPayment), wiederholbar mit
/// einer Vorgangskennung (operationId).
/// </summary>
[ApiController]
[Route("api/payments")]
[Authorize]
public class PaymentsController(AppDbContext db, IPermissionService permissions) : ControllerBase
{
    /// <summary>Aktive Anmeldungen mit Endpreis, Gezahlt und offenem Betrag. Standard: nur mit offenem Betrag, Veranstaltungen bis
    /// ein Jahr nach ihrem Ende.</summary>
    [HttpGet("open")]
    public async Task<IActionResult> Open([FromQuery] bool includeSettled = false, CancellationToken ct = default)
    {
        var since = DateTime.UtcNow.AddDays(-365);
        var events = await db.Events.AsNoTracking()
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .Where(e => e.EndDate >= since)
            .ToListAsync(ct);
        var eventIds = events.Select(e => e.Id).ToList();

        var regs = await db.Registrations.AsNoTracking()
            .Where(r => eventIds.Contains(r.EventId) && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred")
            .ToListAsync(ct);
        var regIds = regs.Select(r => r.Id).ToList();
        var selfService = (await db.RegistrationAddons.AsNoTracking()
                .Where(ra => regIds.Contains(ra.RegistrationId) && ra.Status == "Booked")
                .Select(ra => new { ra.RegistrationId, ra.AdditionalBookingId })
                .ToListAsync(ct))
            .GroupBy(x => x.RegistrationId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.AdditionalBookingId).ToList());

        // "Bezahlt markieren" je Ticketkategorie nur einmal prüfen
        var allowed = new Dictionary<Guid, bool>();
        var result = new List<object>();
        foreach (var r in regs)
        {
            if (!allowed.TryGetValue(r.ParticipantCategoryId, out var ok))
                allowed[r.ParticipantCategoryId] = ok = await permissions.HasTicketPermissionAsync(User, r.ParticipantCategoryId, TicketAction.MarkPaid, ct);
            if (!ok) continue;

            var ev = events.First(e => e.Id == r.EventId);
            var total = RegistrationPricing.BuildPriceItems(r, ev, selfService.GetValueOrDefault(r.Id)).Sum(p => p.Price);
            var paid = r.PaidAmount ?? 0;
            if (!includeSettled && total - paid <= 0) continue;
            result.Add(new
            {
                RegistrationId = r.Id, r.FirstName, r.LastName, r.Email, r.CharacterName, r.TicketNumber, r.Status,
                EventSlug = ev.Slug, EventTitle = ev.Title, EventStart = ev.StartDate,
                Category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == r.ParticipantCategoryId)?.Name,
                Total = total, Paid = paid, Outstanding = total - paid,
            });
        }
        return Ok(result);
    }

    /// <summary>Ist die Zahlung mit dieser Vorgangskennung gebucht (operationId beim Erfassen)? Unbekannt = nein. Gibt es die
    /// Anmeldung nicht mehr, braucht es das Recht für alle Ticketarten.</summary>
    // Ohne :guid-Einschränkung: 404 heißt beim Aufrufer „diese Version kennt keine Vorgangskennungen“, Ungültiges muss 400 sein.
    [HttpGet("operations/{operationId}")]
    public async Task<IActionResult> Operation(Guid operationId, CancellationToken ct)
    {
        var known = await db.PaymentOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == operationId, ct);
        if (known == null) return Ok(new { booked = false });
        var categoryId = await db.Registrations.Where(r => r.Id == known.RegistrationId)
            .Select(r => r.ParticipantCategoryId).FirstOrDefaultAsync(ct);
        return await permissions.HasTicketPermissionAsync(User, categoryId, TicketAction.MarkPaid, ct)
            ? Ok(new { booked = true })
            : Forbid();
    }
}
