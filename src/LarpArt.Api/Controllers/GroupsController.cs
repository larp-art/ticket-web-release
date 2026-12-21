using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Gruppenliste der Instanz (Vorschläge im Anmeldeformular und in der Ticketverwaltung). Neue Namen kommen mit den Anmeldungen
/// dazu, verwaltet wird sie unter Einstellungen → Tickets.
/// </summary>
[ApiController]
[Route("api/groups")]
public class GroupsController(AppDbContext db) : ControllerBase
{
    /// <summary>Namen für die Vorschläge. Öffentlich (Anmeldeformular) und für alle Veranstaltungen gleich.</summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetAll(CancellationToken ct) =>
        Ok((await db.PlayerGroups.Select(g => g.Name).ToListAsync(ct)).Order(StringComparer.CurrentCultureIgnoreCase));

    /// <summary>Liste für die Verwaltung, mit der Zahl der Tickets, in denen der Name steht.</summary>
    [HttpGet("manage")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Manage(CancellationToken ct)
    {
        var groups = await db.PlayerGroups.AsNoTracking().ToListAsync(ct);
        var used = await db.Registrations
            .Where(r => !r.IsDeleted && (r.CharacterGroup != null || r.AssignedGroup != null))
            .Select(r => new { r.CharacterGroup, r.AssignedGroup })
            .ToListAsync(ct);
        var counts = used
            .SelectMany(r => new[] { PlayerGroup.Key(r.CharacterGroup), PlayerGroup.Key(r.AssignedGroup) }.Distinct())
            .GroupBy(k => k)
            .ToDictionary(x => x.Key, x => x.Count());

        return Ok(groups
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new { g.Id, g.Name, Tickets = counts.GetValueOrDefault(PlayerGroup.Key(g.Name)) }));
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create([FromBody] GroupNameRequest req, CancellationToken ct)
    {
        if (InvalidName(req.Name) is { } error) return BadRequest(new { error });
        await PlayerGroupList.RememberAsync(db, req.Name, ct);
        return NoContent();
    }

    /// <summary>
    /// Umbenennen, auch in den Tickets und Lagergruppen. Gibt es den neuen Namen schon, werden beide Einträge zusammengelegt —
    /// nur mit <see cref="RenameGroupRequest.Merge"/>, sonst 409 (die Oberfläche fragt dann nach).
    /// </summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Rename(Guid id, [FromBody] RenameGroupRequest req, CancellationToken ct)
    {
        if (InvalidName(req.Name) is { } error) return BadRequest(new { error });
        var group = await db.PlayerGroups.FindAsync([id], ct);
        if (group == null) return NotFound();

        var newName = PlayerGroup.Clean(req.Name);
        var newKey = PlayerGroup.Key(newName);
        var oldKey = PlayerGroup.Key(group.Name);
        var target = await db.PlayerGroups.FirstOrDefaultAsync(g => g.NameKey == newKey && g.Id != id, ct);
        if (target != null)
        {
            if (!req.Merge) return Conflict(new { code = "exists", name = target.Name });
            newName = target.Name;
            db.PlayerGroups.Remove(group);
        }
        else
        {
            group.Name = newName;
            group.NameKey = newKey;
        }

        // Verglichen wird wie überall ohne Groß-/Kleinschreibung, deshalb im Speicher; geladen werden dafür nur die Namen
        var matches = (await db.Registrations
                .Where(r => r.CharacterGroup != null || r.AssignedGroup != null)
                .Select(r => new { r.Id, r.CharacterGroup, r.AssignedGroup })
                .ToListAsync(ct))
            .Where(r => PlayerGroup.Key(r.CharacterGroup) == oldKey || PlayerGroup.Key(r.AssignedGroup) == oldKey)
            .Select(r => r.Id)
            .ToList();
        foreach (var r in await db.Registrations.Where(r => matches.Contains(r.Id)).ToListAsync(ct))
        {
            if (PlayerGroup.Key(r.CharacterGroup) == oldKey) r.CharacterGroup = newName;
            if (PlayerGroup.Key(r.AssignedGroup) == oldKey) r.AssignedGroup = newName;
        }

        // Lagergruppen: War der neue Name in einer Veranstaltung schon zugeordnet, gilt dessen Zuordnung
        var members = await db.CampGroupMembers.Where(m => m.NameKey == oldKey || m.NameKey == newKey).ToListAsync(ct);
        foreach (var m in members.Where(m => m.NameKey == oldKey))
        {
            if (oldKey != newKey && members.Any(x => x.EventId == m.EventId && x.NameKey == newKey))
            {
                db.CampGroupMembers.Remove(m);
                continue;
            }
            m.Name = newName;
            m.NameKey = newKey;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { updated = matches.Count });
    }

    /// <summary>Nur aus der Liste nehmen (keine Vorschläge mehr). Tickets und Lagergruppen behalten den Namen. Trägt ihn später
    /// wieder jemand ein, steht er erneut in der Liste.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var group = await db.PlayerGroups.FindAsync([id], ct);
        if (group == null) return NotFound();
        db.PlayerGroups.Remove(group);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static string? InvalidName(string? name) => PlayerGroup.Clean(name).Length switch
    {
        0 => L.T("groups.nameRequired"),
        > PlayerGroup.MaxNameLength => L.T("groups.nameTooLongMax", ("max", PlayerGroup.MaxNameLength)),
        _ => null,
    };
}

public record GroupNameRequest(string? Name);
public record RenameGroupRequest(string? Name, bool Merge = false);
