using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "EditLocations")]
public class LocationsController(AppDbContext db, IWebHostEnvironment env, IFileStorageService fileStorage, LocationHubSync hubSync) : ControllerBase
{
    private Guid? CurrentUserId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    // ── Areale ────────────────────────────────────────────────────────────────

    [HttpGet("{id}/areas")]
    public async Task<IActionResult> GetAreas(Guid id, CancellationToken ct)
    {
        var areas = await db.LocationAreas
            .Where(a => a.LocationId == id)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => new
            {
                a.Id, a.Name, a.SortOrder, a.BackgroundImageUrl, a.FloorPlanLicense, a.FloorPlanAuthor, a.FloorPlanAiGenerated,
                Rooms = a.Rooms.OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
                    .Select(r => new { r.Id, r.Name, r.Capacity, r.Notes, r.SortOrder })
            })
            .ToListAsync(ct);
        return Ok(areas);
    }

    [HttpPost("{id}/areas")]
    public async Task<IActionResult> CreateArea(Guid id, [FromBody] AreaRequest req, CancellationToken ct)
    {
        if (!await db.Locations.AnyAsync(l => l.Id == id, ct)) return NotFound();
        var maxOrder = await db.LocationAreas.Where(a => a.LocationId == id).MaxAsync(a => (int?)a.SortOrder, ct) ?? -1;
        var area = new LocationArea { Id = Guid.NewGuid(), LocationId = id, Name = req.Name.Trim(), SortOrder = maxOrder + 1 };
        db.LocationAreas.Add(area);
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return StatusCode(StatusCodes.Status201Created, new { area.Id, area.Name, area.SortOrder, area.BackgroundImageUrl, Rooms = Array.Empty<object>() });
    }

    [HttpPut("{id}/areas/{areaId}")]
    public async Task<IActionResult> UpdateArea(Guid id, Guid areaId, [FromBody] AreaRequest req, CancellationToken ct)
    {
        var area = await db.LocationAreas.FirstOrDefaultAsync(a => a.Id == areaId && a.LocationId == id, ct);
        if (area == null) return NotFound();
        area.Name = req.Name.Trim();
        if (req.SortOrder.HasValue) area.SortOrder = req.SortOrder.Value;
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return NoContent();
    }

    [HttpDelete("{id}/areas/{areaId}")]
    public async Task<IActionResult> DeleteArea(Guid id, Guid areaId, CancellationToken ct)
    {
        var area = await db.LocationAreas.FirstOrDefaultAsync(a => a.Id == areaId && a.LocationId == id, ct);
        if (area == null) return NotFound();
        db.LocationAreas.Remove(area);
        await db.SaveChangesAsync(ct);
        await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, area.BackgroundImageUrl, ct);
        await hubSync.MarkChangedAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id}/areas/{areaId}/background")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> UploadAreaBackground(Guid id, Guid areaId, IFormFile file, CancellationToken ct)
    {
        var area = await db.LocationAreas.FirstOrDefaultAsync(a => a.Id == areaId && a.LocationId == id, ct);
        if (area == null) return NotFound();

        var oldUrl = area.BackgroundImageUrl;
        string? url;
        try { url = await fileStorage.SaveImageAsync(file.OpenReadStream(), file.FileName, "location-area-bg", ct); }
        catch (LarpArt.Infrastructure.Services.InvalidImageException ex) { return BadRequest(new { error = ex.UserMessage }); }
        if (url == null) return BadRequest(new { error = L.T("locations.image.unsupportedFormat") });

        area.BackgroundImageUrl = url;
        // Neue Datei: Lizenz und Urheber gelten nicht mehr
        area.FloorPlanLicense = null;
        area.FloorPlanAuthor = null;
        area.FloorPlanAiGenerated = false;
        await db.SaveChangesAsync(ct);

        await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, oldUrl, ct);
        await hubSync.MarkChangedAsync(id, ct);
        return Ok(new { url });
    }

    [HttpDelete("{id}/areas/{areaId}/background")]
    public async Task<IActionResult> DeleteAreaBackground(Guid id, Guid areaId, CancellationToken ct)
    {
        var area = await db.LocationAreas.FirstOrDefaultAsync(a => a.Id == areaId && a.LocationId == id, ct);
        if (area == null) return NotFound();

        var oldUrl = area.BackgroundImageUrl;
        area.BackgroundImageUrl = null;
        area.FloorPlanLicense = null;
        area.FloorPlanAuthor = null;
        area.FloorPlanAiGenerated = false;
        await db.SaveChangesAsync(ct);

        await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, oldUrl, ct);
        await hubSync.MarkChangedAsync(id, ct);
        return NoContent();
    }

    // ── Räume ─────────────────────────────────────────────────────────────────

    /// <summary>Lizenz, Urheber und KI-Kennzeichen des Grundrisses.</summary>
    [HttpPut("{id}/areas/{areaId}/background/rights")]
    public async Task<IActionResult> SetAreaBackgroundRights(Guid id, Guid areaId, [FromBody] FileRightsRequest req, CancellationToken ct)
    {
        var area = await db.LocationAreas.FirstOrDefaultAsync(a => a.Id == areaId && a.LocationId == id, ct);
        if (area == null || area.BackgroundImageUrl == null) return NotFound();
        if (LocationFileRights.Normalize(req, out var license, out var author) is { } error) return BadRequest(new { error });
        area.FloorPlanLicense = license;
        area.FloorPlanAuthor = author;
        area.FloorPlanAiGenerated = req.AiGenerated;
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return Ok(new { area.FloorPlanLicense, area.FloorPlanAuthor, area.FloorPlanAiGenerated,
            shareable = LocationFileRights.Shareable(area.FloorPlanLicense, area.FloorPlanAuthor, area.FloorPlanAiGenerated) });
    }

    [HttpPost("{id}/areas/{areaId}/rooms")]
    public async Task<IActionResult> CreateRoom(Guid id, Guid areaId, [FromBody] LocationRoomRequest req, CancellationToken ct)
    {
        if (!await db.LocationAreas.AnyAsync(a => a.Id == areaId && a.LocationId == id, ct)) return NotFound();
        var maxOrder = await db.LocationRooms.Where(r => r.LocationAreaId == areaId).MaxAsync(r => (int?)r.SortOrder, ct) ?? -1;
        var room = new LocationRoom { Id = Guid.NewGuid(), LocationAreaId = areaId, Name = req.Name.Trim(), Capacity = Math.Max(1, req.Capacity), Notes = req.Notes?.Trim(), SortOrder = maxOrder + 1 };
        db.LocationRooms.Add(room);
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return StatusCode(StatusCodes.Status201Created, new { room.Id, room.Name, room.Capacity, room.Notes, room.SortOrder });
    }

    [HttpPut("{id}/areas/{areaId}/rooms/{roomId}")]
    public async Task<IActionResult> UpdateRoom(Guid id, Guid areaId, Guid roomId, [FromBody] LocationRoomRequest req, CancellationToken ct)
    {
        var room = await db.LocationRooms.FirstOrDefaultAsync(r => r.Id == roomId && r.LocationAreaId == areaId, ct);
        if (room == null) return NotFound();
        room.Name = req.Name.Trim();
        room.Capacity = Math.Max(1, req.Capacity);
        room.Notes = req.Notes?.Trim();
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return NoContent();
    }

    [HttpDelete("{id}/areas/{areaId}/rooms/{roomId}")]
    public async Task<IActionResult> DeleteRoom(Guid id, Guid areaId, Guid roomId, CancellationToken ct)
    {
        var room = await db.LocationRooms.FirstOrDefaultAsync(r => r.Id == roomId && r.LocationAreaId == areaId, ct);
        if (room == null) return NotFound();
        db.LocationRooms.Remove(room);
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return NoContent();
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var locations = await db.Locations
            .Include(l => l.Links.OrderBy(lk => lk.SortOrder))
            .Include(l => l.Documents)
            .OrderBy(l => l.Name)
            .ToListAsync(ct);

        return Ok(locations);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var location = await db.Locations
            .Include(l => l.Links.OrderBy(lk => lk.SortOrder))
            .Include(l => l.Documents)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

        return location == null ? NotFound() : Ok(location);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] LocationRequest request, CancellationToken ct)
    {
        if (Coordinates(request, out var lat, out var lng) is { } coordError) return BadRequest(new { error = coordError });
        var w3w = What3Words.Normalize(request.What3Words, out var w3wError);
        if (w3wError != null) return BadRequest(new { error = w3wError });
        var location = new Location
        {
            Id = Guid.NewGuid(),
            Name = request.Name,
            Address = request.Address,
            Description = request.Description,
            Types = request.Types,
            MaxCapacity = request.MaxCapacity,
            GoogleMapsUrl = request.GoogleMapsUrl,
            Latitude = lat,
            Longitude = lng,
            What3Words = w3w,
            // Beim Anlegen gefragt: "Push to Larp-Locations?" (ohne Angabe wie bisher: pushen)
            HubPushDisabled = request.PushToHubs == false,
            CreatedByUserId = CurrentUserId,
        };

        db.Locations.Add(location);
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(location.Id, ct);
        return CreatedAtAction(nameof(GetById), new { id = location.Id }, new { location.Id });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] LocationRequest request, CancellationToken ct)
    {
        var location = await db.Locations.FindAsync([id], ct);
        if (location == null) return NotFound();
        if (Coordinates(request, out var lat, out var lng) is { } coordError) return BadRequest(new { error = coordError });
        var w3w = What3Words.Normalize(request.What3Words, out var w3wError);
        if (w3wError != null) return BadRequest(new { error = w3wError });

        location.Latitude = lat;
        location.Longitude = lng;
        location.What3Words = w3w;
        location.Name = request.Name;
        location.Address = request.Address;
        location.Description = request.Description;
        location.Types = request.Types;
        location.MaxCapacity = request.MaxCapacity;
        location.GoogleMapsUrl = request.GoogleMapsUrl;

        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return NoContent();
    }

    /// <summary>Wer die Location angelegt (oder gezogen) hat: Name für alle mit Location-Rechten, die Anmeldeadresse nur für
    /// Admins. known=false bei Locations von vor der Autorenangabe, deleted=true, wenn das Konto nicht mehr existiert.</summary>
    [HttpGet("{id}/author")]
    public async Task<IActionResult> Author(Guid id, CancellationToken ct)
    {
        var location = await db.Locations.Where(l => l.Id == id).Select(l => new { l.CreatedByUserId }).FirstOrDefaultAsync(ct);
        if (location == null) return NotFound();
        if (location.CreatedByUserId == null) return Ok(new LocationAuthor(false, false, null, null));
        var user = await db.Users.Where(u => u.Id == location.CreatedByUserId)
            .Select(u => new { u.FirstName, u.LastName, u.Email }).FirstOrDefaultAsync(ct);
        if (user == null) return Ok(new LocationAuthor(true, true, null, null));
        var name = $"{user.FirstName} {user.LastName}".Trim();
        var isAdmin = User.IsInRole("Admin");
        return Ok(new LocationAuthor(true, false, name.Length > 0 ? name : isAdmin ? user.Email : null, isAdmin ? user.Email : null));
    }

    /// <summary>Location auf inaktiv bzw. wieder aktiv setzen (nur lokal, ändert nichts an den Hubs). Nur wer sie angelegt hat
    /// oder ein Admin.</summary>
    [HttpPut("{id}/inactive")]
    public async Task<IActionResult> SetInactive(Guid id, [FromBody] LocationInactiveRequest request, CancellationToken ct)
    {
        var location = await db.Locations.FindAsync([id], ct);
        if (location == null) return NotFound();
        if (!User.IsInRole("Admin") && (location.CreatedByUserId == null || location.CreatedByUserId != CurrentUserId))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("locations.inactive.forbidden") });
        location.Inactive = request.Inactive;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Veranstaltungen dieser Location, in deren Spielerverteilung der Hinweis auf Neuerungen ausgeblendet ist.</summary>
    [HttpGet("{id:guid}/hidden-news")]
    public async Task<IActionResult> HiddenNews(Guid id, CancellationToken ct) =>
        Ok(await db.Events.AsNoTracking()
            .Where(e => e.LocationId == id && e.LocationNewsHiddenAt != null)
            .OrderBy(e => e.StartDate)
            .Select(e => new { e.Id, Name = e.Title, e.Slug, HiddenAt = e.LocationNewsHiddenAt })
            .ToListAsync(ct));

    /// <summary>Blendet den Hinweis in der Spielerverteilung dieser Veranstaltung wieder ein.</summary>
    [HttpDelete("{id:guid}/hidden-news/{eventId:guid}")]
    public async Task<IActionResult> ShowNews(Guid id, Guid eventId, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Id == eventId && e.LocationId == id, ct);
        if (ev == null) return NotFound();
        ev.LocationNewsHiddenAt = null;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Ist die Umrechnung über die what3words-API eingerichtet (What3Words:ApiKey)? Sonst nur Handeingabe.</summary>
    [HttpGet("what3words")]
    public IActionResult What3WordsInfo([FromServices] What3WordsClient w3w) => Ok(new { enabled = w3w.Enabled });

    /// <summary>Umrechnen: mit lat/lng → drei Wörter, mit words → Koordinaten. Nur mit API-Schlüssel.</summary>
    [HttpGet("what3words/convert")]
    public async Task<IActionResult> What3WordsConvert([FromServices] What3WordsClient w3w, [FromQuery] double? lat, [FromQuery] double? lng,
        [FromQuery] string? words, CancellationToken ct)
    {
        if (!w3w.Enabled) return NotFound(new { error = L.T("locations.what3words.notConfigured") });
        if (!string.IsNullOrWhiteSpace(words))
        {
            var w = What3Words.Normalize(words, out var error);
            if (w == null) return BadRequest(new { error });
            var (coords, convError) = await w3w.ToCoordinatesAsync(w, ct);
            return coords is { } c ? Ok(new { words = w, lat = c.Lat, lng = c.Lng }) : BadRequest(new { error = convError });
        }
        if (!LocationGeo.Valid(lat, lng)) return BadRequest(new { error = L.T("locations.what3words.coordinatesOrWordsRequired") });
        var (found, err) = await w3w.FromCoordinatesAsync(lat!.Value, lng!.Value, ct);
        return found != null ? Ok(new { words = found, lat, lng }) : BadRequest(new { error = err });
    }

    /// <summary>Koordinaten aus der Anfrage; ohne Angabe aus dem Google-Maps-Link. Fehlertext oder null.</summary>
    private static string? Coordinates(LocationRequest r, out double? lat, out double? lng)
    {
        lat = lng = null;
        if (r.Latitude == null && r.Longitude == null)
        {
            if (LocationGeo.FromMapsUrl(r.GoogleMapsUrl) is { } p) (lat, lng) = (p.Lat, p.Lng);
            return null;
        }
        if (!LocationGeo.Valid(r.Latitude, r.Longitude)) return L.T("locations.coordinates.invalid");
        (lat, lng) = (Math.Round(r.Latitude!.Value, 7), Math.Round(r.Longitude!.Value, 7));
        return null;
    }

    /// <summary>Was am Löschen dieser Location hängt, für die Rückfrage: Veranstaltungen, die sie verwenden, Berichte der Orga
    /// (werden mitgelöscht) und Hubs, bei denen sie liegt (der Eintrag bleibt dort und geht an den Hub über).</summary>
    [HttpGet("{id:guid}/delete-info")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteInfo(Guid id, CancellationToken ct)
    {
        if (!await db.Locations.AnyAsync(l => l.Id == id, ct)) return NotFound();
        var events = await db.Events.AsNoTracking().Where(e => e.LocationId == id).OrderBy(e => e.StartDate).Select(e => new { e.Id, Name = e.Title }).ToListAsync(ct);
        var reports = await db.LocationReports.CountAsync(r => r.LocationId == id, ct);
        var hubs = await db.LocationHubLinks.AsNoTracking().Where(l => l.LocationId == id && !l.Withdraw && (l.HubRecordId != null || l.PushedAt != null))
            .Select(l => l.Hub.Name).ToListAsync(ct);
        return Ok(new { events, reports, hubs });
    }

    /// <summary>
    /// Löscht die Location samt Berichten der Orga. Wird sie von Veranstaltungen verwendet, nur mit force=true (nach der Rückfrage):
    /// Die Veranstaltungen bleiben und stehen danach ohne Location da; ihre eigenen Areale und Verteilungen sind Kopien und bleiben.
    /// Liegt die Location bei einem Hub, bleibt der Eintrag dort und geht in den Besitz des Hubs über.
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] bool force = false, CancellationToken ct = default)
    {
        var location = await db.Locations.FindAsync([id], ct);
        if (location == null) return NotFound();

        var events = await db.Events.Where(e => e.LocationId == id).ToListAsync(ct);
        if (events.Count > 0 && !force)
            return Conflict(new
            {
                error = L.Plural("locations.delete.usedByEvents", events.Count, ("event", events[0].Title)),
                needsConfirm = true,
                events = events.Select(e => new { e.Id, Name = e.Title }),
            });
        foreach (var e in events) e.LocationId = null;
        // Berichte der Orga gehören zur Location und gehen mit (ihre Optionen hängen per Fremdschlüssel daran)
        db.LocationReports.RemoveRange(await db.LocationReports.Where(r => r.LocationId == id).ToListAsync(ct));

        db.Locations.Remove(location);
        await db.SaveChangesAsync(ct);
        // Bei den Hubs nicht löschen, sondern übergeben: Der Eintrag bleibt dort und gehört danach dem Hub
        // (die Verknüpfungen hängen nicht an der Location und bleiben bis dahin stehen)
        await hubSync.MarkWithdrawAsync(id, ct, release: true);
        return NoContent();
    }

    [HttpPost("{id}/links")]
    public async Task<IActionResult> AddLink(Guid id, [FromBody] LinkRequest request, CancellationToken ct)
    {
        if (!await db.Locations.AnyAsync(l => l.Id == id, ct)) return NotFound();

        var link = new LocationLink
        {
            Id = Guid.NewGuid(),
            LocationId = id,
            Name = request.Name,
            Url = request.Url,
            Notes = request.Notes,
            SortOrder = request.SortOrder
        };

        db.LocationLinks.Add(link);
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return StatusCode(StatusCodes.Status201Created, new { link.Id });
    }

    [HttpPost("{id}/documents")]
    public async Task<IActionResult> UploadDocument(Guid id, IFormFile file, CancellationToken ct)
    {
        if (!await db.Locations.AnyAsync(l => l.Id == id, ct)) return NotFound();
        if (!LocationDocumentRules.IsAllowed(file.FileName))
            return BadRequest(new { error = L.T("locations.document.typeNotAllowed") });

        var uploadDir = Path.Combine(env.ContentRootPath, "uploads", "locations", id.ToString());
        Directory.CreateDirectory(uploadDir);

        var storedName = $"{Guid.NewGuid()}{Path.GetExtension(file.FileName)}";
        var storedPath = Path.Combine(uploadDir, storedName);

        await using (var stream = System.IO.File.Create(storedPath))
            await file.CopyToAsync(stream, ct);

        var doc = new LocationDocument
        {
            Id = Guid.NewGuid(),
            LocationId = id,
            FileName = file.FileName,
            StoredPath = storedPath,
            ContentType = LocationDocumentRules.ContentType(file.FileName),
            FileSizeBytes = file.Length,
            UploadedByUserId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!)
        };

        db.LocationDocuments.Add(doc);
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return StatusCode(StatusCodes.Status201Created, new { doc.Id, doc.FileName });
    }

    /// <summary>Lizenz, Urheber und KI-Kennzeichen eines Dokuments (Voraussetzung für die Weitergabe an Location-Hubs).</summary>
    [HttpPut("{id}/documents/{docId}/rights")]
    public async Task<IActionResult> SetDocumentRights(Guid id, Guid docId, [FromBody] FileRightsRequest req, CancellationToken ct)
    {
        var doc = await db.LocationDocuments.FirstOrDefaultAsync(d => d.Id == docId && d.LocationId == id, ct);
        if (doc == null) return NotFound();
        if (LocationFileRights.Normalize(req, out var license, out var author) is { } error) return BadRequest(new { error });
        doc.License = license;
        doc.Author = author;
        doc.AiGenerated = req.AiGenerated;
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);
        return Ok(new { doc.License, doc.Author, doc.AiGenerated, shareable = LocationFileRights.Shareable(doc.License, doc.Author, doc.AiGenerated) });
    }

    [HttpGet("{id}/documents/{docId}/download")]
    public async Task<IActionResult> DownloadDocument(Guid id, Guid docId, CancellationToken ct)
    {
        var doc = await db.LocationDocuments
            .FirstOrDefaultAsync(d => d.Id == docId && d.LocationId == id, ct);

        if (doc == null || !System.IO.File.Exists(doc.StoredPath))
            return NotFound();

        var bytes = await System.IO.File.ReadAllBytesAsync(doc.StoredPath, ct);
        // Auch für Dateien von vor der Typ-Regel: immer als Download, Inhaltstyp aus der Endung
        return File(bytes, LocationDocumentRules.ContentType(doc.FileName), doc.FileName);
    }

    [HttpDelete("{id}/documents/{docId}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteDocument(Guid id, Guid docId, CancellationToken ct)
    {
        var doc = await db.LocationDocuments
            .FirstOrDefaultAsync(d => d.Id == docId && d.LocationId == id, ct);
        if (doc == null) return NotFound();

        db.LocationDocuments.Remove(doc);
        await db.SaveChangesAsync(ct);
        await hubSync.MarkChangedAsync(id, ct);

        // Erst nach dem Speichern: Bleibt die Datei liegen, ist sie nur noch verwaist und nirgends mehr erreichbar
        try { System.IO.File.Delete(doc.StoredPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return NoContent();
    }
}

public record LocationRequest(string Name, string? Address, string? Description, LocationType Types = LocationType.None, int? MaxCapacity = null, string? GoogleMapsUrl = null,
    double? Latitude = null, double? Longitude = null, bool? PushToHubs = null, string? What3Words = null);
public record LinkRequest(string Name, string Url, string? Notes, int SortOrder);
public record LocationInactiveRequest(bool Inactive);
public record LocationAuthor(bool Known, bool Deleted, string? Name, string? Email);
public record AreaRequest(string Name, int? SortOrder);
public record LocationRoomRequest(string Name, int Capacity, string? Notes);
