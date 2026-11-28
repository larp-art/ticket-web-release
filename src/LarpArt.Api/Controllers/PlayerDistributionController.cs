using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/events/{slug}/distribution")]
[Authorize(Policy = "ManageDistribution")]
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

        var participants = await db.Registrations
            .Where(r => r.EventId == ev.Id && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred")
            .Select(r => new
            {
                r.Id,
                r.FirstName,
                r.LastName,
                r.AssignedGroup,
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

        return Ok(new { positions, rooms, assignments, participants });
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
    public async Task<IActionResult> UploadPositionBackground(string slug, Guid id, IFormFile file, CancellationToken ct)
    {
        var pos = await db.DistributionPositions
            .FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (pos == null) return NotFound();

        var oldUrl = pos.BackgroundImageUrl;
        string? url;
        try { url = await fileStorage.SaveImageAsync(file.OpenReadStream(), file.FileName, "distribution-bg", ct); }
        catch (LarpArt.Infrastructure.Services.InvalidImageException) { return BadRequest("Ungültiges Bildformat."); }
        if (url == null) return BadRequest("Ungültiges Bildformat.");

        pos.BackgroundImageUrl = url;
        await db.SaveChangesAsync(ct);

        if (oldUrl != null) fileStorage.TryDelete(oldUrl);
        return Ok(new { url });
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

        if (oldUrl != null) fileStorage.TryDelete(oldUrl);
        return NoContent();
    }

    [HttpDelete("positions/{id}")]
    [Authorize(Roles = "Admin,Editor,EventManager")]
    public async Task<IActionResult> DeletePosition(string slug, Guid id, CancellationToken ct)
    {
        var pos = await db.DistributionPositions
            .FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (pos == null) return NotFound();

        db.DistributionPositions.Remove(pos);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Zimmer ──────────────────────────────────────────────────────────────

    [HttpPost("rooms")]
    public async Task<IActionResult> CreateRoom(string slug, [FromBody] RoomRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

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
    [Authorize(Roles = "Admin,Editor,EventManager")]
    public async Task<IActionResult> DeleteRoom(string slug, Guid id, CancellationToken ct)
    {
        var room = await db.DistributionRooms
            .FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (room == null) return NotFound();

        db.DistributionRooms.Remove(room);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Zuweisung ────────────────────────────────────────────────────────────

    /// <summary>Belegt diese Anmeldung ein Bett? Stornierte, übertragene und gelöschte nicht (siehe GetDistribution).</summary>
    private static bool IsActive(Registration r) => !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred";

    [HttpPut("registrations/{registrationId}/assignment")]
    public async Task<IActionResult> SetAssignment(string slug, Guid registrationId, [FromBody] AssignmentBodyRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var existing = await db.DistributionAssignments
            .FirstOrDefaultAsync(a => a.RegistrationId == registrationId && a.Room.EventId == ev.Id, ct);
        if (existing != null)
            db.DistributionAssignments.Remove(existing);

        var reg = await db.Registrations.FindAsync([registrationId], ct);

        if (request.RoomId.HasValue)
        {
            var room = await db.DistributionRooms
                .Include(r => r.Position)
                .FirstOrDefaultAsync(r => r.Id == request.RoomId.Value && r.EventId == ev.Id, ct);
            if (room == null) return NotFound("Zimmer nicht gefunden.");

            if (request.SlotIndex < 0 || request.SlotIndex >= room.BedCount)
                return BadRequest("Ungültiger Slot-Index.");

            var occupant = await db.DistributionAssignments
                .Include(a => a.Registration)
                .FirstOrDefaultAsync(a => a.RoomId == request.RoomId.Value && a.SlotIndex == request.SlotIndex, ct);
            if (occupant != null && occupant.Id != existing?.Id)
            {
                if (IsActive(occupant.Registration))
                    return Conflict("Dieser Platz ist bereits belegt.");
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

            if (reg != null)
            {
                var roomLabel = room.Position != null
                    ? $"{room.Position.Name} / {room.Name}"
                    : room.Name;
                reg.AssignedRoom = room.BedCount > 1
                    ? $"{roomLabel} ({request.SlotIndex + 1}/{room.BedCount})"
                    : roomLabel;
            }
        }
        else
        {
            if (reg != null) reg.AssignedRoom = null;
        }


        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Location-Sync ────────────────────────────────────────────────────────

    [HttpGet("location-diff")]
    public async Task<IActionResult> LocationDiff(string slug, CancellationToken ct)
    {
        var ev = await db.Events.Include(e => e.Location).FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        if (ev.LocationId == null) return Ok(new { hasChanges = false, items = Array.Empty<object>() });

        var sourceAreas = await db.LocationAreas
            .Where(a => a.LocationId == ev.LocationId)
            .Include(a => a.Rooms)
            .ToListAsync(ct);

        var distPositions = await db.DistributionPositions
            .Where(p => p.EventId == ev.Id && p.SourceAreaId != null)
            .ToListAsync(ct);

        var distRooms = await db.DistributionRooms
            .Where(r => r.EventId == ev.Id && r.SourceRoomId != null)
            .Include(r => r.Assignments)
            .ToListAsync(ct);

        var items = new List<object>();

        foreach (var src in sourceAreas)
        {
            var dist = distPositions.FirstOrDefault(p => p.SourceAreaId == src.Id);
            if (dist == null)
                items.Add(new { type = "new-area", name = src.Name });
            else if (dist.Name != src.Name)
                items.Add(new { type = "renamed-area", oldName = dist.Name, newName = src.Name });

            foreach (var srcRoom in src.Rooms)
            {
                var distRoom = distRooms.FirstOrDefault(r => r.SourceRoomId == srcRoom.Id);
                if (distRoom == null)
                    items.Add(new { type = "new-room", areaName = src.Name, name = srcRoom.Name, capacity = srcRoom.Capacity });
                else if (distRoom.BedCount != srcRoom.Capacity || distRoom.Name != srcRoom.Name)
                {
                    var assigned = await db.DistributionAssignments.CountAsync(a => a.RoomId == distRoom.Id && !a.Registration.IsDeleted
                        && a.Registration.Status != "Cancelled" && a.Registration.Status != "Transferred", ct);
                    items.Add(new
                    {
                        type = "changed-room",
                        areaName = src.Name,
                        name = distRoom.Name,
                        newName = srcRoom.Name,
                        oldCapacity = distRoom.BedCount,
                        newCapacity = srcRoom.Capacity,
                        assignedCount = assigned,
                        overbooked = assigned > srcRoom.Capacity,
                    });
                }
            }
        }

        return Ok(new { hasChanges = items.Count > 0, items });
    }

    [HttpPost("sync-location")]
    public async Task<IActionResult> SyncLocation(string slug, [FromBody] SyncLocationRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        if (ev.LocationId == null) return BadRequest("Keine Location zugeordnet.");

        var sourceAreas = await db.LocationAreas
            .Where(a => a.LocationId == ev.LocationId)
            .Include(a => a.Rooms)
            .ToListAsync(ct);

        var distPositions = await db.DistributionPositions
            .Where(p => p.EventId == ev.Id)
            .ToListAsync(ct);

        var distRooms = await db.DistributionRooms
            .Where(r => r.EventId == ev.Id)
            .Include(r => r.Assignments)
            .ToListAsync(ct);

        var removedAssignments = new List<Guid>();

        foreach (var src in sourceAreas)
        {
            var dist = distPositions.FirstOrDefault(p => p.SourceAreaId == src.Id);
            if (dist == null)
            {
                dist = new DistributionPosition
                {
                    Id = Guid.NewGuid(),
                    EventId = ev.Id,
                    Name = src.Name,
                    SourceAreaId = src.Id,
                    SortOrder = src.SortOrder,
                    BackgroundImageUrl = src.BackgroundImageUrl,
                };
                db.DistributionPositions.Add(dist);
                distPositions.Add(dist);
            }
            else
            {
                dist.Name = src.Name;
            }

            foreach (var srcRoom in src.Rooms)
            {
                var distRoom = distRooms.FirstOrDefault(r => r.SourceRoomId == srcRoom.Id);
                if (distRoom == null)
                {
                    db.DistributionRooms.Add(new DistributionRoom
                    {
                        Id = Guid.NewGuid(),
                        EventId = ev.Id,
                        PositionId = dist.Id,
                        SourceRoomId = srcRoom.Id,
                        Name = srcRoom.Name,
                        BedCount = srcRoom.Capacity,
                        SortOrder = srcRoom.SortOrder,
                    });
                }
                else
                {
                    distRoom.Name = srcRoom.Name;
                    if (distRoom.BedCount > srcRoom.Capacity && request.RemoveExcessAssignments)
                    {
                        var excess = distRoom.Assignments
                            .OrderByDescending(a => a.SlotIndex)
                            .Where(a => a.SlotIndex >= srcRoom.Capacity)
                            .ToList();
                        foreach (var a in excess)
                        {
                            db.DistributionAssignments.Remove(a);
                            removedAssignments.Add(a.RegistrationId);
                        }
                    }
                    distRoom.BedCount = srcRoom.Capacity;
                    distRoom.PositionId = dist.Id;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { removedAssignments });
    }

    // ── Gruppen aus Charaktergruppen importieren ─────────────────────────────

    [HttpPost("assignments/import")]
    public async Task<IActionResult> ImportGroups(string slug, [FromBody] ImportGroupsRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var registrations = await db.Registrations
            .Where(r => r.EventId == ev.Id && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred")
            .ToListAsync(ct);

        int count = 0;
        foreach (var reg in registrations)
        {
            if (!string.IsNullOrWhiteSpace(reg.CharacterGroup) &&
                (request.Overwrite || string.IsNullOrWhiteSpace(reg.AssignedGroup)))
            {
                reg.AssignedGroup = reg.CharacterGroup!.Trim();
                count++;
            }
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { updated = count });
    }
}

public record PositionRequest(string Name, int? SortOrder);
public record RoomRequest(string Name, int BedCount, Guid? PositionId, string? PositionDetail, int? SortOrder);
public record RoomPositionRequest(double X, double Y);
public record AssignmentBodyRequest(Guid? RoomId, int SlotIndex);
public record ImportGroupsRequest(bool Overwrite);
public record SyncLocationRequest(bool RemoveExcessAssignments);
