using LarpArt.Api.Plugins;
using LarpArt.Api.Services;
using LarpArt.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

// „Meine Buchung“: der eigene Platz auf dem Plan samt Detailplan (Addon Zeltplaner) und der Zugang für Gruppenplaner.
// Nur mit Addon: Ohne Detailpläne bleibt der Abschnitt in „Meine Buchung“ weg.
public partial class TicketPortalController
{
    /// <summary>
    /// Areal der Person mit Plan, ihr Platz und die Szene des Detailplans. 404, wenn kein Addon Detailpläne liefert oder die
    /// Person auf keinem Areal untergebracht ist. Andere Personen erscheinen nicht, nur der Plan selbst.
    /// </summary>
    [HttpGet("my-booking/site-plan")]
    public async Task<IActionResult> GetSitePlan([FromQuery] string email, [FromQuery] string code, CancellationToken ct)
    {
        var details = HttpContext.RequestServices.GetRequiredService<DetailPlanOverlays>();
        if (!details.Available) return NotFound();
        var reg = await Booking(email, code).Include(r => r.Event).FirstOrDefaultAsync(ct);
        if (reg == null || reg.Status is "Cancelled" or "Transferred") return NotFound(L.T("portal.booking.notFound"));

        var data = await CheckInWayfinding.LoadAsync(db, reg.EventId, ct);
        var place = data.Places.FirstOrDefault(p => p.RegistrationId == reg.Id);
        var area = place?.AreaId is { } areaId ? data.Areas.FirstOrDefault(a => a.Id == areaId) : null;
        if (place == null || area == null || (area.Plan == null && area.ImageUrl == null)) return NotFound();

        if (area.Plan != null && (await details.RevisionsAsync(reg.Event.Slug, ct)).ContainsKey(area.Id)
            && await details.SceneAsync(reg.EventId, reg.Event.Slug, area.Id, DetailPlanOverlays.DefaultPixelWidth, ct) is { } scene)
        {
            using var parsed = System.Text.Json.JsonDocument.Parse(scene);
            area = area with { Detail = parsed.RootElement.Clone() };
        }
        var groupPlanner = place.ShapeId != null && await db.DistributionMarkers
            .AnyAsync(m => m.RegistrationId == reg.Id && m.GroupPlanner && m.ShapeId == place.ShapeId, ct);
        return Ok(new { area, place, groupPlanner });
    }

    /// <summary>Gruppenplaner: Adresse des Detailplaners mit befristeter Freigabe (<see cref="GroupPlannerTokens"/>). 403, wenn die
    /// Person kein Gruppenplaner ist, 404 ohne Addon.</summary>
    [HttpPost("my-booking/tent-planner")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> OpenTentPlanner([FromBody] DataExportRequestBody request, CancellationToken ct)
    {
        var path = HttpContext.RequestServices.GetKeyedService<string>(PluginDetailPlans.GroupPlannerPathKey);
        if (string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.StartsWith("//")) return NotFound();
        var reg = await Booking(request.Email, request.Code).FirstOrDefaultAsync(ct);
        if (reg == null || reg.Status is "Cancelled" or "Transferred") return NotFound(L.T("portal.booking.notFound"));
        var planner = await db.DistributionMarkers.AnyAsync(m => m.RegistrationId == reg.Id && m.GroupPlanner && m.ShapeId != null, ct);
        if (!planner) return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("portal.booking.notGroupPlanner") });
        var token = HttpContext.RequestServices.GetRequiredService<GroupPlannerTokens>().Create(reg.Id);
        // Im Fragment, nicht in der Anfrage: So landet die Freigabe in keinem Server-Log
        return Ok(new { url = $"{path}#t={Uri.EscapeDataString(token)}" });
    }
}
