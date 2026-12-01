using LarpArt.Api.Authorization;
using LarpArt.Infrastructure.Services;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

// Rollen-Ansicht des Orga-Bereichs: Charaktere einer Rollengruppe (Themenbereich der Art
// "roles") mit Porträt und Darsteller-Kontakt sowie Verstrickungen zwischen Charakteren — auch
// über Rollengruppen hinweg. Zugang wie der übrige Orga-Bereich (Policy "Orga").
[ApiController]
[Route("api/orga")]
[Authorize(Policy = "Orga")]
[RequireFeature(FeatureFlagService.OrgaAreaKey)]
public class OrgaRolesController(AppDbContext db, IConfiguration config, IWebHostEnvironment env) : ControllerBase
{
    private static readonly HashSet<string> CharacterTypes = ["pc", "npc"];
    private static readonly HashSet<string> RelationKinds = ["ally", "enemy", "family", "love", "business", "other"];
    private static readonly HashSet<string> PortraitExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];
    private const long MaxPortraitSize = 15_000_000;

    private string StorageDir => Path.Combine(
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads"), "_orga");

    private Task<bool> IsRolesAreaAsync(Guid areaId, CancellationToken ct) =>
        db.OrgaAreas.AnyAsync(a => a.Id == areaId && a.Kind == "roles", ct);

    // Charaktere des Bereichs, alle Verstrickungen, an denen sie beteiligt sind, und die
    // beteiligten Charaktere anderer Rollengruppen (für Anzeige/Netz).
    [HttpGet("roles/{areaId:guid}")]
    public async Task<IActionResult> Get(Guid areaId, CancellationToken ct)
    {
        if (!await IsRolesAreaAsync(areaId, ct)) return NotFound();
        var characters = await db.OrgaCharacters.AsNoTracking()
            .Where(c => c.AreaId == areaId)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new
            {
                c.Id, c.Name, c.Role, c.CharacterType, c.SummaryHtml, HasPortrait = c.PortraitStoredName != null,
                c.PlayerName, c.PlayerEmail, c.PlayerPhone, c.PlayerNotes, c.RegistrationId, c.SortOrder, c.UpdatedAt,
            })
            .ToListAsync(ct);
        var ids = characters.Select(c => c.Id).ToList();
        var relations = await db.OrgaRelations.AsNoTracking()
            .Where(r => ids.Contains(r.FromCharacterId) || ids.Contains(r.ToCharacterId))
            .Select(r => new { r.Id, FromId = r.FromCharacterId, ToId = r.ToCharacterId, r.Label, r.Kind, r.Mutual, r.Notes })
            .ToListAsync(ct);
        var externalIds = relations.SelectMany(r => new[] { r.FromId, r.ToId }).Where(id => !ids.Contains(id)).Distinct().ToList();
        var external = await db.OrgaCharacters.AsNoTracking()
            .Where(c => externalIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name, c.Role, c.CharacterType, c.AreaId, AreaTitle = c.Area.Title, HasPortrait = c.PortraitStoredName != null })
            .ToListAsync(ct);
        return Ok(new { Characters = characters, Relations = relations, ExternalCharacters = external });
    }

    // Suche über alle Rollengruppen (für die Auswahl des Gegenübers einer Verstrickung).
    [HttpGet("characters")]
    public async Task<IActionResult> Search([FromQuery] string? q, CancellationToken ct)
    {
        var query = db.OrgaCharacters.AsNoTracking().Where(c => c.Area.Kind == "roles");
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(c => c.Name.ToLower().Contains(term) || (c.Role != null && c.Role.ToLower().Contains(term)) || c.Area.Title.ToLower().Contains(term));
        }
        return Ok(await query.OrderBy(c => c.Area.Title).ThenBy(c => c.Name).Take(50)
            .Select(c => new { c.Id, c.Name, c.Role, c.AreaId, AreaTitle = c.Area.Title }).ToListAsync(ct));
    }

    // Anmeldungen der dem Bereich zugeordneten Veranstaltungen (zum Verknüpfen des Darstellers).
    // Bewusst nur Name, E-Mail und Charaktername — keine weiteren Anmeldedaten.
    [HttpGet("roles/{areaId:guid}/registrations")]
    public async Task<IActionResult> Registrations(Guid areaId, [FromQuery] string? q, CancellationToken ct)
    {
        if (!await IsRolesAreaAsync(areaId, ct)) return NotFound();
        var eventIds = await db.OrgaAreaEvents.Where(x => x.AreaId == areaId).Select(x => x.EventId).ToListAsync(ct);
        if (eventIds.Count == 0) return Ok(Array.Empty<object>());
        var query = db.Registrations.AsNoTracking().Where(r => eventIds.Contains(r.EventId) && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred");
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(r => (r.FirstName + " " + r.LastName).ToLower().Contains(term) || r.Email.Contains(term)
                || (r.CharacterName != null && r.CharacterName.ToLower().Contains(term)));
        }
        return Ok(await query.OrderBy(r => r.LastName).ThenBy(r => r.FirstName).Take(30)
            .Select(r => new { r.Id, Name = r.FirstName + " " + r.LastName, r.Email, r.CharacterName, EventTitle = r.Event.Title })
            .ToListAsync(ct));
    }

    // ── Charaktere ───────────────────────────────────────────────────────────

    [HttpPost("roles/{areaId:guid}/characters")]
    public async Task<IActionResult> Create(Guid areaId, [FromBody] OrgaCharacterRequest request, CancellationToken ct)
    {
        if (!await IsRolesAreaAsync(areaId, ct)) return NotFound();
        var c = new OrgaCharacter { Id = Guid.NewGuid(), AreaId = areaId };
        var error = await ApplyAsync(c, request, areaId, ct);
        if (error != null) return BadRequest(new { error });
        c.SortOrder = (await db.OrgaCharacters.Where(x => x.AreaId == areaId).MaxAsync(x => (int?)x.SortOrder, ct) ?? -1) + 1;
        db.OrgaCharacters.Add(c);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { c.Id });
    }

    [HttpPut("characters/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] OrgaCharacterRequest request, CancellationToken ct)
    {
        var c = await db.OrgaCharacters.FindAsync([id], ct);
        if (c == null) return NotFound();
        var error = await ApplyAsync(c, request, c.AreaId, ct);
        if (error != null) return BadRequest(new { error });
        if (request.SortOrder.HasValue) c.SortOrder = request.SortOrder.Value;
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("characters/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var c = await db.OrgaCharacters.FindAsync([id], ct);
        if (c == null) return NotFound();
        db.OrgaCharacters.Remove(c);
        await db.SaveChangesAsync(ct);
        if (c.PortraitStoredName != null) TryDeleteFile(c.PortraitStoredName);
        return NoContent();
    }

    [HttpPost("characters/{id:guid}/portrait")]
    [RequestSizeLimit(MaxPortraitSize + 1_000_000)]
    public async Task<IActionResult> UploadPortrait(Guid id, IFormFile? file, CancellationToken ct)
    {
        var c = await db.OrgaCharacters.FindAsync([id], ct);
        if (c == null) return NotFound();
        if (file == null || file.Length == 0) return BadRequest(new { error = "Keine Datei übergeben." });
        if (file.Length > MaxPortraitSize) return BadRequest(new { error = "Das Bild ist größer als 15 MB." });
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!PortraitExtensions.Contains(ext)) return BadRequest(new { error = "Bitte ein Bild (JPG, PNG, WebP, GIF) hochladen." });

        Directory.CreateDirectory(StorageDir);
        var storedName = $"{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(StorageDir, storedName)))
            await file.CopyToAsync(stream, ct);
        var old = c.PortraitStoredName;
        c.PortraitStoredName = storedName;
        c.PortraitContentType = new FileExtensionContentTypeProvider().TryGetContentType(file.FileName, out var t) ? t : "image/jpeg";
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (old != null) TryDeleteFile(old);
        return NoContent();
    }

    [HttpDelete("characters/{id:guid}/portrait")]
    public async Task<IActionResult> DeletePortrait(Guid id, CancellationToken ct)
    {
        var c = await db.OrgaCharacters.FindAsync([id], ct);
        if (c == null) return NotFound();
        var old = c.PortraitStoredName;
        c.PortraitStoredName = c.PortraitContentType = null;
        await db.SaveChangesAsync(ct);
        if (old != null) TryDeleteFile(old);
        return NoContent();
    }

    [HttpGet("characters/{id:guid}/portrait")]
    public async Task<IActionResult> GetPortrait(Guid id, CancellationToken ct)
    {
        var c = await db.OrgaCharacters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c?.PortraitStoredName == null) return NotFound();
        var path = Path.Combine(StorageDir, c.PortraitStoredName);
        if (!System.IO.File.Exists(path)) return NotFound();
        return PhysicalFile(path, c.PortraitContentType ?? "image/jpeg");
    }

    // ── Verstrickungen ───────────────────────────────────────────────────────

    [HttpPost("relations")]
    public async Task<IActionResult> CreateRelation([FromBody] OrgaRelationRequest request, CancellationToken ct)
    {
        var r = new OrgaRelation { Id = Guid.NewGuid() };
        var error = await ApplyRelationAsync(r, request, ct);
        if (error != null) return BadRequest(new { error });
        db.OrgaRelations.Add(r);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { r.Id });
    }

    [HttpPut("relations/{id:guid}")]
    public async Task<IActionResult> UpdateRelation(Guid id, [FromBody] OrgaRelationRequest request, CancellationToken ct)
    {
        var r = await db.OrgaRelations.FindAsync([id], ct);
        if (r == null) return NotFound();
        var error = await ApplyRelationAsync(r, request, ct);
        if (error != null) return BadRequest(new { error });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("relations/{id:guid}")]
    public async Task<IActionResult> DeleteRelation(Guid id, CancellationToken ct)
    {
        var r = await db.OrgaRelations.FindAsync([id], ct);
        if (r == null) return NotFound();
        db.OrgaRelations.Remove(r);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Hilfen ───────────────────────────────────────────────────────────────

    private async Task<string?> ApplyAsync(OrgaCharacter c, OrgaCharacterRequest r, Guid areaId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return "Name ist ein Pflichtfeld.";
        if (!CharacterTypes.Contains(r.CharacterType)) return "Typ muss SC oder NSC sein.";
        if (r.SummaryHtml?.Length > 1_000_000) return "Die Beschreibung ist zu lang.";
        if (r.RegistrationId.HasValue)
        {
            // Nur Anmeldungen der dem Bereich zugeordneten Veranstaltungen
            var eventIds = await db.OrgaAreaEvents.Where(x => x.AreaId == areaId).Select(x => x.EventId).ToListAsync(ct);
            if (!await db.Registrations.AnyAsync(x => x.Id == r.RegistrationId && eventIds.Contains(x.EventId), ct))
                return "Die Anmeldung gehört zu keiner Veranstaltung dieses Bereichs.";
        }
        c.Name = r.Name.Trim();
        c.Role = Clean(r.Role);
        c.CharacterType = r.CharacterType;
        c.SummaryHtml = ContentSanitizer.SanitizeHtml(r.SummaryHtml);
        c.PlayerName = Clean(r.PlayerName);
        c.PlayerEmail = Clean(r.PlayerEmail);
        c.PlayerPhone = Clean(r.PlayerPhone);
        c.PlayerNotes = Clean(r.PlayerNotes);
        c.RegistrationId = r.RegistrationId;
        return null;
    }

    private async Task<string?> ApplyRelationAsync(OrgaRelation r, OrgaRelationRequest req, CancellationToken ct)
    {
        if (req.FromCharacterId == req.ToCharacterId) return "Eine Verstrickung braucht zwei verschiedene Charaktere.";
        if (!RelationKinds.Contains(req.Kind)) return "Unbekannte Art der Verstrickung.";
        if (string.IsNullOrWhiteSpace(req.Label)) return "Bitte die Verstrickung beschreiben (z.B. \"Bruder von\").";
        var found = await db.OrgaCharacters.CountAsync(c => c.Id == req.FromCharacterId || c.Id == req.ToCharacterId, ct);
        if (found != 2) return "Charakter nicht gefunden.";
        r.FromCharacterId = req.FromCharacterId;
        r.ToCharacterId = req.ToCharacterId;
        r.Label = req.Label.Trim();
        r.Kind = req.Kind;
        r.Mutual = req.Mutual;
        r.Notes = Clean(req.Notes);
        return null;
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private void TryDeleteFile(string storedName)
    {
        try { System.IO.File.Delete(Path.Combine(StorageDir, Path.GetFileName(storedName))); } catch { }
    }
}

public record OrgaCharacterRequest(string Name, string? Role, string CharacterType, string? SummaryHtml,
    string? PlayerName, string? PlayerEmail, string? PlayerPhone, string? PlayerNotes, Guid? RegistrationId, int? SortOrder = null);

public record OrgaRelationRequest(Guid FromCharacterId, Guid ToCharacterId, string Label, string Kind, bool Mutual, string? Notes);
