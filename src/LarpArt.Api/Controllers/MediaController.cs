using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/media")]
[Authorize]
public class MediaController(IConfiguration config, IWebHostEnvironment env) : ControllerBase
{
    static readonly HashSet<string> AllowedExtensions =
        [".jpg", ".jpeg", ".png", ".gif", ".webp", ".pdf"];

    string UploadsDir =>
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads");

    string MetaPath(string fileName) => Path.Combine(UploadsDir, fileName + ".meta");

    record FileMeta(string DisplayName, bool IsPublic = true);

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

    [HttpGet]
    [Authorize(Roles = "Admin,Editor")]
    public IActionResult List()
    {
        Directory.CreateDirectory(UploadsDir);
        var files = Directory.GetFiles(UploadsDir)
            .Where(f => !f.EndsWith(".meta"))
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f =>
            {
                var meta = ReadMeta(f.Name);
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
    [Authorize(Roles = "Admin,Editor")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
            return BadRequest("Keine Datei angegeben.");

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            return BadRequest($"Dateityp '{ext}' nicht erlaubt.");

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
            catch (LarpArt.Infrastructure.Services.InvalidImageException)
            {
                return BadRequest(new { error = "Die Datei ist kein gültiges Bild in einem erlaubten Format." });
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
        WriteMeta(fileName, new FileMeta(displayName, IsPublic: true));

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
    [Authorize(Roles = "Admin,Editor")]
    public IActionResult UpdateDisplayName(string fileName, [FromBody] DisplayNameRequest req)
    {
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            return BadRequest();
        if (string.IsNullOrWhiteSpace(req.DisplayName))
            return BadRequest("Name darf nicht leer sein.");

        var path = Path.Combine(UploadsDir, fileName);
        if (!System.IO.File.Exists(path)) return NotFound();

        var existing = ReadMeta(fileName);
        WriteMeta(fileName, new FileMeta(req.DisplayName.Trim(), existing?.IsPublic ?? true));
        return NoContent();
    }

    [HttpPatch("{fileName}/visibility")]
    [Authorize(Roles = "Admin,Editor")]
    public IActionResult UpdateVisibility(string fileName, [FromBody] VisibilityRequest req)
    {
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            return BadRequest();

        var path = Path.Combine(UploadsDir, fileName);
        if (!System.IO.File.Exists(path)) return NotFound();

        var existing = ReadMeta(fileName);
        WriteMeta(fileName, new FileMeta(existing?.DisplayName ?? fileName, req.IsPublic));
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
