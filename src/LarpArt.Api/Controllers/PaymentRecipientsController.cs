using LarpArt.Application;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

// Verwaltung mehrerer Zahlungsempfänger (Kontodaten) — der Inhalt der Zahlungsaufforderungs-
// Mail selbst (Betreff/Text/Frist/Fußzeile) bleibt separat unter /settings/payment-request-template.
// Nur Admin, da hier Kontodaten (IBAN etc.) einsehbar/editierbar sind.
// Jede Änderung gilt sofort auch für Addons (ShopPaymentConfig).
[ApiController]
[Route("api/payment-recipients")]
[Authorize(Policy = "EditPaymentRecipients")]
public class PaymentRecipientsController(AppDbContext db, ShopPaymentConfig shopPayment) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var recipients = await db.PaymentRecipients
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .ToListAsync(ct);
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(new { recipients, defaultRecipientId = settings?.DefaultPaymentRecipientId });
    }

    // Kontoinhaber nur im SEPA-Zeichensatz, sonst lehnen Banking-Apps die Überweisung bzw. den QR-Code ab (siehe Sepa)
    static BadRequestObjectResult? InvalidAccountHolder(PaymentRecipientRequest request) =>
        Sepa.InvalidChars(request.Kontoinhaber) is { Count: > 0 } chars
            ? new BadRequestObjectResult(new { error = L.T("admin.sepa.accountHolderInvalid", ("chars", string.Join(" ", chars))) })
            : null;

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PaymentRecipientRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(L.T("admin.media.nameEmpty"));
        if (InvalidAccountHolder(request) is { } invalid) return invalid;

        var maxOrder = await db.PaymentRecipients.MaxAsync(r => (int?)r.SortOrder, ct) ?? -1;
        var recipient = new PaymentRecipient
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Kontoinhaber = request.Kontoinhaber?.Trim() ?? "",
            Iban = request.Iban?.Trim().ToUpperInvariant() ?? "",
            Bic = string.IsNullOrWhiteSpace(request.Bic) ? null : request.Bic.Trim().ToUpperInvariant(),
            Bank = string.IsNullOrWhiteSpace(request.Bank) ? null : request.Bank.Trim(),
            SortOrder = maxOrder + 1,
        };
        db.PaymentRecipients.Add(recipient);
        await db.SaveChangesAsync(ct);

        // Erster angelegter Empfänger wird automatisch Standard, damit die
        // Zahlungsaufforderung sofort funktioniert, ohne dass man daran denken muss.
        var settings = await GetOrCreateSettings(ct);
        if (settings.DefaultPaymentRecipientId == null)
            settings.DefaultPaymentRecipientId = recipient.Id;
        await db.SaveChangesAsync(ct);
        await shopPayment.ApplyAsync(db, CancellationToken.None);

        return StatusCode(StatusCodes.Status201Created, recipient);
    }

    [HttpPut("default")]
    public async Task<IActionResult> SetDefault([FromBody] SetDefaultPaymentRecipientRequest request, CancellationToken ct)
    {
        if (request.Id != null && !await db.PaymentRecipients.AnyAsync(r => r.Id == request.Id, ct))
            return NotFound();

        var settings = await GetOrCreateSettings(ct);
        settings.DefaultPaymentRecipientId = request.Id;
        await db.SaveChangesAsync(ct);
        await shopPayment.ApplyAsync(db, CancellationToken.None);
        return NoContent();
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] PaymentRecipientRequest request, CancellationToken ct)
    {
        var recipient = await db.PaymentRecipients.FindAsync([id], ct);
        if (recipient == null) return NotFound();

        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(L.T("admin.media.nameEmpty"));
        if (InvalidAccountHolder(request) is { } invalid) return invalid;

        recipient.Name = request.Name.Trim();
        recipient.Kontoinhaber = request.Kontoinhaber?.Trim() ?? "";
        recipient.Iban = request.Iban?.Trim().ToUpperInvariant() ?? "";
        recipient.Bic = string.IsNullOrWhiteSpace(request.Bic) ? null : request.Bic.Trim().ToUpperInvariant();
        recipient.Bank = string.IsNullOrWhiteSpace(request.Bank) ? null : request.Bank.Trim();

        await db.SaveChangesAsync(ct);
        await shopPayment.ApplyAsync(db, CancellationToken.None);
        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var recipient = await db.PaymentRecipients.FindAsync([id], ct);
        if (recipient == null) return NotFound();

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings?.DefaultPaymentRecipientId == id)
            settings.DefaultPaymentRecipientId = null;

        // Kein DB-seitiger Fremdschlüssel auf PaymentRecipientId (bewusst, wie schon bei
        // SiteSettings.DefaultPaymentRecipientId) — Referenzen hier manuell auf null setzen,
        // sonst würden Events/Kategorien stillschweigend auf einen gelöschten Empfänger zeigen.
        await db.Events
            .Where(e => e.PaymentRecipientId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.PaymentRecipientId, (Guid?)null), ct);
        await db.EventParticipantCategories
            .Where(c => c.PaymentRecipientId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.PaymentRecipientId, (Guid?)null), ct);

        db.PaymentRecipients.Remove(recipient);
        await db.SaveChangesAsync(ct);
        await shopPayment.ApplyAsync(db, CancellationToken.None);
        return NoContent();
    }

    async Task<SiteSettings> GetOrCreateSettings(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings != null) return settings;
        settings = new SiteSettings { Id = Guid.NewGuid() };
        db.SiteSettings.Add(settings);
        return settings;
    }
}

public record PaymentRecipientRequest(string? Name, string? Kontoinhaber, string? Iban, string? Bic, string? Bank);
public record SetDefaultPaymentRecipientRequest(Guid? Id);
