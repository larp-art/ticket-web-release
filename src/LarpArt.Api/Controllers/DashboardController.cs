using LarpArt.Api.Authorization;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/admin/dashboard")]
[EventAccess(EventRights.View, GlobalRoles = Staff, Route = EventRoute.Any)]
public class DashboardController(AppDbContext db, IPermissionService permissions) : ControllerBase
{
    private const string Staff = "Admin,Editor,Registrar,Observer,Kassenwart,EventManager,Ticketverwaltung";

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        // ── Auslastung je Veranstaltung ─────────────────────────────────────
        var visible = await EventVisibility.IdsAsync(permissions, User, EventRights.View, Staff, ct);
        var events = await db.Events
            .Include(e => e.ParticipantCategories)
            .Where(e => visible == null || visible.Contains(e.Id))
            .Where(e => e.IsPublished || db.Registrations.Any(r => r.EventId == e.Id))
            .OrderByDescending(e => e.StartDate)
            .ToListAsync(ct);

        var eventIds = events.Select(e => e.Id).ToList();

        var allRegs = await db.Registrations
            .Where(r => eventIds.Contains(r.EventId) && !r.IsDeleted)
            .Select(r => new { r.EventId, r.Status })
            .ToListAsync(ct);

        var utilization = events.Select(e =>
        {
            var regs = allRegs.Where(r => r.EventId == e.Id).ToList();
            var byStatus = regs.GroupBy(r => r.Status)
                               .ToDictionary(g => g.Key, g => g.Count());
            var active = regs.Count(r => r.Status != "Cancelled" && r.Status != "Transferred");
            var capacity = e.ParticipantCategories.Sum(c => c.Count ?? 0);
            return new
            {
                e.Id,
                e.Title,
                e.Slug,
                e.IsPublished,
                TotalCapacity = capacity,
                ActiveCount = active,
                ByStatus = byStatus,
            };
        }).ToList();

        // ── Aktivität letzte 7 Tage ─────────────────────────────────────────
        var since = DateTime.UtcNow.Date.AddDays(-6);

        var recentRegs = await db.Registrations
            .Where(r => visible == null || visible.Contains(r.EventId))
            .Where(r => r.CreatedAt >= since && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred")
            .Select(r => new { r.CreatedAt, r.Status })
            .ToListAsync(ct);

        var recentApps = await db.CharacterApplications
            .Where(a => a.CreatedAt >= since)
            .Where(a => visible == null || db.Registrations.Any(r => r.Id == a.RegistrationId && visible.Contains(r.EventId)))
            .Select(a => new { a.CreatedAt })
            .ToListAsync(ct);

        var regsByDay = recentRegs
            .GroupBy(r => r.CreatedAt.Date)
            .ToDictionary(g => g.Key, g => g.Count());

        var appsByDay = recentApps
            .GroupBy(a => a.CreatedAt.Date)
            .ToDictionary(g => g.Key, g => g.Count());

        var de = new System.Globalization.CultureInfo("de-DE");
        var activity = Enumerable.Range(0, 7).Select(i =>
        {
            var day = since.AddDays(i);
            return new
            {
                Date = day.ToString("yyyy-MM-dd"),
                Label = day.ToString("ddd", de),
                Registrations = regsByDay.GetValueOrDefault(day, 0),
                Applications = appsByDay.GetValueOrDefault(day, 0),
            };
        }).ToList();

        return Ok(new { utilization, activity });
    }
}
