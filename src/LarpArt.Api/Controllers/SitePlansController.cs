using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>Gezeichnete Pläne der Areale einer Veranstaltung und Vorlagen an den Locations.</summary>
[ApiController]
[Route("api/events/{slug}/distribution")]
[EventAccess(EventRights.Distribution, GlobalPolicy = "ManageDistribution")]
public class SitePlansController(AppDbContext db, IFileStorageService fileStorage) : ControllerBase
{
    [HttpGet("plans")]
    public async Task<IActionResult> GetPlans(string slug, CancellationToken ct)
    {
        var plans = await db.SitePlans.AsNoTracking().Where(p => p.Position.Event.Slug == slug).ToListAsync(ct);
        return Ok(plans.Select(p => new { p.PositionId, p.Revision, Plan = SitePlanDocument.Parse(p.Json) }));
    }

    /// <summary>Speichert den Plan. 409, wenn seit dem Laden jemand anderes gespeichert hat (außer mit <c>force</c>).</summary>
    [HttpPut("positions/{id:guid}/plan")]
    [RequestSizeLimit(5_000_000)]
    public async Task<IActionResult> SavePlan(string slug, Guid id, [FromBody] SaveSitePlanRequest request, CancellationToken ct)
    {
        var position = await FindPositionAsync(slug, id, ct);
        if (position == null) return NotFound();
        if (request.Plan.Validate() is { } error) return BadRequest(new { error });

        return await StoreAsync(position, request.Plan, request.Force ? null : request.Revision, ct);
    }

    // ── Vorlagen ────────────────────────────────────────────────────────────

    /// <summary>Alle Vorlagen, die der eigenen Location zuerst.</summary>
    [HttpGet("plan-templates")]
    public async Task<IActionResult> GetTemplates(string slug, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var templates = await db.SitePlanTemplates.AsNoTracking().Include(t => t.Location).ToListAsync(ct);
        return Ok(new
        {
            hasLocation = ev.LocationId != null,
            templates = templates
                .OrderByDescending(t => t.LocationId == ev.LocationId)
                .ThenBy(t => t.Location.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(t => new
                {
                    t.Id, t.Name, LocationName = t.Location.Name, OwnLocation = t.LocationId == ev.LocationId,
                    HasImage = t.BackgroundImageUrl != null, SitePlanDocument.Parse(t.Json).Shapes.Count, t.UpdatedAt,
                }),
        });
    }

    /// <summary>Gespeicherten Plan des Areals als Vorlage an die Location der Veranstaltung legen; gleicher Name ersetzt die
    /// Vorlage nur mit <c>replace</c>. Lagergruppen gehören zur Veranstaltung und bleiben draußen.</summary>
    [HttpPost("positions/{id:guid}/plan-templates")]
    public async Task<IActionResult> SaveTemplate(string slug, Guid id, [FromBody] SaveSitePlanTemplateRequest request,
        [FromServices] IAuthorizationService auth, CancellationToken ct)
    {
        var position = await db.DistributionPositions.Include(p => p.Event).FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);
        if (position == null) return NotFound();
        if (position.Event.LocationId is not { } locationId)
            return BadRequest(new { error = "Die Veranstaltung hat keine Location. Trage sie zuerst in der Veranstaltung ein." });
        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > SitePlanTemplate.MaxNameLength)
            return BadRequest(new { error = $"Bitte einen Namen mit höchstens {SitePlanTemplate.MaxNameLength} Zeichen eingeben." });
        var plan = await db.SitePlans.AsNoTracking().FirstOrDefaultAsync(p => p.PositionId == id, ct);
        if (plan == null) return BadRequest(new { error = "Für dieses Areal ist noch kein Plan gespeichert." });

        var document = SitePlanDocument.Parse(plan.Json);
        foreach (var shape in document.Shapes) shape.CampGroupId = null;

