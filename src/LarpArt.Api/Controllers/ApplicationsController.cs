using LarpArt.Application.Interfaces;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ApplicationsController(AppDbContext db, IApplicationService applicationService, IExportService exportService) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Submit([FromBody] SubmitApiRequest request, CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await applicationService.SubmitAsync(new SubmitApplicationRequest(
            userId,
            request.PrimaryTicketTypeId,
            request.SecondaryTicketTypeId,
            request.FallbackStandardTicketTypeId,
            request.ApplicationText
        ), ct);

        if (!result.Success)
            return BadRequest(new { error = result.Error });

        return Ok(new { applicationId = result.ApplicationId });
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMine(CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var apps = await db.TicketApplications
            .Include(a => a.PrimaryTicketType)
            .Include(a => a.SecondaryTicketType)
            .Include(a => a.FallbackStandardTicketType)
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.SubmittedAt)
            .ToListAsync(ct);

        return Ok(apps);
    }

    [Authorize(Roles = "Admin,Editor,Registrar,Observer,Ticketverwaltung")]
    [HttpGet("event/{eventId}")]
    public async Task<IActionResult> GetForEvent(Guid eventId, CancellationToken ct)
    {
        var apps = await db.TicketApplications
            .Include(a => a.PrimaryTicketType)
            .Include(a => a.SecondaryTicketType)
            .Include(a => a.FallbackStandardTicketType)
            .Where(a => a.PrimaryTicketType.EventId == eventId)
            .OrderBy(a => a.SubmittedAt)
            .ToListAsync(ct);

        var userIds = apps.Select(a => a.UserId).Distinct().ToList();
        var users = await db.Users
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email })
            .ToDictionaryAsync(u => u.Id, ct);

        var result = apps.Select(a => new
        {
            a.Id, a.Status, a.ApplicationText, a.AdminNotes,
            a.SubmittedAt, a.DecidedAt,
            User = users.GetValueOrDefault(a.UserId),
            a.PrimaryTicketType, a.SecondaryTicketType, a.FallbackStandardTicketType
        });

        return Ok(result);
    }

    [Authorize(Roles = "Admin,Registrar,Ticketverwaltung")]
    [HttpPatch("{id}/status")]
    public async Task<IActionResult> Decide(Guid id, [FromBody] DecideRequest request, CancellationToken ct)
    {
        var success = await applicationService.DecideAsync(id, request.Status, request.AdminNotes, ct);
        return success ? NoContent() : NotFound();
    }

    [Authorize(Roles = "Admin,Kassenwart,Ticketverwaltung")]
    [HttpGet("event/{eventId}/export")]
    public async Task<IActionResult> ExportApplications(Guid eventId, CancellationToken ct)
    {
        var bytes = await exportService.ExportApplicationsToExcelAsync(eventId, ct);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"bewerbungen-{eventId:N}.xlsx");
    }
}

public record SubmitApiRequest(
    Guid PrimaryTicketTypeId,
    Guid? SecondaryTicketTypeId,
    Guid? FallbackStandardTicketTypeId,
    string? ApplicationText
);

public record DecideRequest(ApplicationStatus Status, string? AdminNotes);
