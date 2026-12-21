using LarpArt.Api.Authorization;
using LarpArt.Api.Plugins;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>Detailpläne (Addon Zeltplaner) für die Ansicht „Detailplan“ in Spielerverteilung und Zeltplatz-Zeichner.</summary>
[ApiController]
[Route("api/events/{slug}/distribution")]
[EventAccess(EventRights.Distribution, GlobalPolicy = "ManageDistribution")]
public class DistributionDetailController(AppDbContext db, DetailPlanOverlays details) : ControllerBase
{
    /// <summary>Ob ein Addon Detailpläne liefert und welche Areale einen haben (Areal-Id → Stand)</summary>
    [HttpGet("detail-plans")]
    public async Task<IActionResult> List(string slug, CancellationToken ct)
    {
        if (!details.Available) return Ok(new { available = false, plans = new Dictionary<Guid, int>() });
        return Ok(new { available = true, plans = await details.RevisionsAsync(slug, ct) });
    }

    /// <summary>Szene des Detailplans eines Areals; 404 ohne Addon oder ohne Detailplan</summary>
    [HttpGet("positions/{positionId:guid}/detail")]
    public async Task<IActionResult> Scene(string slug, Guid positionId, [FromQuery] double? width, CancellationToken ct)
    {
        var eventId = await db.Events.Where(e => e.Slug == slug).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (eventId == null) return NotFound();
        var scene = await details.SceneAsync(eventId.Value, slug, positionId, width ?? DetailPlanOverlays.DefaultPixelWidth, ct);
        if (scene == null) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        return Content(scene, "application/json; charset=utf-8");
    }
}
