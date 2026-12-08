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
[Route("api/galleries")]
public class GalleriesController(AppDbContext db, IR2StorageService r2, ILogger<GalleriesController> logger) : ControllerBase
{
    // ── Public ──────────────────────────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var galleries = await db.Galleries
            .Where(g => g.IsPublished)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Title)
            .Select(g => new
            {
                g.Id, g.Slug, g.Title, g.Description, g.SortOrder,
                imageCount = g.Images.Count,
                coverUrl = g.CoverImageKey != null ? r2.GetPublicUrl(g.CoverImageKey) : null,
            })
            .ToListAsync(ct);

        return Ok(galleries);
    }

    [HttpGet("{slug}")]
    public async Task<IActionResult> Detail(string slug, CancellationToken ct)
    {
        var gallery = await db.Galleries
            .Include(g => g.Images.OrderBy(i => i.SortOrder))
            .FirstOrDefaultAsync(g => g.Slug == slug && g.IsPublished, ct);

        if (gallery == null) return NotFound();

        return Ok(new
        {
            gallery.Id, gallery.Slug, gallery.Title, gallery.Description,
            images = gallery.Images.Select(i => new
            {
                i.Id, i.Caption, i.Width, i.Height,
                url = r2.GetPublicUrl(i.ObjectKey),
                thumbUrl = i.ThumbKey != null ? r2.GetPublicUrl(i.ThumbKey) : r2.GetPublicUrl(i.ObjectKey),
            }),
        });
    }

    // ── Admin ────────────────────────────────────────────────────────────────

    [HttpPut("admin/reorder")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Reorder([FromBody] List<Guid> ids, CancellationToken ct)
    {
        var galleries = await db.Galleries.Where(g => ids.Contains(g.Id)).ToListAsync(ct);
        for (var i = 0; i < ids.Count; i++)
        {
            var g = galleries.FirstOrDefault(x => x.Id == ids[i]);
            if (g != null) g.SortOrder = i;
        }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("admin")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AdminList(CancellationToken ct)
    {
        var galleries = await db.Galleries
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Title)
            .Select(g => new
            {
                g.Id, g.Slug, g.Title, g.Description, g.R2Bucket, g.R2Prefix,
                g.SortOrder, g.IsPublished, g.CreatedAt,
                imageCount = g.Images.Count,
                coverUrl = g.CoverImageKey != null ? r2.GetPublicUrl(g.CoverImageKey) : null,
            })
            .ToListAsync(ct);

        return Ok(galleries);
    }

    [HttpPost("admin")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create([FromBody] GalleryUpsertRequest req, CancellationToken ct)
    {
        if (await db.Galleries.AnyAsync(g => g.Slug == req.Slug, ct))
            return Conflict(L.T("admin.galleries.slugExists"));

        var gallery = new Gallery
        {
            Id = Guid.NewGuid(),
            Slug = req.Slug,
            Title = req.Title,
            Description = ContentSanitizer.SanitizeHtml(req.Description),
            R2Bucket = req.R2Bucket,
            R2Prefix = req.R2Prefix,
            SortOrder = req.SortOrder,
            IsPublished = req.IsPublished,
            CreatedAt = DateTime.UtcNow,
        };
        db.Galleries.Add(gallery);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { gallery.Id });
    }

    [HttpPut("admin/{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid id, [FromBody] GalleryUpsertRequest req, CancellationToken ct)
    {
        var gallery = await db.Galleries.FindAsync([id], ct);
        if (gallery == null) return NotFound();

        if (gallery.Slug != req.Slug && await db.Galleries.AnyAsync(g => g.Slug == req.Slug, ct))
            return Conflict(L.T("admin.galleries.slugExists"));

        gallery.Slug = req.Slug;
        gallery.Title = req.Title;
        gallery.Description = ContentSanitizer.SanitizeHtml(req.Description);
        gallery.R2Bucket = req.R2Bucket;
        gallery.R2Prefix = req.R2Prefix;
        gallery.SortOrder = req.SortOrder;
        gallery.IsPublished = req.IsPublished;

        await db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpDelete("admin/{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var gallery = await db.Galleries.FindAsync([id], ct);
        if (gallery == null) return NotFound();
        db.Galleries.Remove(gallery);
        await db.SaveChangesAsync(ct);
        return Ok();
    }

    /// <summary>Scannt R2-Bucket/Prefix und importiert neue Bilder. Generiert Thumbnails.</summary>
    [HttpPost("admin/{id:guid}/scan")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Scan(Guid id, CancellationToken ct)
    {
        var gallery = await db.Galleries
            .Include(g => g.Images)
            .FirstOrDefaultAsync(g => g.Id == id, ct);

        if (gallery == null) return NotFound();

        var existingKeys = gallery.Images.Select(i => i.ObjectKey).ToHashSet();
        List<string> allKeys;
        try
        {
            allKeys = await r2.ListObjectKeysAsync(gallery.R2Bucket, gallery.R2Prefix, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "R2 scan failed for gallery {GalleryId} (bucket={Bucket} prefix={Prefix})",
                id, gallery.R2Bucket, gallery.R2Prefix);
            return Problem(L.T("admin.galleries.r2ConnectionError", ("type", ex.GetType().Name), ("message", ex.Message)));
        }

        var newKeys = allKeys
            .Where(k => !k.Contains("/thumbs/") && !existingKeys.Contains(k))
            .ToList();

        int maxSort = gallery.Images.Any() ? gallery.Images.Max(i => i.SortOrder) : 0;

        foreach (var key in newKeys)
        {
            db.GalleryImages.Add(new GalleryImage
            {
                Id = Guid.NewGuid(),
                GalleryId = gallery.Id,
                ObjectKey = key,
                SortOrder = ++maxSort,
                CreatedAt = DateTime.UtcNow,
            });
        }

        if (gallery.CoverImageKey == null && (newKeys.Any() || gallery.Images.Any()))
        {
            gallery.CoverImageKey = gallery.Images.OrderBy(i => i.SortOrder).Select(i => i.ObjectKey).FirstOrDefault()
                ?? newKeys.FirstOrDefault();
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { added = newKeys.Count, total = gallery.Images.Count + newKeys.Count });
    }

    /// <summary>Generiert Thumbnails für alle Bilder ohne Thumb (idempotent, abbrechbar).</summary>
    [HttpPost("admin/{id:guid}/thumbs")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GenerateThumbs(Guid id, CancellationToken ct)
    {
        var gallery = await db.Galleries.Include(g => g.Images).FirstOrDefaultAsync(g => g.Id == id, ct);
        if (gallery == null) return NotFound();

        var totalMissing = gallery.Images.Count(i => i.ThumbKey == null);
        // Kleiner Batch: jeder Request dauert ~10-15s, sicher unter jedem Proxy-Timeout
        var batch = gallery.Images.Where(i => i.ThumbKey == null).Take(10).ToList();

        if (batch.Count == 0)
            return Ok(new { done = 0, failed = 0, remaining = 0 });

        var successKeys = new System.Collections.Concurrent.ConcurrentDictionary<Guid, string>();
        var failed = 0;

        try
        {
            await Parallel.ForEachAsync(batch,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                async (img, _) =>
                {
                    var thumbKey = BuildThumbKey(gallery.R2Prefix, img.ObjectKey);
                    try
                    {
                        await r2.GenerateAndUploadThumbnailAsync(gallery.R2Bucket, img.ObjectKey, thumbKey, 480, CancellationToken.None);
                        successKeys[img.Id] = thumbKey;
                    }
                    catch (Exception ex)
                    {
                        var detail = ex is Amazon.S3.AmazonS3Exception s3ex
                            ? $"HTTP {(int)s3ex.StatusCode} {s3ex.ErrorCode}"
                            : ex.GetType().Name;
                        logger.LogWarning("Thumb fehlgeschlagen [{Detail}]: {Key} — {Message}", detail, img.ObjectKey, ex.Message);
                        Interlocked.Increment(ref failed);
                    }
                });
        }
        catch (OperationCanceledException) { /* Proxy-Timeout: was fertig ist trotzdem speichern */ }

        // EF Core ist nicht thread-safe — Ergebnisse sequenziell übertragen
        foreach (var (imgId, thumbKey) in successKeys)
            gallery.Images.First(i => i.Id == imgId).ThumbKey = thumbKey;

        if (gallery.CoverImageKey != null)
        {
            var coverImg = gallery.Images.FirstOrDefault(i => i.ObjectKey == gallery.CoverImageKey);
            if (coverImg?.ThumbKey != null)
                gallery.CoverImageKey = coverImg.ThumbKey;
        }

        await db.SaveChangesAsync(CancellationToken.None);
        return Ok(new { done = successKeys.Count, failed, remaining = totalMissing - successKeys.Count - failed });
    }

    [HttpPut("admin/{id:guid}/cover")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetCover(Guid id, [FromBody] SetCoverRequest req, CancellationToken ct)
    {
        var gallery = await db.Galleries.FindAsync([id], ct);
        if (gallery == null) return NotFound();
        gallery.CoverImageKey = req.ImageKey;
        await db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpDelete("admin/{id:guid}/images/{imageId:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteImage(Guid id, Guid imageId, CancellationToken ct)
    {
        var img = await db.GalleryImages.FirstOrDefaultAsync(i => i.Id == imageId && i.GalleryId == id, ct);
        if (img == null) return NotFound();
        db.GalleryImages.Remove(img);
        await db.SaveChangesAsync(ct);
        return Ok();
    }

    /// <summary>Setzt Cache-Control-Header auf alle Originale + Thumbs dieser Galerie (via serverseitigem S3-Copy).</summary>
    [HttpPost("admin/{id:guid}/fix-cache")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> FixCacheHeaders(Guid id, CancellationToken ct)
    {
        var gallery = await db.Galleries.Include(g => g.Images).FirstOrDefaultAsync(g => g.Id == id, ct);
        if (gallery == null) return NotFound();

        var keys = gallery.Images
            .SelectMany(i => i.ThumbKey != null
                ? new[] { (i.ObjectKey, ContentType(i.ObjectKey)), (i.ThumbKey, "image/jpeg") }
                : new[] { (i.ObjectKey, ContentType(i.ObjectKey)) })
            .DistinctBy(x => x.Item1)
            .ToList();

        var done = 0;
        var failed = 0;

        await Parallel.ForEachAsync(keys, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (item, token) =>
        {
            try
            {
                await r2.SetCacheControlAsync(gallery.R2Bucket, item.Item1, item.Item2, token);
                Interlocked.Increment(ref done);
            }
            catch
            {
                Interlocked.Increment(ref failed);
            }
        });

        return Ok(new { done, failed });
    }

    private static string ContentType(string key) => Path.GetExtension(key).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "image/jpeg",
    };

    private static string BuildThumbKey(string prefix, string objectKey)
    {
        var dir = prefix.TrimEnd('/') + "/thumbs";
        var filename = Path.GetFileNameWithoutExtension(objectKey) + ".jpg";
        return $"{dir}/{filename}";
    }
}

public record GalleryUpsertRequest(
    string Slug,
    string Title,
    string? Description,
    string R2Bucket,
    string R2Prefix,
    int SortOrder,
    bool IsPublished);

public record SetCoverRequest(string ImageKey);
