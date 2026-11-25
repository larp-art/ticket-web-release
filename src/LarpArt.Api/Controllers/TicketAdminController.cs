using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/admin/ticket-management")]
[Authorize(Roles = "Admin,Editor,Registrar,Observer,Kassenwart,EventManager,Ticketverwaltung")]
public class TicketAdminController(AppDbContext db) : ControllerBase
{
    [HttpGet("events")]
    public async Task<IActionResult> GetEventsWithCounts(CancellationToken ct)
    {
        var events = await db.Events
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