        var lower = name.ToLower();
        var template = await db.SitePlanTemplates.FirstOrDefaultAsync(t => t.LocationId == locationId && t.Name.ToLower() == lower, ct);
        if (template != null && !request.Replace) return Conflict(new { code = "exists", name = template.Name });
        // Vorlagen gelten für alle Veranstaltungen der Location: ersetzen nur mit einer Rolle für alle Veranstaltungen
        if (template != null && !(await auth.AuthorizeAsync(User, "ManageDistribution")).Succeeded)
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Diese Vorlage kannst du nicht ersetzen. Bitte wähle einen anderen Namen.", code = "replace_forbidden" });
        if (template == null)
        {
            template = new SitePlanTemplate { Id = Guid.NewGuid(), LocationId = locationId };
            db.SitePlanTemplates.Add(template);
        }
        var oldImage = template.BackgroundImageUrl;
        template.Name = name;
        template.Json = document.ToJson();
        template.BackgroundImageUrl = position.BackgroundImageUrl;
        template.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (oldImage != template.BackgroundImageUrl) await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, oldImage, ct);
        return Ok(new { template.Id });
    }

    /// <summary>Plan und Bild des Areals durch die Vorlage ersetzen. Wer auf einem Platz liegt, den es danach nicht mehr gibt,
    /// bleibt frei auf dem Plan.</summary>
    [HttpPost("positions/{id:guid}/plan-templates/{templateId:guid}/apply")]
    public async Task<IActionResult> ApplyTemplate(string slug, Guid id, Guid templateId, [FromBody] ApplySitePlanTemplateRequest request, CancellationToken ct)
    {
        var position = await FindPositionAsync(slug, id, ct);
        if (position == null) return NotFound();
        var template = await db.SitePlanTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (template == null) return NotFound();

        var oldImage = position.BackgroundImageUrl;
        position.BackgroundImageUrl = template.BackgroundImageUrl;
        var result = await StoreAsync(position, SitePlanDocument.Parse(template.Json), request.Revision, ct);
        if (result is OkObjectResult && oldImage != template.BackgroundImageUrl)
            await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, oldImage, ct);
        return result;
    }

    [HttpDelete("plan-templates/{templateId:guid}")]
    [Authorize(Roles = "Admin,Editor,EventManager")]
    public async Task<IActionResult> DeleteTemplate(string slug, Guid templateId, CancellationToken ct)
    {
        var template = await db.SitePlanTemplates.FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (template == null) return NotFound();
        db.SitePlanTemplates.Remove(template);
        await db.SaveChangesAsync(ct);
        await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, template.BackgroundImageUrl, ct);
        return NoContent();
    }

    private Task<DistributionPosition?> FindPositionAsync(string slug, Guid id, CancellationToken ct) =>
        db.DistributionPositions.FirstOrDefaultAsync(p => p.Id == id && p.Event.Slug == slug, ct);

    // revision null = ohne Prüfung überschreiben
    private async Task<IActionResult> StoreAsync(DistributionPosition position, SitePlanDocument document, int? revision, CancellationToken ct)
    {
        var plan = await db.SitePlans.FirstOrDefaultAsync(p => p.PositionId == position.Id, ct);
        if (revision is { } known && known != (plan?.Revision ?? 0)) return Changed();

        // Lagergruppen anderer Veranstaltungen oder inzwischen gelöschte nicht speichern
        var camps = (await db.CampGroups.Where(g => g.EventId == position.EventId).Select(g => g.Id).ToListAsync(ct)).ToHashSet();
        foreach (var shape in document.Shapes)
        {
            shape.Name = shape.Name.Trim();
            if (shape.CampGroupId is { } camp && !camps.Contains(camp)) shape.CampGroupId = null;
        }

        var before = plan == null ? null : SitePlanDocument.Parse(plan.Json);
        if (plan == null)
        {
            plan = new SitePlan { PositionId = position.Id };
            db.SitePlans.Add(plan);
        }
        plan.Json = document.ToJson();
        plan.Revision++;
        plan.UpdatedAt = DateTime.UtcNow;
        await UpdatePeopleAsync(position, before, document, ct);

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || before == null)
        {
            // Zwischen Prüfung und Speichern war jemand schneller (Revision ist Concurrency-Token, PositionId der Schlüssel)
            return Changed();
        }
        return Ok(new { plan.Revision });

        ConflictObjectResult Changed() => Conflict(new { code = "changed" });
    }

    /// <summary>Personen auf gezeichneten Plätzen: Umbenennungen ins Ticket übernehmen, bei gelöschten Plätzen bleibt die Person
    /// frei auf dem Plan. Im Ticket von Hand geänderte Angaben bleiben.</summary>
    private async Task UpdatePeopleAsync(DistributionPosition position, SitePlanDocument? before, SitePlanDocument after, CancellationToken ct)
    {
        var markers = await db.DistributionMarkers.Include(m => m.Registration)
            .Where(m => m.PositionId == position.Id && m.ShapeId != null)
            .ToListAsync(ct);
        foreach (var marker in markers)
        {
            var oldLabel = PlaceLabel(position, before?.FindPlot(marker.ShapeId!.Value));
            var plot = after.FindPlot(marker.ShapeId!.Value);
            if (plot == null) marker.ShapeId = null;
            if (marker.Registration.AssignedRoom == oldLabel) marker.Registration.AssignedRoom = PlaceLabel(position, plot);
        }
    }

    /// <summary>Angabe im Ticket: Name des Platzes, sonst des Areals</summary>
    internal static string PlaceLabel(DistributionPosition position, SitePlanShape? plot) =>
        string.IsNullOrWhiteSpace(plot?.Name) ? position.Name : plot.Name;
}

public record SaveSitePlanRequest(int Revision, SitePlanDocument Plan, bool Force = false);
public record SaveSitePlanTemplateRequest(string? Name, bool Replace = false);
public record ApplySitePlanTemplateRequest(int Revision);
