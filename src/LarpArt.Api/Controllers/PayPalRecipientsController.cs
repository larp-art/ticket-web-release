using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

// PayPal-Empfänger (PayPal.Me-Namen) im Zahlungsdaten-Formular, eigener Bereich neben den IBAN-Zahlungsempfängern.
// Gleiche Berechtigung wie die Kontodaten (Rolle mit "Zahlungsempfänger bearbeiten").
[ApiController]
[Route("api/paypal-recipients")]
[Authorize(Policy = "EditPaymentRecipients")]
public class PayPalRecipientsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var recipients = await db.PayPalRecipients
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .ToListAsync(ct);
        return Ok(recipients.Select(ToDto));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PayPalRecipientRequest request, CancellationToken ct)
    {
        if (Validate(request, out var name, out var meName) is { } error) return error;

        var maxOrder = await db.PayPalRecipients.MaxAsync(r => (int?)r.SortOrder, ct) ?? -1;
        var recipient = new PayPalRecipient { Id = Guid.NewGuid(), Name = name, PayPalMeName = meName, SortOrder = maxOrder + 1 };
        db.PayPalRecipients.Add(recipient);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ToDto(recipient));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] PayPalRecipientRequest request, CancellationToken ct)
    {
        var recipient = await db.PayPalRecipients.FindAsync([id], ct);
        if (recipient == null) return NotFound();
        if (Validate(request, out var name, out var meName) is { } error) return error;

        recipient.Name = name;
        recipient.PayPalMeName = meName;
        await db.SaveChangesAsync(ct);
        return Ok(ToDto(recipient));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var recipient = await db.PayPalRecipients.FindAsync([id], ct);
        if (recipient == null) return NotFound();

        // Kein Fremdschlüssel (wie bei den IBAN-Empfängern): Veranstaltungen fallen auf den ersten PayPal-Empfänger zurück
        await db.Events
            .Where(e => e.PayPalRecipientId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.PayPalRecipientId, (Guid?)null), ct);
        await db.EventParticipantCategories
            .Where(c => c.PayPalRecipientId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.PayPalRecipientId, (Guid?)null), ct);

        db.PayPalRecipients.Remove(recipient);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    BadRequestObjectResult? Validate(PayPalRecipientRequest request, out string name, out string meName)
    {
        name = request.Name?.Trim() ?? "";
        meName = PayPalMe.Normalize(request.PayPalMe) ?? "";
        if (name.Length == 0) return BadRequest(new { error = "Name darf nicht leer sein." });
        if (meName.Length == 0)
            return BadRequest(new { error = "Bitte einen gültigen PayPal.Me-Namen oder Link angeben (z.B. paypal.me/meinverein)." });
        return null;
    }

    static object ToDto(PayPalRecipient r) => new { r.Id, r.Name, r.PayPalMeName, Url = PayPalMe.Url(r.PayPalMeName), r.SortOrder };
}

// PayPalMe: Name oder Link, wird auf den Namen normalisiert
public record PayPalRecipientRequest(string? Name, string? PayPalMe);
