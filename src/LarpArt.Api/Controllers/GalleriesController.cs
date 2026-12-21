using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/galleries")]
public class GalleriesController(AppDbContext db, IR2StorageService r2, GalleryAccess access, IHttpClientFactory http,
    ILogger<GalleriesController> logger) : ControllerBase
{
    // ── Public ──────────────────────────────────────────────────────────────

    // Galerien mit Passwort zeigen in der Liste kein Titelbild (locked = true), auch wenn ihre Bilder öffentlich liegen.
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var galleries = await db.Galleries.AsNoTracking()
            .Where(g => g.IsPublished)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Title)
            .Select(g => new { Gallery = g, ImageCount = g.Images.Count })
            .ToListAsync(ct);

        return Ok(galleries.Select(x => new
        {
            x.Gallery.Id, x.Gallery.Slug, x.Gallery.Title, x.Gallery.Description, x.Gallery.SortOrder,
            imageCount = x.ImageCount,
            locked = GalleryAccess.IsProtected(x.Gallery),
            coverUrl = x.Gallery.CoverImageKey != null && !GalleryAccess.IsProtected(x.Gallery)
                ? access.ImageUrl(x.Gallery, x.Gallery.CoverImageKey) : null,
        }));
    }

    // Ohne Freigabe antwortet eine Galerie mit Passwort mit 200, locked = true und ohne Bilder (kein 401: der Client leitet bei
    // 401 zur Anmeldung um). Die Freigabe kommt aus POST {slug}/unlock und steht in der Kopfzeile X-Gallery-Key.
    [HttpGet("{slug}")]
    public async Task<IActionResult> Detail(string slug, CancellationToken ct)
    {
        var gallery = await db.Galleries.AsNoTracking()
            .Include(g => g.Images.OrderBy(i => i.SortOrder))
            .FirstOrDefaultAsync(g => g.Slug == slug && g.IsPublished, ct);

        if (gallery == null) return NotFound();

        if (!access.CanView(gallery, User, Request.Headers[GalleryAccess.KeyHeader].ToString()))
            return Ok(new
            {
                gallery.Id, gallery.Slug, gallery.Title, gallery.Description,
                locked = true,
                images = Array.Empty<object>(),
            });

        return Ok(new
        {
            gallery.Id, gallery.Slug, gallery.Title, gallery.Description,
            locked = false,
            images = gallery.Images.Select(i => new
            {
                i.Id, i.Caption, i.Width, i.Height,
                url = access.ImageUrl(gallery, i.ObjectKey),
                thumbUrl = access.ImageUrl(gallery, i.ThumbKey ?? i.ObjectKey),
            }),
        });
    }

    /// <summary>Passwort prüfen: liefert die Freigabe für <see cref="GalleryAccess.KeyHeader"/>. Gegen Durchprobieren pro IP begrenzt.</summary>
    [HttpPost("{slug}/unlock")]
    [EnableRateLimiting("gallery-unlock")]
    public async Task<IActionResult> Unlock(string slug, [FromBody] GalleryUnlockRequest req, CancellationToken ct)
    {
        var gallery = await db.Galleries.AsNoTracking().FirstOrDefaultAsync(g => g.Slug == slug && g.IsPublished, ct);
        if (gallery == null) return NotFound();
        if (!GalleryAccess.IsProtected(gallery)) return Ok(new { key = (string?)null, validHours = 0 });
        if (!GalleryAccess.CheckPassword(gallery, req.Password))
            return StatusCode(StatusCodes.Status403Forbidden, new { wrongPassword = true, message = L.T("admin.galleries.wrongPassword") });
        return Ok(new { key = access.CreateKey(gallery), validHours = (int)GalleryAccess.KeyLifetime.TotalHours });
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
        var galleries = await db.Galleries.AsNoTracking()
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Title)
            .Select(g => new { Gallery = g, ImageCount = g.Images.Count })
            .ToListAsync(ct);

        return Ok(galleries.Select(x => new
        {
            x.Gallery.Id, x.Gallery.Slug, x.Gallery.Title, x.Gallery.Description, x.Gallery.R2Bucket, x.Gallery.R2Prefix,
            x.Gallery.SortOrder, x.Gallery.IsPublished, x.Gallery.CreatedAt,
            imageCount = x.ImageCount,
            hasPassword = GalleryAccess.IsProtected(x.Gallery),
            x.Gallery.PrivateImages,
            coverUrl = x.Gallery.CoverImageKey != null ? access.ImageUrl(x.Gallery, x.Gallery.CoverImageKey) : null,
        }));
    }

    [HttpPost("admin")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create([FromBody] GalleryUpsertRequest req, CancellationToken ct)
    {
        if (await db.Galleries.AnyAsync(g => g.Slug == req.Slug, ct))
            return Conflict(L.T("admin.galleries.slugExists"));
        if (PasswordProblem(req) is { } createProblem) return BadRequest(createProblem);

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
            PrivateImages = req.PrivateImages,
            CreatedAt = DateTime.UtcNow,
        };
        if (!string.IsNullOrEmpty(req.Password)) GalleryAccess.SetPassword(gallery, req.Password);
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
        if (PasswordProblem(req) is { } updateProblem) return BadRequest(updateProblem);

        gallery.Slug = req.Slug;
        gallery.Title = req.Title;
        gallery.Description = ContentSanitizer.SanitizeHtml(req.Description);
        gallery.R2Bucket = req.R2Bucket;
        gallery.R2Prefix = req.R2Prefix;
        gallery.SortOrder = req.SortOrder;
        gallery.IsPublished = req.IsPublished;
        gallery.PrivateImages = req.PrivateImages;
        // Passwort: leer = unverändert, RemovePassword = entfernen; jede Änderung macht frühere Freigaben ungültig
        if (req.RemovePassword) { if (gallery.PasswordHash != null) GalleryAccess.SetPassword(gallery, null); }
        else if (!string.IsNullOrEmpty(req.Password)) GalleryAccess.SetPassword(gallery, req.Password);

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

    /// <summary>
    /// Prüft für „Bilder geschützt“, ob ein Bild der Galerie trotzdem unter der öffentlichen Adresse der Instanz abrufbar ist
    /// (Bucket versehentlich der öffentliche, oder Bilder dort liegen geblieben). Eine eigene öffentliche Domain des privaten
    /// Buckets (z. B. r2.dev) kennt die Instanz nicht und kann sie nicht prüfen.
    /// </summary>
    [HttpGet("admin/{id:guid}/public-check")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> PublicCheck(Guid id, CancellationToken ct)
    {
        var gallery = await db.Galleries.AsNoTracking().Include(g => g.Images).FirstOrDefaultAsync(g => g.Id == id, ct);
        if (gallery == null) return NotFound();
        var image = gallery.Images.OrderBy(i => i.SortOrder).FirstOrDefault();
        if (image == null) return Ok(new { @checked = false, reachable = false });

        var keys = new[] { image.ObjectKey, image.ThumbKey }.Where(k => k != null).Cast<string>();
        var client = http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(8);
        foreach (var key in keys)
        {
            try
            {
                using var res = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, r2.GetPublicUrl(key)), ct);
                if (res.IsSuccessStatusCode) return Ok(new { @checked = true, reachable = true });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // nicht erreichbar zählt als geschützt; ein Netzfehler der Instanz selbst fällt hier nicht auf
            }
        }
        return Ok(new { @checked = true, reachable = false });
    }

    private static string? PasswordProblem(GalleryUpsertRequest req) =>
        req.RemovePassword || string.IsNullOrEmpty(req.Password) ? null
        : GalleryAccess.PasswordProblem(req.Password) is { } key ? L.T(key) : null;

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
    bool IsPublished,
    // Leer = Passwort unverändert lassen
    string? Password = null,
    bool RemovePassword = false,
    bool PrivateImages = false);

public record GalleryUnlockRequest(string? Password);

public record SetCoverRequest(string ImageKey);
