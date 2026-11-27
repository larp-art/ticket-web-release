using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/groups")]
public class GroupsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetAll([FromQuery] string? eventSlug, CancellationToken ct)
    {
        IQueryable<LarpArt.Domain.Entities.Registration> query = db.Registrations;

        if (!string.IsNullOrWhiteSpace(eventSlug))
        {
            var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == eventSlug, ct);
            if (ev == null) return NotFound();
            query = query.Where(r => r.EventId == ev.Id);
        }
        else if (User.Identity?.IsAuthenticated != true)
        {
            // Unscoped Abfrage (alle Events) nur für eingeloggtes Personal — sonst wären
            // Gruppennamen fremder, ggf. privater Events über den anonymen öffentlichen
            // Registrierungsformular-Endpunkt einsehbar. Das Formular gibt daher immer
            // eventSlug mit; nur die Admin-Gruppenverwaltung fragt bewusst unscoped ab.
            return Forbid();
        }

        var characterGroups = await query
            .Where(r => r.CharacterGroup != null && r.CharacterGroup != "")
            .Select(r => r.CharacterGroup!)
            .Distinct()
            .ToListAsync(ct);

        var assignedGroups = await query
            .Where(r => r.AssignedGroup != null && r.AssignedGroup != "")
            .Select(r => r.AssignedGroup!)
            .Distinct()
            .ToListAsync(ct);

        var groups = characterGroups.Union(assignedGroups).OrderBy(g => g).ToList();

        return Ok(groups);
    }

    [HttpPatch("rename")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Rename([FromBody] RenameGroupRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.OldName) || string.IsNullOrWhiteSpace(req.NewName))
            return BadRequest("Alter und neuer Name erforderlich.");

        var newName = req.NewName.Trim();
        var oldName = req.OldName.Trim();

        var affected = await db.Registrations
            .Where(r => r.CharacterGroup == oldName || r.AssignedGroup == oldName)
            .ToListAsync(ct);

        foreach (var r in affected)
        {
            if (r.CharacterGroup == oldName) r.CharacterGroup = newName;
            if (r.AssignedGroup == oldName) r.AssignedGroup = newName;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { updated = affected.Count });
    }

    [HttpDelete("{name}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(string name, CancellationToken ct)
    {
        var affected = await db.Registrations
            .Where(r => r.CharacterGroup == name || r.AssignedGroup == name)
            .ToListAsync(ct);

        foreach (var r in affected)
        {
            if (r.CharacterGroup == name) r.CharacterGroup = null;
            if (r.AssignedGroup == name) r.AssignedGroup = null;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { cleared = affected.Count });
    }
}

public record RenameGroupRequest(string OldName, string NewName);
