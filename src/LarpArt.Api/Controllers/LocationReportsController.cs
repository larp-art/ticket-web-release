using System.Security.Claims;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Berichte der Orga über Locations (Erfahrungen, Idealbelegung, Bewertungen, Kommunikation, Optionen, Umgebung).
/// Lesen und schreiben darf, wer Locations bearbeiten darf; ändern und löschen nur der Autor oder ein Admin.
/// Aufschlüsselbar nach Location, Autor und Datum. Geht nie an Location-Hubs.
/// </summary>
[ApiController]
[Route("api/location-reports")]
[Authorize(Policy = "EditLocations")]
public class LocationReportsController(AppDbContext db) : ControllerBase
{
    private const int MaxList = 1000;
    private static string DeletedAccount => L.T("locations.report.deletedAccount");

    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool CanEdit(LocationReport r) => r.AuthorUserId == CurrentUserId || User.IsInRole("Admin");

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? locationId, [FromQuery] Guid? authorId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, [FromQuery] Guid? eventId, CancellationToken ct)
    {
        var filter = new LocationReportFilter(locationId, authorId, from, to, eventId);
        var reports = await LocationReports.Filter(db.LocationReports.AsNoTracking().Include(r => r.Options), filter)
            .OrderByDescending(r => r.VisitFrom).ThenByDescending(r => r.CreatedAt)
            .Take(MaxList).ToListAsync(ct);
        var names = await NamesAsync(reports, ct);
        return Ok(reports.Select(r => Dto(r, names)));
    }

    /// <summary>Aufschlüsselung nach location, author, year oder month, mit denselben Filtern wie die Liste.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] string? groupBy, [FromQuery] Guid? locationId, [FromQuery] Guid? authorId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? eventId, CancellationToken ct)
    {
        var by = LocationReports.GroupKeys.Contains(groupBy) ? groupBy! : "location";
        var reports = await LocationReports.Filter(db.LocationReports.AsNoTracking(), new LocationReportFilter(locationId, authorId, from, to, eventId))
            .ToListAsync(ct);
        var names = await NamesAsync(reports, ct);
        return Ok(new
        {
            groupBy = by,
            total = reports.Count,
            ratings = LocationReports.Ratings(reports),
            groups = LocationReports.Summarize(reports, by, id => names.Locations.GetValueOrDefault(id, "?"), id => names.Users.GetValueOrDefault(id, DeletedAccount)),
        });
    }

    /// <summary>Auswahl für die Filter: alle Locations (mit Zahl der Berichte), Autoren mit Berichten, Jahre mit Berichten.</summary>
    [HttpGet("facets")]
    public async Task<IActionResult> Facets(CancellationToken ct)
    {
        var counts = await db.LocationReports.GroupBy(r => r.LocationId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var locations = await db.Locations.OrderBy(l => l.Name).Select(l => new { l.Id, l.Name }).ToListAsync(ct);
        var authorCounts = await db.LocationReports.GroupBy(r => r.AuthorUserId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var users = await UserNamesAsync(authorCounts.Select(a => a.Key), ct);
        var years = await db.LocationReports.Select(r => r.VisitFrom.Year).Distinct().OrderByDescending(y => y).ToListAsync(ct);
        return Ok(new
        {
            locations = locations.Select(l => new { l.Id, l.Name, count = counts.GetValueOrDefault(l.Id) }),
            authors = authorCounts.Select(a => new { id = a.Key, name = users.GetValueOrDefault(a.Key, DeletedAccount), count = a.Count })
                .OrderBy(a => a.name, StringComparer.CurrentCultureIgnoreCase),
            years,
        });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var r = await db.LocationReports.AsNoTracking().Include(x => x.Options).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return NotFound();
        return Ok(Dto(r, await NamesAsync([r], ct)));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] LocationReportRequest req, CancellationToken ct)
    {
        if (await CheckAsync(req, ct) is { } error) return error;
        var report = new LocationReport { Id = Guid.NewGuid(), AuthorUserId = CurrentUserId, CreatedAt = DateTime.UtcNow };
        LocationReports.Apply(report, req);
        db.LocationReports.Add(report);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { report.Id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] LocationReportRequest req, CancellationToken ct)
    {
        var report = await db.LocationReports.Include(r => r.Options).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (report == null) return NotFound();
        if (!CanEdit(report)) return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("locations.report.editForbidden") });
        if (await CheckAsync(req, ct) is { } error) return error;
        db.LocationReportOptions.RemoveRange(report.Options);
        LocationReports.Apply(report, req);
        db.LocationReportOptions.AddRange(report.Options);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var report = await db.LocationReports.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (report == null) return NotFound();
        if (!CanEdit(report)) return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("locations.report.deleteForbidden") });
        db.LocationReports.Remove(report);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<IActionResult?> CheckAsync(LocationReportRequest req, CancellationToken ct)
    {
        if (LocationReports.Validate(req) is { } error) return BadRequest(new { error });
        if (!await db.Locations.AnyAsync(l => l.Id == req.LocationId, ct)) return BadRequest(new { error = L.T("locations.notFound") });
        if (req.EventId is { } ev && !await db.Events.AnyAsync(e => e.Id == ev, ct)) return BadRequest(new { error = L.T("locations.report.eventNotFound") });
        return null;
    }

    private record Names(Dictionary<Guid, string> Locations, Dictionary<Guid, string> Users, Dictionary<Guid, string> Events);

    private async Task<Names> NamesAsync(IReadOnlyCollection<LocationReport> reports, CancellationToken ct)
    {
        var locIds = reports.Select(r => r.LocationId).Distinct().ToList();
        var evIds = reports.Where(r => r.EventId != null).Select(r => r.EventId!.Value).Distinct().ToList();
        return new Names(
            await db.Locations.Where(l => locIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct),
            await UserNamesAsync(reports.Select(r => r.AuthorUserId), ct),
            await db.Events.Where(e => evIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Title, ct));
    }

    private async Task<Dictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.Where(u => list.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => $"{u.FirstName} {u.LastName}".Trim() is { Length: > 0 } n ? n : u.Email ?? "", ct);
    }

    private object Dto(LocationReport r, Names n) => new
    {
        r.Id, r.LocationId, locationName = n.Locations.GetValueOrDefault(r.LocationId, "?"),
        authorId = r.AuthorUserId, authorName = n.Users.GetValueOrDefault(r.AuthorUserId, DeletedAccount),
        r.EventId, eventTitle = r.EventId is { } e ? n.Events.GetValueOrDefault(e) : null,
        r.VisitFrom, r.VisitTo, r.Title, r.Text, r.Attendance, r.IdealMin, r.IdealMax, r.IdealNotes,
        r.RatingOverall, r.RatingCommunication, r.RatingAccommodation, r.RatingGrounds, r.RatingCatering, r.RatingValue,
        r.WouldBookAgain, r.CommunicationNotes, r.Surroundings, r.Pros, r.Cons, r.Tips, r.CreatedAt, r.UpdatedAt,
        options = r.Options.OrderBy(o => o.SortOrder).Select(o => new { o.Id, o.Name, o.Price, o.Notes, o.Booked }),
        canEdit = CanEdit(r),
    };
}
