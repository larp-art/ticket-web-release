using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

/// <summary>Areale und Räume zwischen Spielerverteilung und Location abgleichen, siehe <see cref="LocationAreaSync"/>.</summary>
[ApiController]
[Route("api/events/{slug}/distribution")]
[EventAccess(EventRights.Distribution, GlobalPolicy = "ManageDistribution")]
public class DistributionLocationController(AppDbContext db, IFileStorageService fileStorage) : ControllerBase
{
    private LocationAreaSync Sync => new(db, fileStorage);

    private ConflictObjectResult Changed() => Conflict(new { code = "changed" });

    // ── Location → Veranstaltung ─────────────────────────────────────────────

    [HttpGet("location-diff")]
    public async Task<IActionResult> LocationDiff(string slug, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking().Include(e => e.Location).FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        if (ev.LocationId is not { } locationId)
            return Ok(new
            {
                hasChanges = false, hidden = false, locationId = (Guid?)null, locationName = (string?)null, hubNews = (object?)null,
                revision = "", items = Array.Empty<object>(),
            });

        var preview = await Sync.PreviewPullAsync(ev.Id, locationId, ct);
        return Ok(new
        {
            hasChanges = preview.Items.Count > 0, hidden = ev.LocationNewsHiddenAt != null, locationId = (Guid?)locationId,
            locationName = ev.Location?.Name, hubNews = await HubNewsAsync(ev.Location, ct), preview.Revision, preview.Items,
        });
    }

    /// <summary>
    /// Neuerungen beim Hub zur Location dieser Veranstaltung (Stand der letzten Abfrage, stündlich im Hintergrund): bei einer
    /// übernommenen Location ein neuerer Stand ("update"), bei einer eigenen neue erweiterte Fassungen ("variants"). Geladen wird
    /// beides im Location-Modul; null = nichts Neues.
    /// </summary>
    private async Task<object?> HubNewsAsync(Location? location, CancellationToken ct)
    {
        if (location == null) return null;
        if (location.IsPulled)
            return location.HubUpdateRevision != null && await db.LocationHubs.AnyAsync(h => h.Id == location.PulledFromHubId && h.Enabled, ct)
                ? new { kind = "update", count = 1 } : null;
        var links = await db.LocationHubLinks.AsNoTracking()
            .Where(l => l.LocationId == location.Id && l.VariantsJson != null && !l.Withdraw && l.Hub.Enabled).ToListAsync(ct);
        var count = links.Sum(l => HubVariants.Open(l).Count);
        return count > 0 ? new { kind = "variants", count } : null;
    }

    /// <summary>Blendet den Hinweis auf Neuerungen der Location in der Spielerverteilung aus. Wieder einblenden geht nur
    /// bei der Location (LocationsController.ShowNews), dort ist es auch vermerkt.</summary>
    [HttpPost("location-news/hide")]
    public async Task<IActionResult> HideLocationNews(string slug, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        if (ev.LocationId == null) return BadRequest(new { error = L.T("groups.location.none") });
        ev.LocationNewsHiddenAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Lädt die ausgewählten Änderungen der Location; 409, wenn sich seit der Vorschau etwas geändert hat.</summary>
    [HttpPost("sync-location")]
    public async Task<IActionResult> SyncLocation(string slug, [FromBody] SyncLocationRequest request, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        if (ev.LocationId is not { } locationId) return BadRequest(new { error = L.T("groups.location.none") });

        var removed = await Sync.PullAsync(ev.Id, locationId, request.Revision, request.Add, request.Overwrite, request.RemoveExcessAssignments, ct);
        return removed == null ? Changed() : Ok(new { removedAssignments = removed });
    }

    // ── Veranstaltung → Location ─────────────────────────────────────────────
    // Die Location gilt für alle Veranstaltungen: Dafür braucht es zusätzlich das Recht, Locations zu bearbeiten.

    /// <summary>Vorschau. target: leer = Vorschlag, "new" = neues Areal, sonst die Id eines Areals der Location.</summary>
    [HttpGet("positions/{id:guid}/location")]
    public async Task<IActionResult> PreviewPush(string slug, Guid id, [FromQuery] string? target,
        [FromServices] IAuthorizationService auth, CancellationToken ct)
    {
        var (position, location, error) = await FindAsync(slug, id, auth, ct);
        if (error != null) return error;
        var preview = await Sync.PreviewPushAsync(position!, location!, string.IsNullOrEmpty(target) ? null : target, ct);
        return preview == null ? Changed() : Ok(preview);
    }

    /// <summary>Übernimmt das Areal in die Location; 409, wenn sich seit der Vorschau etwas geändert hat.</summary>
    [HttpPost("positions/{id:guid}/location")]
    public async Task<IActionResult> Push(string slug, Guid id, [FromBody] PushToLocationRequest request,
        [FromServices] IAuthorizationService auth, [FromServices] LocationHubSync hubSync, CancellationToken ct)
    {
        var (position, location, error) = await FindAsync(slug, id, auth, ct);
        if (error != null) return error;
        var result = await Sync.PushAsync(position!, location!, request.TargetId, request.Revision, request.Name, request.Image, request.Rooms ?? [], ct);
        if (result == null) return Changed();
        if (result.LocationChanged) await hubSync.MarkChangedAsync(location!.Id, ct);
        return Ok(new { result.AreaId });
    }

    private async Task<(DistributionPosition? Position, Location? Location, IActionResult? Error)> FindAsync(string slug, Guid id,
        IAuthorizationService auth, CancellationToken ct)
    {
        if (!(await auth.AuthorizeAsync(User, "EditLocations")).Succeeded)
            return (null, null, StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("groups.location.editRightRequired") }));
        var position = await db.DistributionPositions.Include(p => p.Event).ThenInclude(e => e.Location)
            .FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (position == null) return (null, null, NotFound());
        if (position.Event.Location == null)
            return (null, null, BadRequest(new { error = L.T("groups.location.eventHasNone") }));
        return (position, position.Event.Location, null);
    }
}

/// <summary>Add und Overwrite: Schlüssel aus der Vorschau, null = alle.</summary>
public record SyncLocationRequest(bool RemoveExcessAssignments, string? Revision = null, string[]? Add = null, string[]? Overwrite = null);

/// <summary>TargetId null = neues Areal. Rooms: Räume, die angelegt oder an der Location überschrieben werden.</summary>
public record PushToLocationRequest(Guid? TargetId, string Revision, bool Name = false, bool Image = false, Guid[]? Rooms = null);
