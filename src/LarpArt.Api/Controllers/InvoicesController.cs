using LarpArt.Api.Services;
using LarpArt.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Rechnungen und Quittungen zu einer Anmeldung. Der Server liefert nur die Daten, das PDF entsteht im Browser.
/// Ticketverwaltung: wer für die Ticketkategorie Zahlungen erfassen darf ("Bezahlt markieren" der Rollen-Matrix).
/// "Meine Buchung": per Zugangscode, nur wenn Teilnehmende selbst herunterladen dürfen (Einstellungen → Tickets).
/// Die Rechnungsnummer wird beim ersten Abruf vergeben (daher POST) und bleibt danach gleich.
/// </summary>
[ApiController]
public class InvoicesController(IPermissionService permissions, InvoiceService invoices) : ControllerBase
{
    // Für die Knöpfe in der Ticketverwaltung: welche Belege überhaupt eingeschaltet sind
    [HttpGet("api/invoices/flags")]
    [Authorize]
    public async Task<IActionResult> Flags(CancellationToken ct)
    {
        var s = await invoices.LoadSettingsAsync(ct);
        return Ok(new { s.InvoicesEnabled, s.ReceiptsEnabled });
    }

    [HttpPost("api/events/{slug}/registrations/{id:guid}/invoice")]
    [Authorize]
    public async Task<IActionResult> Invoice(string slug, Guid id, CancellationToken ct)
    {
        var reg = await invoices.LoadRegistrationAsync(id, ct);
        if (reg == null || reg.Event.Slug != slug || reg.IsDeleted) return NotFound();
        if (!await permissions.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.MarkPaid, ct))
            return Forbid();
        return ToResult(await invoices.CreateInvoiceAsync(reg, await invoices.LoadSettingsAsync(ct), ct));
    }

    [HttpGet("api/events/{slug}/registrations/{id:guid}/receipt")]
    [Authorize]
    public async Task<IActionResult> Receipt(string slug, Guid id, CancellationToken ct)
    {
        var reg = await invoices.LoadRegistrationAsync(id, ct);
        if (reg == null || reg.Event.Slug != slug || reg.IsDeleted) return NotFound();
        if (!await permissions.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.MarkPaid, ct))
            return Forbid();
        return ToResult(await invoices.CreateReceiptAsync(reg, await invoices.LoadSettingsAsync(ct), ct));
    }

    [HttpPost("api/ticket-portal/my-booking/invoice")]
    public async Task<IActionResult> PortalInvoice([FromBody] PortalDocumentRequest request, CancellationToken ct)
    {
        var reg = await invoices.FindByAccessCodeAsync(request.Email, request.Code, ct);
        if (reg == null) return NotFound(L.T("invoice.bookingNotFound"));
        var settings = await invoices.LoadSettingsAsync(ct);
        if (!settings.ParticipantDownload) return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("invoice.notEnabledForParticipants") });
        return ToResult(await invoices.CreateInvoiceAsync(reg, settings, ct));
    }

    [HttpPost("api/ticket-portal/my-booking/receipt")]
    public async Task<IActionResult> PortalReceipt([FromBody] PortalDocumentRequest request, CancellationToken ct)
    {
        var reg = await invoices.FindByAccessCodeAsync(request.Email, request.Code, ct);
        if (reg == null) return NotFound(L.T("invoice.bookingNotFound"));
        var settings = await invoices.LoadSettingsAsync(ct);
        if (!settings.ParticipantDownload) return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("invoice.notEnabledForParticipants") });
        return ToResult(await invoices.CreateReceiptAsync(reg, settings, ct));
    }

    IActionResult ToResult(InvoiceResult result) =>
        result.Document != null ? Ok(result.Document) : Conflict(new { error = result.Error });
}

public record PortalDocumentRequest(string? Email, string? Code);
