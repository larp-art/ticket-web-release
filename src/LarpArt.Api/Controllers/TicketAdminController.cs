using LarpArt.Api.Authorization;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/admin/ticket-management")]
[EventAccess(EventRights.View, GlobalRoles = Staff, Route = EventRoute.Any)]
public class TicketAdminController(AppDbContext db, IPermissionService permissions) : ControllerBase
{
    private const string Staff = "Admin,Editor,Registrar,Observer,Kassenwart,EventManager,Ticketverwaltung";

    [HttpGet("events")]
    public async Task<IActionResult> GetEventsWithCounts(CancellationToken ct)
    {
        var visible = await EventVisibility.IdsAsync(permissions, User, EventRights.View, Staff, ct);
        var events = await db.Events
            .Where(e => visible == null || visible.Contains(e.Id))
            .Where(e => e.IsPublished || db.Registrations.Any(r => r.EventId == e.Id))
            .OrderByDescending(e => e.StartDate)
            .Select(e => new
            {
                e.Id,
                e.Title,
                e.Slug,
                e.StartDate,
                e.EndDate,
                Counts = db.Registrations
                    .Where(r => r.EventId == e.Id && !r.IsDeleted)
                    .GroupBy(r => r.Status)
                    .Select(g => new { Status = g.Key, Count = g.Count() })
                    .ToList(),
            })
            .ToListAsync(ct);

        return Ok(events);
    }
}
