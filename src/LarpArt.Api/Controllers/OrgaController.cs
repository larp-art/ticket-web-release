using LarpArt.Api.Authorization;
using LarpArt.Infrastructure.Services;
using System.Security.Claims;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

// Orga-Bereich (/orga): Themenbereiche mit Items (Links, Google-Drive-Dokumente, Webseiten,
// Planer-Boards, Dateien, Bilder, Textdokumente). Zugang über das Modul-Recht "Orga-Bereich"
// (Rollen-Matrix, Policy "Orga"); wer Zugang hat, darf alle Themenbereiche sehen und bearbeiten.
// Themenbereiche löschen nur Admin oder wer sie angelegt hat.
[ApiController]
[Route("api/orga")]
[Authorize(Policy = "Orga")]
[RequireFeature(FeatureFlagService.OrgaAreaKey)]
public class OrgaController(AppDbContext db, IConfiguration config, IWebHostEnvironment env,
    IPermissionService permissions, OrgaFinanceService finance) : ControllerBase
{
    private static readonly HashSet<string> AreaKinds = ["generic", "plot", "roles", "finance"];
    private static readonly HashSet<string> LinkTypes = ["link", "gdrive", "website"];
    private static readonly HashSet<string> ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];
    // Wie die Download-Mediathek: keine ausführbaren Dateien, kein HTML/SVG.
    private static readonly HashSet<string> AllowedExtensions =
    [
        ".pdf", ".doc", ".docx", ".odt", ".rtf", ".txt", ".md",
        ".xls", ".xlsx", ".ods", ".csv",
        ".ppt", ".pptx", ".odp",
        ".jpg", ".jpeg", ".png", ".webp", ".gif",
        ".mp3", ".ogg", ".m4a",
        ".zip", ".epub",
    ];
    private const long MaxFileSize = 50_000_000;
    private const int RecentPerWidget = 8;

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // Finanz-Themenbereiche (samt ihrer Dokumente) nur mit dem Recht "Orga-Finanzen".
    private bool? _canFinance;
    private async Task<bool> CanFinanceAsync(CancellationToken ct) =>
        _canFinance ??= await permissions.HasModuleAsync(User, ModulePermission.OrgaFinance, ct);
    private async Task<bool> CanSeeKindAsync(string kind, CancellationToken ct) => kind != "finance" || await CanFinanceAsync(ct);
    private async Task<bool> CanSeeAreaAsync(Guid areaId, CancellationToken ct)
    {
        var kind = await db.OrgaAreas.Where(a => a.Id == areaId).Select(a => a.Kind).FirstOrDefaultAsync(ct);
        return kind != null && await CanSeeKindAsync(kind, ct);
    }

    // Interne Ablage im Upload-Volume — wird nicht über /uploads ausgeliefert, nur über GetFile.
    private string StorageDir => Path.Combine(
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads"), "_orga");

    // ── Veranstaltungen (für Zuordnung/Filter) ───────────────────────────────

    [HttpGet("events")]
    public async Task<IActionResult> Events(CancellationToken ct) =>
        Ok(await db.Events.OrderByDescending(e => e.StartDate)
            .Select(e => new { e.Id, e.Title, e.StartDate }).ToListAsync(ct));

    // ── Dashboard ────────────────────────────────────────────────────────────

    // Alle Themenbereiche (optional gefiltert nach Veranstaltung; veranstaltungsübergreifende
    // Bereiche ohne Zuordnung bleiben immer sichtbar) mit den pro Person zuletzt benutzten Items.
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard([FromQuery] Guid? eventId, CancellationToken ct)
    {
        var areasQuery = db.OrgaAreas.AsNoTracking().Include(a => a.Events).AsQueryable();
        if (eventId.HasValue)
            areasQuery = areasQuery.Where(a => !a.Events.Any() || a.Events.Any(e => e.EventId == eventId.Value));
        if (!await CanFinanceAsync(ct))
            areasQuery = areasQuery.Where(a => a.Kind != "finance");
        var areas = await areasQuery.OrderBy(a => a.SortOrder).ThenBy(a => a.Title).ToListAsync(ct);

        // Finanz-Widgets: Kennzahlen + letzte Buchungen statt Items
        var financeWidgets = new Dictionary<Guid, object>();
        foreach (var fa in areas.Where(a => a.Kind == "finance"))
        {
            var sum = await finance.GetSummaryAsync(fa.Id, ct);
            var recentEntries = await db.OrgaFinanceEntries.AsNoTracking()
                .Where(e => e.AreaId == fa.Id)
                .OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt).Take(RecentPerWidget)
                .Select(e => new { e.Id, e.Kind, e.Date, e.Amount, e.Description })
                .ToListAsync(ct);
            financeWidgets[fa.Id] = new { sum.Totals, RecentEntries = recentEntries };
        }

        var areaIds = areas.Select(a => a.Id).ToList();
        var items = await db.OrgaItems.AsNoTracking()
            .Where(i => areaIds.Contains(i.AreaId))
            .Select(i => new ItemRow(i.Id, i.AreaId, i.Type, i.Title, i.Url, i.PlannerBoardId, i.FileName, i.ContentType, i.UpdatedAt))
            .ToListAsync(ct);
        var usage = await UsageForUserAsync(items.Select(i => i.Id), ct);

        var result = areas.Select(a =>
        {
            var areaItems = items.Where(i => i.AreaId == a.Id).ToList();
            var recent = areaItems
                .OrderByDescending(i => usage.TryGetValue(i.Id, out var u) ? u : DateTime.MinValue)
                .ThenByDescending(i => i.UpdatedAt)
                .Take(RecentPerWidget)
                .Select(i => ToSummary(i, usage));
            return new
            {
                a.Id, a.Kind, a.Title, a.Description, a.Color, a.SortOrder,
                EventIds = a.Events.Select(e => e.EventId),
                ItemCount = areaItems.Count,
                RecentItems = recent,
                Finance = financeWidgets.GetValueOrDefault(a.Id),
            };
        });
        return Ok(result);
    }

    [HttpGet("prefs")]
    public async Task<IActionResult> GetPrefs(CancellationToken ct)
    {
        var prefs = await db.OrgaUserPrefs.FindAsync([UserId], ct);
        return Content(prefs?.PrefsJson ?? "{}", "application/json");
    }

    [HttpPut("prefs")]
    public async Task<IActionResult> SavePrefs([FromBody] System.Text.Json.JsonElement body, CancellationToken ct)
    {
        var json = body.GetRawText();
        if (json.Length > 50_000) return BadRequest(new { error = "Einstellungen zu groß." });
        var prefs = await db.OrgaUserPrefs.FindAsync([UserId], ct);
        if (prefs == null) db.OrgaUserPrefs.Add(new OrgaUserPrefs { UserId = UserId, PrefsJson = json });
        else { prefs.PrefsJson = json; prefs.UpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Themenbereiche ───────────────────────────────────────────────────────

    /// <summary>Reihenfolge der Themenbereiche auf dem Dashboard (gilt für alle). Übergeben werden die sichtbaren Bereiche in der
    /// neuen Reihenfolge; sie tauschen nur untereinander die Plätze, die sie bisher belegt haben — ausgeblendete Bereiche
    /// (Veranstaltungsfilter, Finanzbereiche ohne Recht) bleiben, wo sie sind.</summary>
    [HttpPut("areas/order")]
    public async Task<IActionResult> ReorderAreas([FromBody] OrgaAreaOrderRequest request, CancellationToken ct)
    {
        var all = await db.OrgaAreas.OrderBy(a => a.SortOrder).ThenBy(a => a.Title).ToListAsync(ct);
        var ids = request.Ids.Distinct().Where(id => all.Any(a => a.Id == id)).ToList();
        if (!await CanFinanceAsync(ct) && all.Any(a => ids.Contains(a.Id) && a.Kind == "finance")) return Forbid();

        var slots = all.Select((a, i) => (a, i)).Where(x => ids.Contains(x.a.Id)).Select(x => x.i).ToList();
        var result = all.ToArray();
        for (var k = 0; k < ids.Count; k++) result[slots[k]] = all.First(a => a.Id == ids[k]);
        for (var i = 0; i < result.Length; i++) result[i].SortOrder = i;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("areas/{id:guid}")]
    public async Task<IActionResult> GetArea(Guid id, CancellationToken ct)
    {
        var area = await db.OrgaAreas.AsNoTracking().Include(a => a.Events).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (area == null) return NotFound();
        if (!await CanSeeKindAsync(area.Kind, ct)) return Forbid();
        var items = await db.OrgaItems.AsNoTracking()
            .Where(i => i.AreaId == id)
            .OrderBy(i => i.SortOrder).ThenByDescending(i => i.UpdatedAt)
            .Select(i => new ItemRow(i.Id, i.AreaId, i.Type, i.Title, i.Url, i.PlannerBoardId, i.FileName, i.ContentType, i.UpdatedAt,
                i.Description, i.FileSizeBytes, i.SortOrder))
            .ToListAsync(ct);
        var usage = await UsageForUserAsync(items.Select(i => i.Id), ct);
        return Ok(new
        {
            area.Id, area.Kind, area.Title, area.Description, area.Color, area.SortOrder, area.CreatedAt, area.UpdatedAt,
            EventIds = area.Events.Select(e => e.EventId),
            CanDelete = CanDeleteArea(area),
            Items = items.Select(i => ToSummary(i, usage)),
        });
    }

    [HttpPost("areas")]
    public async Task<IActionResult> CreateArea([FromBody] OrgaAreaRequest request, CancellationToken ct)
    {
        if (!AreaKinds.Contains(request.Kind)) return BadRequest(new { error = "Unbekannte Art des Themenbereichs." });
        if (string.IsNullOrWhiteSpace(request.Title)) return BadRequest(new { error = "Titel ist ein Pflichtfeld." });
        if (!await CanSeeKindAsync(request.Kind, ct)) return Forbid();

        var maxOrder = await db.OrgaAreas.MaxAsync(a => (int?)a.SortOrder, ct) ?? -1;
        var area = new OrgaArea
        {
            Id = Guid.NewGuid(),
            Kind = request.Kind,
            Title = request.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Color = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color.Trim(),
            SortOrder = maxOrder + 1,
            CreatedByUserId = UserId,
        };
        await SetEventsAsync(area, request.EventIds, ct);
        db.OrgaAreas.Add(area);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { area.Id });
    }

    [HttpPut("areas/{id:guid}")]
    public async Task<IActionResult> UpdateArea(Guid id, [FromBody] OrgaAreaRequest request, CancellationToken ct)
    {
        var area = await db.OrgaAreas.Include(a => a.Events).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (area == null) return NotFound();
        if (!await CanSeeKindAsync(area.Kind, ct) || !await CanSeeKindAsync(request.Kind, ct)) return Forbid();
        if (!AreaKinds.Contains(request.Kind)) return BadRequest(new { error = "Unbekannte Art des Themenbereichs." });
        if (string.IsNullOrWhiteSpace(request.Title)) return BadRequest(new { error = "Titel ist ein Pflichtfeld." });

        area.Kind = request.Kind;
        area.Title = request.Title.Trim();
        area.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        area.Color = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color.Trim();
        if (request.SortOrder.HasValue) area.SortOrder = request.SortOrder.Value;
        area.UpdatedAt = DateTime.UtcNow;
        area.Events.Clear();
        await SetEventsAsync(area, request.EventIds, ct);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("areas/{id:guid}")]
    public async Task<IActionResult> DeleteArea(Guid id, CancellationToken ct)
    {
        var area = await db.OrgaAreas.Include(a => a.Items).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (area == null) return NotFound();
        if (!CanDeleteArea(area) || !await CanSeeKindAsync(area.Kind, ct)) return Forbid();
        // Belege der Finanzbuchungen mit aufräumen (Buchungen selbst löscht die Datenbank kaskadierend)
        var receipts = await db.OrgaFinanceEntries.Where(e => e.AreaId == id && e.ReceiptStoredName != null)
            .Select(e => e.ReceiptStoredName!).ToListAsync(ct);

        // Porträts der Charaktere (Charaktere und Verstrickungen löscht die Datenbank kaskadierend)
        var portraits = await db.OrgaCharacters.Where(c => c.AreaId == id && c.PortraitStoredName != null)
            .Select(c => c.PortraitStoredName!).ToListAsync(ct);
        var files = area.Items.Where(i => i.StoredName != null).Select(i => i.StoredName!).Concat(receipts).Concat(portraits).ToList();
        db.OrgaAreas.Remove(area);
        await db.SaveChangesAsync(ct);
        foreach (var f in files) TryDeleteFile(f);
        return NoContent();
    }

    // ── Items ────────────────────────────────────────────────────────────────

    [HttpPost("areas/{areaId:guid}/items")]
    public async Task<IActionResult> CreateItem(Guid areaId, [FromBody] OrgaItemRequest request, CancellationToken ct)
    {
        if (!await db.OrgaAreas.AnyAsync(a => a.Id == areaId, ct)) return NotFound();
        if (!await CanSeeAreaAsync(areaId, ct)) return Forbid();
        if (request.Type is not ("link" or "gdrive" or "website" or "planner" or "text" or "drawio"))
            return BadRequest(new { error = "Dateien und Bilder bitte über den Upload anlegen." });

        var item = new OrgaItem { Id = Guid.NewGuid(), AreaId = areaId, Type = request.Type, CreatedByUserId = UserId, UpdatedByUserId = UserId };
        var error = Apply(item, request);
        if (error != null) return BadRequest(new { error });
        item.SortOrder = await NextItemOrderAsync(areaId, ct);

        db.OrgaItems.Add(item);
        await TouchAreaAsync(areaId, ct);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { item.Id });
    }

    [HttpPost("areas/{areaId:guid}/items/upload")]
    [RequestSizeLimit(MaxFileSize + 1_000_000)]
    public async Task<IActionResult> UploadItem(Guid areaId, [FromForm] OrgaUploadRequest request, CancellationToken ct)
    {
        if (!await db.OrgaAreas.AnyAsync(a => a.Id == areaId, ct)) return NotFound();
        if (!await CanSeeAreaAsync(areaId, ct)) return Forbid();
        var file = request.File;
        if (file == null || file.Length == 0) return BadRequest(new { error = "Keine Datei übergeben." });
        if (file.Length > MaxFileSize) return BadRequest(new { error = "Die Datei ist größer als 50 MB." });
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext)) return BadRequest(new { error = $"Dateityp {ext} ist nicht erlaubt." });

        Directory.CreateDirectory(StorageDir);
        var storedName = $"{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(StorageDir, storedName)))
            await file.CopyToAsync(stream, ct);

        var fileName = Path.GetFileName(file.FileName);
        var item = new OrgaItem
        {
            Id = Guid.NewGuid(),
            AreaId = areaId,
            Type = ImageExtensions.Contains(ext) ? "image" : "file",
            Title = string.IsNullOrWhiteSpace(request.Title) ? Path.GetFileNameWithoutExtension(fileName) : request.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            FileName = fileName,
            StoredName = storedName,
            ContentType = new FileExtensionContentTypeProvider().TryGetContentType(fileName, out var t) ? t : "application/octet-stream",
            FileSizeBytes = file.Length,
            SortOrder = await NextItemOrderAsync(areaId, ct),
            CreatedByUserId = UserId,
            UpdatedByUserId = UserId,
        };
        db.OrgaItems.Add(item);
        await TouchAreaAsync(areaId, ct);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { item.Id });
    }

    [HttpGet("items/{id:guid}")]
    public async Task<IActionResult> GetItem(Guid id, CancellationToken ct)
    {
        var i = await db.OrgaItems.AsNoTracking().Include(x => x.Area).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i == null) return NotFound();
        if (!await CanSeeKindAsync(i.Area.Kind, ct)) return Forbid();
        return Ok(new
        {
            i.Id, i.AreaId, AreaTitle = i.Area.Title, AreaKind = i.Area.Kind, i.Type, i.Title, i.Description, i.Url,
            i.PlannerBoardId, i.FileName, i.ContentType, i.FileSizeBytes, i.TextHtml, i.DiagramXml, i.SortOrder, i.CreatedAt, i.UpdatedAt,
        });
    }

    [HttpPut("items/{id:guid}")]
    public async Task<IActionResult> UpdateItem(Guid id, [FromBody] OrgaItemRequest request, CancellationToken ct)
    {
        var item = await db.OrgaItems.FindAsync([id], ct);
        if (item == null) return NotFound();
        if (!await CanSeeAreaAsync(item.AreaId, ct)) return Forbid();
        var error = Apply(item, request with { Type = item.Type });
        if (error != null) return BadRequest(new { error });

        // Verschieben in einen anderen Themenbereich
        if (request.AreaId.HasValue && request.AreaId.Value != item.AreaId)
        {
            if (!await db.OrgaAreas.AnyAsync(a => a.Id == request.AreaId.Value, ct)) return BadRequest(new { error = "Ziel-Themenbereich nicht gefunden." });
            if (!await CanSeeAreaAsync(request.AreaId.Value, ct)) return Forbid();
            item.AreaId = request.AreaId.Value;
        }
        if (request.SortOrder.HasValue) item.SortOrder = request.SortOrder.Value;
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedByUserId = UserId;
        await TouchAreaAsync(item.AreaId, ct);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("items/{id:guid}")]
    public async Task<IActionResult> DeleteItem(Guid id, CancellationToken ct)
    {
        var item = await db.OrgaItems.FindAsync([id], ct);
        if (item == null) return NotFound();
        if (!await CanSeeAreaAsync(item.AreaId, ct)) return Forbid();
        db.OrgaItems.Remove(item);
        await db.SaveChangesAsync(ct);
        if (item.StoredName != null) TryDeleteFile(item.StoredName);
        return NoContent();
    }

    // draw.io: Diagramm-XML und PNG-Vorschau (Data-URL aus dem draw.io-Export "xmlpng") speichern.
    // PNG statt SVG als Vorschau, weil SVG Skripte enthalten kann.
    [HttpPut("items/{id:guid}/diagram")]
    [RequestSizeLimit(30_000_000)]
    public async Task<IActionResult> SaveDiagram(Guid id, [FromBody] OrgaDiagramRequest request, CancellationToken ct)
    {
        var item = await db.OrgaItems.FindAsync([id], ct);
        if (item == null) return NotFound();
        if (item.Type != "drawio") return BadRequest(new { error = "Kein draw.io-Eintrag." });
        if (!await CanSeeAreaAsync(item.AreaId, ct)) return Forbid();
        if (string.IsNullOrWhiteSpace(request.Xml) || request.Xml.Length > 10_000_000)
            return BadRequest(new { error = "Diagramm fehlt oder ist zu groß." });

        item.DiagramXml = request.Xml;
        string? oldPreview = null;
        const string pngPrefix = "data:image/png;base64,";
        if (!string.IsNullOrEmpty(request.PreviewPng))
        {
            if (!request.PreviewPng.StartsWith(pngPrefix)) return BadRequest(new { error = "Vorschau muss ein PNG sein." });
            byte[] png;
            try { png = Convert.FromBase64String(request.PreviewPng[pngPrefix.Length..]); }
            catch (FormatException) { return BadRequest(new { error = "Vorschau ist beschädigt." }); }
            // PNG-Signatur prüfen
            if (png.Length < 8 || png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47)
                return BadRequest(new { error = "Vorschau ist kein PNG." });

            Directory.CreateDirectory(StorageDir);
            var storedName = $"{Guid.NewGuid():N}.png";
            await System.IO.File.WriteAllBytesAsync(Path.Combine(StorageDir, storedName), png, ct);
            oldPreview = item.StoredName;
            item.StoredName = storedName;
            item.FileName = $"{item.Title}.png";
            item.ContentType = "image/png";
            item.FileSizeBytes = png.Length;
        }
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedByUserId = UserId;
        await TouchAreaAsync(item.AreaId, ct);
        await db.SaveChangesAsync(ct);
        if (oldPreview != null) TryDeleteFile(oldPreview);
        return NoContent();
    }

    // "Zuletzt benutzt" merken — vom Frontend bei jedem Öffnen eines Items aufgerufen.
    [HttpPost("items/{id:guid}/used")]
    public async Task<IActionResult> MarkUsed(Guid id, CancellationToken ct)
    {
        var areaId = await db.OrgaItems.Where(i => i.Id == id).Select(i => (Guid?)i.AreaId).FirstOrDefaultAsync(ct);
        if (areaId == null) return NotFound();
        if (!await CanSeeAreaAsync(areaId.Value, ct)) return Forbid();
        var usage = await db.OrgaItemUsages.FindAsync([UserId, id], ct);
        if (usage == null) db.OrgaItemUsages.Add(new OrgaItemUsage { UserId = UserId, ItemId = id });
        else usage.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Datei/Bild ausliefern. Bilder inline (Vorschau/Lightbox), alles andere als Download.
    [HttpGet("items/{id:guid}/file")]
    public async Task<IActionResult> GetFile(Guid id, CancellationToken ct)
    {
        var item = await db.OrgaItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item?.StoredName == null) return NotFound();
        if (!await CanSeeAreaAsync(item.AreaId, ct)) return Forbid();
        var path = Path.Combine(StorageDir, item.StoredName);
        if (!System.IO.File.Exists(path)) return NotFound();
        var contentType = item.ContentType ?? "application/octet-stream";
        return item.Type is "image" or "drawio"
            ? PhysicalFile(path, contentType, enableRangeProcessing: true)
            : PhysicalFile(path, contentType, item.FileName ?? item.StoredName, enableRangeProcessing: true);
    }

    // ── Hilfen ───────────────────────────────────────────────────────────────

    private record ItemRow(Guid Id, Guid AreaId, string Type, string Title, string? Url, Guid? PlannerBoardId,
        string? FileName, string? ContentType, DateTime UpdatedAt,
        string? Description = null, long? FileSizeBytes = null, int SortOrder = 0);

    private static object ToSummary(ItemRow i, Dictionary<Guid, DateTime> usage) => new
    {
        i.Id, i.Type, i.Title, i.Url, i.PlannerBoardId, i.FileName, i.ContentType, i.UpdatedAt,
        i.Description, i.FileSizeBytes, i.SortOrder,
        LastUsedAt = usage.TryGetValue(i.Id, out var u) ? u : (DateTime?)null,
    };

    private async Task<Dictionary<Guid, DateTime>> UsageForUserAsync(IEnumerable<Guid> itemIds, CancellationToken ct)
    {
        var ids = itemIds.ToList();
        var userId = UserId;
        return await db.OrgaItemUsages.AsNoTracking()
            .Where(u => u.UserId == userId && ids.Contains(u.ItemId))
            .ToDictionaryAsync(u => u.ItemId, u => u.LastUsedAt, ct);
    }

    private bool CanDeleteArea(OrgaArea area) => User.IsInRole("Admin") || area.CreatedByUserId == UserId;

    private async Task SetEventsAsync(OrgaArea area, List<Guid>? eventIds, CancellationToken ct)
    {
        if (eventIds == null || eventIds.Count == 0) return;
        var valid = await db.Events.Where(e => eventIds.Contains(e.Id)).Select(e => e.Id).ToListAsync(ct);
        foreach (var eid in valid.Distinct())
            area.Events.Add(new OrgaAreaEvent { AreaId = area.Id, EventId = eid });
    }

    private async Task<int> NextItemOrderAsync(Guid areaId, CancellationToken ct) =>
        (await db.OrgaItems.Where(i => i.AreaId == areaId).MaxAsync(i => (int?)i.SortOrder, ct) ?? -1) + 1;

    private async Task TouchAreaAsync(Guid areaId, CancellationToken ct)
    {
        var area = await db.OrgaAreas.FindAsync([areaId], ct);
        if (area != null) area.UpdatedAt = DateTime.UtcNow;
    }

    // Übernimmt die für den Typ relevanten Felder; Rückgabe = Fehlermeldung oder null.
    private static string? Apply(OrgaItem item, OrgaItemRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Title)) return "Titel ist ein Pflichtfeld.";
        item.Title = r.Title.Trim();
        item.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();

        if (LinkTypes.Contains(item.Type))
        {
            // Nur http(s) — verhindert javascript:- oder data:-Links beim Öffnen.
            if (string.IsNullOrWhiteSpace(r.Url) || !Uri.TryCreate(r.Url.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return "Bitte eine vollständige Adresse mit http:// oder https:// angeben.";
            item.Url = uri.ToString();
        }
        else if (item.Type == "planner")
        {
            if (r.PlannerBoardId is not { } boardId || boardId == Guid.Empty) return "Bitte ein Planer-Board auswählen.";
            item.PlannerBoardId = boardId;
        }
        else if (item.Type == "text" && r.TextHtml != null)
        {
            // null = Inhalt unverändert lassen (z.B. beim Umbenennen/Verschieben)
            var html = ContentSanitizer.SanitizeHtml(r.TextHtml) ?? "";
            if (html.Length > 2_000_000) return "Der Text ist zu lang.";
            item.TextHtml = html;
        }
        return null;
    }

    private void TryDeleteFile(string storedName)
    {
        try { System.IO.File.Delete(Path.Combine(StorageDir, Path.GetFileName(storedName))); } catch { }
    }
}

public record OrgaAreaOrderRequest(List<Guid> Ids);

public record OrgaAreaRequest(string Kind, string Title, string? Description, string? Color, List<Guid>? EventIds, int? SortOrder = null);

public record OrgaItemRequest(string Type, string Title, string? Description, string? Url, Guid? PlannerBoardId,
    string? TextHtml, Guid? AreaId = null, int? SortOrder = null);

public record OrgaDiagramRequest(string Xml, string? PreviewPng);

public class OrgaUploadRequest
{
    public IFormFile? File { get; set; }
    [FromForm] public string? Title { get; set; }
    [FromForm] public string? Description { get; set; }
}
