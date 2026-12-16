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

[ApiController]
[Route("api/events/{slug}/distribution")]
[EventAccess(EventRights.Distribution, GlobalPolicy = "ManageDistribution")]
public class PlayerDistributionController(AppDbContext db, IFileStorageService fileStorage) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetDistribution(string slug, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var positions = await db.DistributionPositions
            .Where(p => p.EventId == ev.Id)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.SortOrder, p.BackgroundImageUrl })
            .ToListAsync(ct);

        var rooms = await db.DistributionRooms
            .Where(r => r.EventId == ev.Id)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new { r.Id, r.PositionId, r.Name, r.BedCount, r.PositionDetail, r.SortOrder, r.X, r.Y })
            .ToListAsync(ct);

        // Nur Betten aktiver Anmeldungen: Stornierte, übertragene oder gelöschte Anmeldungen behalten ihre Zuweisung in der
        // Datenbank (bei einer Reaktivierung liegt sie wieder im alten Bett), zählen aber nicht als belegt — sonst stimmte die
        // Belegung auf dem Lageplan nicht mit den sichtbaren Betten überein.
        var assignments = await db.DistributionAssignments
            .Where(a => a.Room.EventId == ev.Id && !a.Registration.IsDeleted
                && a.Registration.Status != "Cancelled" && a.Registration.Status != "Transferred")
            .Select(a => new { a.Id, a.RoomId, a.RegistrationId, a.SlotIndex })
            .ToListAsync(ct);

        // Frei auf dem Lageplan liegende Personen, aus demselben Grund nur von aktiven Anmeldungen
        var markers = await db.DistributionMarkers
            .Where(m => m.Position.EventId == ev.Id && !m.Registration.IsDeleted
                && m.Registration.Status != "Cancelled" && m.Registration.Status != "Transferred")
            .Select(m => new { m.RegistrationId, m.PositionId, m.ShapeId, m.X, m.Y, m.GroupPlanner })
            .ToListAsync(ct);

        var camps = await CampGroupLookup.LoadAsync(db, ev.Id, ct);

        var registrations = await db.Registrations
            .Where(r => r.EventId == ev.Id && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred")
            .Select(r => new
            {
                r.Id,
                r.FirstName,
                r.LastName,
                r.AssignedGroup,
                r.CampGroupId,
                r.Status,
                ParticipantCategoryName = db.EventParticipantCategories
                    .Where(c => c.Id == r.ParticipantCategoryId)
                    .Select(c => c.Name)
                    .FirstOrDefault(),
            })
            .OrderBy(r => r.AssignedGroup == null || r.AssignedGroup == "")
            .ThenBy(r => r.AssignedGroup)
            .ThenBy(r => r.LastName)
            .ToListAsync(ct);

        var participants = registrations.Select(r => new
        {
            r.Id, r.FirstName, r.LastName, r.AssignedGroup, r.Status, r.ParticipantCategoryName,
            CampGroupId = camps.Resolve(r.CampGroupId, r.AssignedGroup),
            // Von Hand zugeordnet statt über die Gruppe
            CampGroupManual = r.CampGroupId != null,
        });

        return Ok(new { positions, rooms, assignments, markers, participants, campGroups = camps.Groups });
    }

    // ── Positionen ──────────────────────────────────────────────────────────

    [HttpPost("positions")]
    public async Task<IActionResult> CreatePosition(string slug, [FromBody] PositionRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var maxOrder = await db.DistributionPositions
            .Where(p => p.EventId == ev.Id)
            .MaxAsync(p => (int?)p.SortOrder, ct) ?? -1;

        var pos = new DistributionPosition
        {
            Id = Guid.NewGuid(),
            EventId = ev.Id,
            Name = request.Name.Trim(),
            SortOrder = maxOrder + 1,
        };
        db.DistributionPositions.Add(pos);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetDistribution), new { slug }, new { pos.Id, pos.Name, pos.SortOrder, pos.BackgroundImageUrl });
    }

    [HttpPut("positions/{id}")]
    public async Task<IActionResult> UpdatePosition(string slug, Guid id, [FromBody] PositionRequest request, CancellationToken ct)
    {
        var pos = await db.DistributionPositions
            .FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (pos == null) return NotFound();

        pos.Name = request.Name.Trim();
        if (request.SortOrder.HasValue) pos.SortOrder = request.SortOrder.Value;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("positions/{id}/background")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> UploadPositionBackground(string slug, Guid id, IFormFile file,
        [FromServices] LocationHubSync hubSync, CancellationToken ct)
    {
        var pos = await db.DistributionPositions
            .FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (pos == null) return NotFound();

        var oldUrl = pos.BackgroundImageUrl;
        string? url;
        try { url = await fileStorage.SaveImageAsync(file.OpenReadStream(), file.FileName, "distribution-bg", ct); }
        catch (LarpArt.Infrastructure.Services.InvalidImageException ex) { return BadRequest(new { error = ex.UserMessage }); }
        if (url == null) return BadRequest(new { error = L.T("groups.distribution.imageFormat") });

        pos.BackgroundImageUrl = url;
        // Ist das Areal mit einem der Location verknüpft, liegt der Grundriss automatisch auch dort
        var copy = await new LocationAreaSync(db, fileStorage).CopyFloorPlanToLocationAsync(pos, ct);
        await db.SaveChangesAsync(ct);

        await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, oldUrl, ct);
        if (copy != null)
        {
            if (copy.OldImage != oldUrl) await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, copy.OldImage, ct);
            await hubSync.MarkChangedAsync(copy.LocationId, ct);
        }
        return Ok(new { url, savedAtLocation = copy != null });
    }

    [HttpDelete("positions/{id}/background")]
    public async Task<IActionResult> DeletePositionBackground(string slug, Guid id, CancellationToken ct)
    {
        var pos = await db.DistributionPositions
            .FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (pos == null) return NotFound();

        var oldUrl = pos.BackgroundImageUrl;
        pos.BackgroundImageUrl = null;
        await db.SaveChangesAsync(ct);

        await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, oldUrl, ct);
        return NoContent();
    }

    [HttpDelete("positions/{id}")]
    [EventAccess(EventRights.Distribution, GlobalRoles = "Admin,Editor,EventManager")]
    public async Task<IActionResult> DeletePosition(string slug, Guid id, CancellationToken ct)
    {
        var pos = await db.DistributionPositions
            .FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (pos == null) return NotFound();

        // Personen auf dem Lageplan des Areals: ihre Plätze verschwinden mit dem Areal, also auch die Angabe im Ticket
        foreach (var marker in await db.DistributionMarkers.Include(m => m.Registration).Where(m => m.PositionId == id).ToListAsync(ct))
        {
            marker.Registration.AssignedRoom = null;
            db.DistributionMarkers.Remove(marker);
        }
        db.DistributionPositions.Remove(pos);
        await db.SaveChangesAsync(ct);
        await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, pos.BackgroundImageUrl, ct);
        return NoContent();
    }

    // ── Zimmer ──────────────────────────────────────────────────────────────

    [HttpPost("rooms")]
    public async Task<IActionResult> CreateRoom(string slug, [FromBody] RoomRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        if (!await IsOwnPositionAsync(ev.Id, request.PositionId, ct)) return NotFound();

        var maxOrder = await db.DistributionRooms
            .Where(r => r.EventId == ev.Id)
            .MaxAsync(r => (int?)r.SortOrder, ct) ?? -1;

        var room = new DistributionRoom
        {
            Id = Guid.NewGuid(),
            EventId = ev.Id,
            PositionId = request.PositionId,
            Name = request.Name.Trim(),
            BedCount = Math.Max(1, request.BedCount),
            PositionDetail = request.PositionDetail?.Trim(),
            SortOrder = maxOrder + 1,
        };
        db.DistributionRooms.Add(room);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetDistribution), new { slug }, new { room.Id, room.PositionId, room.Name, room.BedCount, room.PositionDetail, room.SortOrder, room.X, room.Y });
    }

    [HttpPut("rooms/{id}")]
    public async Task<IActionResult> UpdateRoom(string slug, Guid id, [FromBody] RoomRequest request, CancellationToken ct)
    {
        var room = await db.DistributionRooms
            .FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (room == null) return NotFound();
        if (!await IsOwnPositionAsync(room.EventId, request.PositionId, ct)) return NotFound();

        room.PositionId = request.PositionId;
        room.Name = request.Name.Trim();
        room.BedCount = Math.Max(1, request.BedCount);
        room.PositionDetail = request.PositionDetail?.Trim();
        if (request.SortOrder.HasValue) room.SortOrder = request.SortOrder.Value;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPatch("rooms/{id}/position")]
    public async Task<IActionResult> UpdateRoomPosition(string slug, Guid id, [FromBody] RoomPositionRequest request, CancellationToken ct)
    {
        var room = await db.DistributionRooms
            .FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (room == null) return NotFound();

        room.X = Math.Clamp(request.X, 0, 100);
        room.Y = Math.Clamp(request.Y, 0, 100);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("rooms/{id}/position")]
    public async Task<IActionResult> ClearRoomPosition(string slug, Guid id, CancellationToken ct)
    {
        var room = await db.DistributionRooms
            .FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (room == null) return NotFound();

        room.X = null;
        room.Y = null;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("rooms/{id}")]
    [EventAccess(EventRights.Distribution, GlobalRoles = "Admin,Editor,EventManager")]
    public async Task<IActionResult> DeleteRoom(string slug, Guid id, CancellationToken ct)
    {
        var room = await db.DistributionRooms
            .FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (room == null) return NotFound();

        db.DistributionRooms.Remove(room);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Areal nur aus derselben Veranstaltung (null = ohne Areal)
    private async Task<bool> IsOwnPositionAsync(Guid eventId, Guid? positionId, CancellationToken ct) =>
        positionId == null || await db.DistributionPositions.AnyAsync(p => p.Id == positionId && p.EventId == eventId, ct);

    // ── Zuweisung ────────────────────────────────────────────────────────────

    /// <summary>Belegt diese Anmeldung ein Bett? Stornierte, übertragene und gelöschte nicht (siehe GetDistribution).</summary>
    private static bool IsActive(Registration r) => !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred";

    [HttpPut("registrations/{registrationId}/assignment")]
    public async Task<IActionResult> SetAssignment(string slug, Guid registrationId, [FromBody] AssignmentBodyRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        var reg = await db.Registrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.EventId == ev.Id, ct);
        if (reg == null) return NotFound();

        var existing = await db.DistributionAssignments
            .FirstOrDefaultAsync(a => a.RegistrationId == registrationId && a.Room.EventId == ev.Id, ct);
        if (existing != null)
            db.DistributionAssignments.Remove(existing);

        // Entweder Bett oder Platz auf dem Lageplan: Ein Bett (und "herausnehmen") hebt den Platz auf dem Lageplan auf
        var marker = await db.DistributionMarkers.FirstOrDefaultAsync(m => m.RegistrationId == registrationId && m.Position.EventId == ev.Id, ct);

        if (request.RoomId.HasValue)
        {
            var room = await db.DistributionRooms
                .Include(r => r.Position)
                .FirstOrDefaultAsync(r => r.Id == request.RoomId.Value && r.EventId == ev.Id, ct);
            if (room == null) return NotFound(L.T("groups.distribution.roomNotFound"));

            if (request.SlotIndex < 0 || request.SlotIndex >= room.BedCount)
                return BadRequest(L.T("groups.distribution.slotInvalid"));

            var occupant = await db.DistributionAssignments
                .Include(a => a.Registration)
                .FirstOrDefaultAsync(a => a.RoomId == request.RoomId.Value && a.SlotIndex == request.SlotIndex, ct);
            if (occupant != null && occupant.Id != existing?.Id)
            {
                if (IsActive(occupant.Registration))
                    return Conflict(L.T("groups.distribution.slotTaken"));
                // Bett einer stornierten/übertragenen/gelöschten Anmeldung: gilt als frei, die alte Zuweisung weicht.
                db.DistributionAssignments.Remove(occupant);
                occupant.Registration.AssignedRoom = null;
                await db.SaveChangesAsync(ct);   // eindeutiger Index (RoomId, SlotIndex): erst löschen, dann neu anlegen
            }

            db.DistributionAssignments.Add(new DistributionAssignment
            {
                Id = Guid.NewGuid(),
                RoomId = request.RoomId.Value,
                RegistrationId = registrationId,
                SlotIndex = request.SlotIndex,
            });

            reg.AssignedRoom = LocationAreaSync.BedLabel(room.Position?.Name, room.Name, room.BedCount, request.SlotIndex);
        }
        else
        {
            reg.AssignedRoom = null;
        }

        if (marker != null)
            db.DistributionMarkers.Remove(marker);

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Person frei auf den Lageplan eines Areals legen oder dort verschieben, oder mit <c>ShapeId</c> auf einem
    /// gezeichneten Platz unterbringen (409, wenn er voll ist). Ein bisheriges Bett wird frei; im Ticket steht danach der Name des
    /// Platzes bzw. des Areals. Herunternehmen: SetAssignment mit roomId null.</summary>
    [HttpPut("registrations/{registrationId:guid}/marker")]
    public async Task<IActionResult> SetMarker(string slug, Guid registrationId, [FromBody] MarkerRequest request, CancellationToken ct)
    {
        var position = await db.DistributionPositions.FirstOrDefaultAsync(p => p.Id == request.PositionId && p.Event.Slug == slug, ct);
        if (position == null) return NotFound();
        var reg = await db.Registrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.EventId == position.EventId, ct);
        if (reg == null) return NotFound();

        SitePlanShape? plot = null;
        if (request.ShapeId is { } shapeId)
        {
            var json = await db.SitePlans.Where(s => s.PositionId == position.Id).Select(s => s.Json).FirstOrDefaultAsync(ct);
            plot = json == null ? null : SitePlanDocument.Parse(json).FindPlot(shapeId);
            if (plot == null) return NotFound(L.T("groups.distribution.plotGone"));
            if (plot.Capacity is { } capacity)
            {
                var taken = await db.DistributionMarkers.CountAsync(m => m.PositionId == position.Id && m.ShapeId == shapeId
                    && m.RegistrationId != registrationId && !m.Registration.IsDeleted
                    && m.Registration.Status != "Cancelled" && m.Registration.Status != "Transferred", ct);
                if (taken >= capacity) return Conflict(L.T("groups.distribution.plotFull"));
            }
        }

        var bed = await db.DistributionAssignments.FirstOrDefaultAsync(a => a.RegistrationId == registrationId, ct);
        if (bed != null)
            db.DistributionAssignments.Remove(bed);

        var marker = await db.DistributionMarkers.FirstOrDefaultAsync(m => m.RegistrationId == registrationId, ct);
        if (marker == null)
        {
            marker = new DistributionMarker { Id = Guid.NewGuid(), RegistrationId = registrationId };
            db.DistributionMarkers.Add(marker);
        }
        // Gruppenplaner gilt nur für die Fläche, auf der jemand liegt
        if (marker.PositionId != position.Id || marker.ShapeId != plot?.Id) marker.GroupPlanner = false;
        marker.PositionId = position.Id;
        marker.X = Math.Clamp(request.X, 0, 100);
        marker.Y = Math.Clamp(request.Y, 0, 100);
        marker.ShapeId = plot?.Id;
        reg.AssignedRoom = SitePlansController.PlaceLabel(position, plot);

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Person als Gruppenplaner ihrer Fläche markieren oder das zurücknehmen. Nur auf einem gezeichneten Platz,
    /// höchstens <see cref="DistributionMarker.MaxGroupPlanners"/> je Fläche (409 code "limit").</summary>
    [HttpPut("registrations/{registrationId:guid}/group-planner")]
    public async Task<IActionResult> SetGroupPlanner(string slug, Guid registrationId, [FromBody] GroupPlannerRequest request, CancellationToken ct)
    {
        var marker = await db.DistributionMarkers.FirstOrDefaultAsync(m => m.RegistrationId == registrationId && m.Position.Event.Slug == slug, ct);
        if (marker?.ShapeId == null) return NotFound();
        if (request.GroupPlanner && !marker.GroupPlanner)
        {
            var planners = await db.DistributionMarkers.CountAsync(m => m.PositionId == marker.PositionId && m.ShapeId == marker.ShapeId
                && m.GroupPlanner && !m.Registration.IsDeleted
                && m.Registration.Status != "Cancelled" && m.Registration.Status != "Transferred", ct);
            if (planners >= DistributionMarker.MaxGroupPlanners)
                return Conflict(new { code = "limit", error = L.T("groups.distribution.groupPlannerLimit") });
        }
        marker.GroupPlanner = request.GroupPlanner;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

public record GroupPlannerRequest(bool GroupPlanner);

public record PositionRequest(string Name, int? SortOrder);
public record RoomRequest(string Name, int BedCount, Guid? PositionId, string? PositionDetail, int? SortOrder);
public record RoomPositionRequest(double X, double Y);
public record MarkerRequest(Guid PositionId, double X, double Y, Guid? ShapeId = null);
public record AssignmentBodyRequest(Guid? RoomId, int SlotIndex);
