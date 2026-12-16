using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

// Download-Mediathek für Besucher:innen (siehe DownloadFile). Öffentlich: Liste + Datei, beides
// nur für veröffentlichte Einträge. Verwaltung wie die Bild-Mediathek: Admin, Editor.
[ApiController]
[Route("api/downloads")]
public class DownloadsController(AppDbContext db, IConfiguration config, IWebHostEnvironment env) : ControllerBase
{
    // Dokumente, Tabellen, Präsentationen, Bilder, Audio, Archive — bewusst keine ausführbaren
    // Dateien oder HTML/SVG (würden beim Öffnen im Browser Skripte ausführen können).
    private static readonly HashSet<string> AllowedExtensions =
    [
        ".pdf", ".doc", ".docx", ".odt", ".rtf", ".txt",
        ".xls", ".xlsx", ".ods", ".csv",
        ".ppt", ".pptx", ".odp",
        ".jpg", ".jpeg", ".png", ".webp", ".gif",
        ".mp3", ".ogg", ".m4a",
        ".zip", ".epub",
    ];

    private const long MaxFileSize = 50_000_000; // entspricht client_max_body_size 50M im Nginx

    // Im Upload-Volume (bleibt bei Updates erhalten), eigener Unterordner mit zufälligen Namen.
    private string StorageDir => Path.Combine(
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads"), "_downloads");

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var items = await db.DownloadFiles
            .Where(d => d.IsPublished)
            .OrderBy(d => d.Category).ThenBy(d => d.SortOrder).ThenBy(d => d.Title)
            .Select(d => new { d.Id, d.Title, d.Description, d.Category, d.FileName, d.ContentType, d.FileSizeBytes, d.CreatedAt })
            .ToListAsync(ct);
        return Ok(items);
    }

    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> GetFile(Guid id, CancellationToken ct)
    {
        var item = await db.DownloadFiles.FindAsync([id], ct);
        var canSeeUnpublished = LarpArt.Application.RoleClaims.HasAny(User, "Admin", "Editor");
        if (item == null || (!item.IsPublished && !canSeeUnpublished)) return NotFound();

        var path = Path.Combine(StorageDir, item.StoredName);
        if (!System.IO.File.Exists(path)) return NotFound();

        // Immer als Download (Content-Disposition: attachment) mit dem Originalnamen.
        return PhysicalFile(path, item.ContentType, item.FileName, enableRangeProcessing: true);
    }

    [HttpGet("admin")]
    [Authorize(Policy = "SiteEditor")]
    public async Task<IActionResult> AdminList(CancellationToken ct)
    {
        var items = await db.DownloadFiles
            .OrderBy(d => d.Category).ThenBy(d => d.SortOrder).ThenBy(d => d.Title)
            .Select(d => new { d.Id, d.Title, d.Description, d.Category, d.FileName, d.ContentType, d.FileSizeBytes, d.IsPublished, d.SortOrder, d.CreatedAt })
            .ToListAsync(ct);
        return Ok(items);
    }

    [HttpPost("admin")]
    [Authorize(Policy = "SiteEditor")]
    [RequestSizeLimit(MaxFileSize + 1_000_000)]
    public async Task<IActionResult> Upload([FromForm] DownloadUploadRequest request, CancellationToken ct)
    {
        var file = request.File;
        if (file == null || file.Length == 0) return BadRequest(new { error = L.T("orga.item.noFile") });
        if (file.Length > MaxFileSize) return BadRequest(new { error = L.T("orga.item.fileTooLarge") });

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            return BadRequest(new { error = L.T("orga.item.fileTypeNotAllowed", ("extension", ext)) });

        Directory.CreateDirectory(StorageDir);
        var storedName = $"{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(StorageDir, storedName)))
            await file.CopyToAsync(stream, ct);

        // Content-Type aus der Endung statt aus dem Browser-Header (der ist frei wählbar).
        var contentType = new FileExtensionContentTypeProvider().TryGetContentType(file.FileName, out var ctType)
            ? ctType : "application/octet-stream";
        var fileName = Path.GetFileName(file.FileName);
        var maxOrder = await db.DownloadFiles.MaxAsync(d => (int?)d.SortOrder, ct) ?? -1;

        var item = new DownloadFile
        {
            Id = Guid.NewGuid(),
            Title = string.IsNullOrWhiteSpace(request.Title) ? Path.GetFileNameWithoutExtension(fileName) : request.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Category = request.Category?.Trim() ?? "",
            FileName = fileName,
            StoredName = storedName,
            ContentType = contentType,
            FileSizeBytes = file.Length,
            IsPublished = request.IsPublished ?? true,
            SortOrder = maxOrder + 1,
        };
        db.DownloadFiles.Add(item);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { item.Id });
    }

    [HttpPut("admin/{id:guid}")]
    [Authorize(Policy = "SiteEditor")]
    public async Task<IActionResult> Update(Guid id, [FromBody] DownloadUpdateRequest request, CancellationToken ct)
    {
        var item = await db.DownloadFiles.FindAsync([id], ct);
        if (item == null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.Title)) return BadRequest(new { error = L.T("orga.titleRequired") });

        item.Title = request.Title.Trim();
        item.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        item.Category = request.Category?.Trim() ?? "";
        item.IsPublished = request.IsPublished;
        item.SortOrder = request.SortOrder;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("admin/{id:guid}")]
    [Authorize(Policy = "SiteEditor")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var item = await db.DownloadFiles.FindAsync([id], ct);
        if (item == null) return NotFound();
        db.DownloadFiles.Remove(item);
        await db.SaveChangesAsync(ct);

        try { System.IO.File.Delete(Path.Combine(StorageDir, item.StoredName)); } catch { }
        return NoContent();
    }
}

public class DownloadUploadRequest
{
    public IFormFile? File { get; set; }
    [FromForm] public string? Title { get; set; }
    [FromForm] public string? Description { get; set; }
    [FromForm] public string? Category { get; set; }
    [FromForm] public bool? IsPublished { get; set; }
}

public record DownloadUpdateRequest(string Title, string? Description, string? Category, bool IsPublished, int SortOrder);
