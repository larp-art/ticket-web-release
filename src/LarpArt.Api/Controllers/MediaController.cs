using LarpArt.Api.Authorization;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Text.Json;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/media")]
[Authorize]
public class MediaController(IConfiguration config, IWebHostEnvironment env, IAuthorizationService auth) : ControllerBase
{
    static readonly HashSet<string> AllowedExtensions =
        [".jpg", ".jpeg", ".png", ".gif", ".webp", ".pdf"];

    string UploadsDir =>
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads");

    string MetaPath(string fileName) => Path.Combine(UploadsDir, fileName + ".meta");

    // UploadedBy: Konto, das die Datei hochgeladen hat (fehlt bei älteren)
    record FileMeta(string DisplayName, bool IsPublic = true, Guid? UploadedBy = null);

    Guid? CurrentUserId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    FileMeta? ReadMeta(string fileName)
    {
        var path = MetaPath(fileName);
        if (!System.IO.File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<FileMeta>(System.IO.File.ReadAllText(path)); }
        catch { return null; }
    }

    void WriteMeta(string fileName, FileMeta meta)
    {
        System.IO.File.WriteAllText(MetaPath(fileName), JsonSerializer.Serialize(meta));
    }

    /// <summary>Alle Dateien für die Redaktion der Website. Wer nur einzelne Veranstaltungen bearbeitet, sieht die selbst hochgeladenen.</summary>
    [HttpGet]
    [EventAccess(EventRights.Edit, GlobalPolicy = "SiteEditor", Route = EventRoute.Any)]
    public async Task<IActionResult> List()
    {
        var seesAll = (await auth.AuthorizeAsync(User, "SiteEditor")).Succeeded;
        Directory.CreateDirectory(UploadsDir);
        var files = Directory.GetFiles(UploadsDir)
            .Where(f => !f.EndsWith(".meta") && !f.EndsWith(".tmp"))
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => (File: f, Meta: ReadMeta(f.Name)))
            .Where(x => seesAll || (CurrentUserId != null && x.Meta?.UploadedBy == CurrentUserId))
            .Select(x =>
            {
                var (f, meta) = x;
                return new
                {
                    fileName = f.Name,
                    url = $"/uploads/{f.Name}",
                    displayName = meta?.DisplayName ?? f.Name,
                    isPublic = meta?.IsPublic ?? true,
                    size = f.Length,
                    isImage = IsImage(f.Extension),
                    uploadedAt = f.LastWriteTimeUtc,
                };
            });
        return Ok(files);
    }

    [HttpPost]
    [EventAccess(EventRights.Edit, GlobalPolicy = "SiteEditor", Route = EventRoute.Any)]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
            return BadRequest(L.T("admin.settings.noFile"));

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            return BadRequest(L.T("admin.media.fileTypeNotAllowed", ("extension", ext)));

        Directory.CreateDirectory(UploadsDir);
        var fileName = $"{Guid.NewGuid()}{ext}";
        var path = Path.Combine(UploadsDir, fileName);

        long savedSize = file.Length;
        if (ImageOptimizer.ShouldOptimize(ext))
        {
            await using var input = file.OpenReadStream();
            Stream optimized;
            long size;
            try
            {
                (optimized, size) = await ImageOptimizer.OptimizeAsync(input, ext, ct);
            }
            catch (LarpArt.Infrastructure.Services.InvalidImageException ex)
            {
                return BadRequest(new { error = ex.UserMessage });
            }
            await using var fileStream = System.IO.File.Create(path);
            await optimized.CopyToAsync(fileStream, ct);
            savedSize = size;
        }
        else
        {
            await using var fileStream = System.IO.File.Create(path);
            await file.CopyToAsync(fileStream, ct);
        }

        var displayName = string.IsNullOrWhiteSpace(file.FileName) ? fileName : file.FileName;
        WriteMeta(fileName, new FileMeta(displayName, IsPublic: true, CurrentUserId));

        return Ok(new
        {
            fileName,
            url = $"/uploads/{fileName}",
            displayName,
            size = savedSize,
            isImage = IsImage(ext),
        });
    }

    [HttpPatch("{fileName}/display-name")]
    [Authorize(Policy = "SiteEditor")]
    public IActionResult UpdateDisplayName(string fileName, [FromBody] DisplayNameRequest req)
    {
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            return BadRequest();
        if (string.IsNullOrWhiteSpace(req.DisplayName))
            return BadRequest(L.T("admin.media.nameEmpty"));

        var path = Path.Combine(UploadsDir, fileName);
        if (!System.IO.File.Exists(path)) return NotFound();

        var existing = ReadMeta(fileName);
        WriteMeta(fileName, new FileMeta(req.DisplayName.Trim(), existing?.IsPublic ?? true, existing?.UploadedBy));
        return NoContent();
    }

    [HttpPatch("{fileName}/visibility")]
    [Authorize(Policy = "SiteEditor")]
    public IActionResult UpdateVisibility(string fileName, [FromBody] VisibilityRequest req)
    {
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            return BadRequest();

        var path = Path.Combine(UploadsDir, fileName);
        if (!System.IO.File.Exists(path)) return NotFound();

        var existing = ReadMeta(fileName);
        WriteMeta(fileName, new FileMeta(existing?.DisplayName ?? fileName, req.IsPublic, existing?.UploadedBy));
        return NoContent();
    }

    [HttpDelete("{fileName}")]
    [Authorize(Roles = "Admin")]
    public IActionResult Delete(string fileName)
    {
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            return BadRequest();

        var path = Path.Combine(UploadsDir, fileName);
        if (!System.IO.File.Exists(path)) return NotFound();

        System.IO.File.Delete(path);
        var meta = MetaPath(fileName);
        if (System.IO.File.Exists(meta)) System.IO.File.Delete(meta);

        return NoContent();
    }

    static bool IsImage(string ext) =>
        ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp";
}

public record DisplayNameRequest(string DisplayName);
public record VisibilityRequest(bool IsPublic);
