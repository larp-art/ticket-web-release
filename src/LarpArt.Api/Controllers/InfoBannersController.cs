using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Infobanner der öffentlichen Seite (Einstellungen → Infobanner): eine Liste, gespeichert als JSON in SiteSettings.InfoBannersJson.
/// Besucher bekommen nur die gerade sichtbaren, ohne Zeitraum und ohne ausgeschaltete.
/// </summary>
[ApiController]
[Route("api/settings/info-banners")]
public class InfoBannersController(AppDbContext db, TimeProvider? clock = null) : ControllerBase
{
    readonly TimeProvider _clock = clock ?? TimeProvider.System;

    // Bewusst ohne [Authorize]: jede öffentliche Seite fragt das ab, wie den Wartungsmodus
    [HttpGet]
    public async Task<IActionResult> GetVisible(CancellationToken ct)
    {
        var json = await db.SiteSettings.AsNoTracking().Select(s => s.InfoBannersJson).FirstOrDefaultAsync(ct);
        return Ok(InfoBanners.Visible(InfoBanners.Read(json), _clock.GetUtcNow()));
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("admin")]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var json = await db.SiteSettings.AsNoTracking().Select(s => s.InfoBannersJson).FirstOrDefaultAsync(ct);
        return Ok(InfoBanners.Read(json));
    }

    /// <summary>Ganze Liste speichern (Reihenfolge = Reihenfolge der Anzeige an derselben Position).</summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("admin")]
    [RequestSizeLimit(200_000)]
    public async Task<IActionResult> Save([FromBody] List<InfoBanner>? banners, CancellationToken ct)
    {
        var (clean, error) = InfoBanners.Validate(banners);
        if (clean == null) return BadRequest(new { error });
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }
        settings.InfoBannersJson = InfoBanners.Write(clean);
        await db.SaveChangesAsync(ct);
        return Ok(clean);
    }
}
