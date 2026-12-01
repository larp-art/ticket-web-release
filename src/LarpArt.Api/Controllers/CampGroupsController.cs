using System.Text.RegularExpressions;
using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>Lagergruppen einer Veranstaltung: anlegen, gestalten, Gruppen und einzelne Personen zuordnen.</summary>
[ApiController]
[Route("api/events/{slug}/camp-groups")]
[EventAccess(EventRights.Distribution | EventRights.Tickets, GlobalPolicy = "ManageCampGroups")]
public partial class CampGroupsController(AppDbContext db, IFileStorageService fileStorage) : ControllerBase
{
    /// <summary>Lagergruppen und alle zugeteilten Gruppen der Veranstaltung mit der Zahl der Personen.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(string slug, CancellationToken ct)
    {
        if (await EventIdAsync(slug, ct) is not { } eventId) return NotFound();

        var lookup = await CampGroupLookup.LoadAsync(db, eventId, ct);
        var active = await ActiveRegistrations(eventId).AsNoTracking()
            .Select(r => new { r.AssignedGroup, r.CampGroupId })
            .ToListAsync(ct);

        return Ok(new
        {
            campGroups = lookup.Groups,
            // Mehrere Schreibweisen desselben Namens zählen zusammen, gezeigt wird die häufigste
            groups = active
                .Where(r => PlayerGroup.Key(r.AssignedGroup).Length > 0)
                .GroupBy(r => PlayerGroup.Key(r.AssignedGroup))
                .Select(g => new
                {
                    name = g.GroupBy(r => PlayerGroup.Clean(r.AssignedGroup)).MaxBy(x => x.Count())!.Key,
                    count = g.Count(),
                    campGroupId = lookup.ForGroup(g.Key),
                })
                .OrderBy(g => g.name, StringComparer.CurrentCultureIgnoreCase),
            // Personen je Lagergruppe, einschließlich der einzeln zugeordneten
            memberCounts = active
                .Select(r => lookup.Resolve(r.CampGroupId, r.AssignedGroup))
                .OfType<Guid>()
                .GroupBy(id => id)
                .ToDictionary(x => x.Key, x => x.Count()),
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(string slug, [FromBody] CampGroupRequest req, CancellationToken ct)
    {
        if (await EventIdAsync(slug, ct) is not { } eventId) return NotFound();
        if (Invalid(req) is { } error) return BadRequest(new { error });

        var maxOrder = await db.CampGroups.Where(g => g.EventId == eventId).MaxAsync(g => (int?)g.SortOrder, ct) ?? -1;
        var group = new CampGroup
        {
            Id = Guid.NewGuid(), EventId = eventId, Name = req.Name!.Trim(), Color = req.Color!.ToLowerInvariant(),
            Symbol = string.IsNullOrEmpty(req.Symbol) ? null : req.Symbol, SortOrder = maxOrder + 1,
        };
        db.CampGroups.Add(group);
        await db.SaveChangesAsync(ct);
        return Ok(CampGroupLookup.ToDto(group));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(string slug, Guid id, [FromBody] CampGroupRequest req, CancellationToken ct)
    {
        if (await FindAsync(slug, id, ct) is not { } group) return NotFound();
        if (Invalid(req) is { } error) return BadRequest(new { error });

        group.Name = req.Name!.Trim();
        group.Color = req.Color!.ToLowerInvariant();
        group.Symbol = string.IsNullOrEmpty(req.Symbol) ? null : req.Symbol;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Gruppen und Personen bleiben, sie gehören danach zu keiner Lagergruppe mehr.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(string slug, Guid id, CancellationToken ct)
    {
        if (await FindAsync(slug, id, ct) is not { } group) return NotFound();
        db.CampGroups.Remove(group);
        await db.SaveChangesAsync(ct);
        fileStorage.TryDelete(group.ImageUrl);
        return NoContent();
    }

    [HttpPost("{id:guid}/image")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> UploadImage(string slug, Guid id, IFormFile file, CancellationToken ct)
    {
        if (await FindAsync(slug, id, ct) is not { } group) return NotFound();

        string? url;
        try { url = await fileStorage.SaveImageAsync(file.OpenReadStream(), file.FileName, "camp-groups", ct); }
        catch (LarpArt.Infrastructure.Services.InvalidImageException ex) { return BadRequest(new { error = ex.UserMessage }); }
        if (url == null) return BadRequest(new { error = "Das Bild konnte nicht gelesen werden. Erlaubt sind JPG, PNG, GIF und WebP." });

        var oldUrl = group.ImageUrl;
        group.ImageUrl = url;
        await db.SaveChangesAsync(ct);
        fileStorage.TryDelete(oldUrl);
        return Ok(new { url });
    }

    [HttpDelete("{id:guid}/image")]
    public async Task<IActionResult> DeleteImage(string slug, Guid id, CancellationToken ct)
    {
        if (await FindAsync(slug, id, ct) is not { } group) return NotFound();
        var oldUrl = group.ImageUrl;
        group.ImageUrl = null;
        await db.SaveChangesAsync(ct);
        fileStorage.TryDelete(oldUrl);
        return NoContent();
    }

    /// <summary>Gruppe einer Lagergruppe zuordnen (oder mit campGroupId null herausnehmen). Eine bisherige Zuordnung wird ersetzt.</summary>
    [HttpPut("members")]
    public async Task<IActionResult> SetMember(string slug, [FromBody] CampGroupMemberRequest req, CancellationToken ct)
    {
        if (await EventIdAsync(slug, ct) is not { } eventId) return NotFound();
        var name = PlayerGroup.Clean(req.Name);
        var key = PlayerGroup.Key(name);
        if (key.Length == 0) return BadRequest(new { error = "Bitte einen Namen eingeben." });
        // Grenze des eindeutigen Index; so lange Namen sind ohnehin keine Gruppen
        if (key.Length > 500) return BadRequest(new { error = "Der Name ist zu lang." });
        if (req.CampGroupId is { } target && !await db.CampGroups.AnyAsync(g => g.Id == target && g.EventId == eventId, ct)) return NotFound();

        var member = await db.CampGroupMembers.FirstOrDefaultAsync(m => m.EventId == eventId && m.NameKey == key, ct);
        if (req.CampGroupId is not { } campGroupId)
        {
            if (member != null) db.CampGroupMembers.Remove(member);
        }
        else if (member != null)
        {
            member.CampGroupId = campGroupId;
        }
        else
        {
            db.CampGroupMembers.Add(new CampGroupMember { Id = Guid.NewGuid(), EventId = eventId, CampGroupId = campGroupId, Name = name, NameKey = key });
        }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Einzelne Person direkt zuordnen (Vorrang vor der Gruppe); null = wieder nach der Gruppe.</summary>
    [HttpPut("registrations/{registrationId:guid}")]
    public async Task<IActionResult> SetRegistration(string slug, Guid registrationId, [FromBody] RegistrationCampGroupRequest req, CancellationToken ct)
    {
        if (await EventIdAsync(slug, ct) is not { } eventId) return NotFound();
        var reg = await db.Registrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.EventId == eventId, ct);
        if (reg == null) return NotFound();
        if (req.CampGroupId is { } target && !await db.CampGroups.AnyAsync(g => g.Id == target && g.EventId == eventId, ct)) return NotFound();

        reg.CampGroupId = req.CampGroupId;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Zugeteilte Gruppen aus den Angaben der Teilnehmenden (Charaktergruppe) füllen, in der Schreibweise der Gruppenliste.</summary>
    [HttpPost("import-groups")]
    public async Task<IActionResult> ImportGroups(string slug, [FromBody] ImportGroupsRequest request, CancellationToken ct)
    {
        if (await EventIdAsync(slug, ct) is not { } eventId) return NotFound();

        var names = await db.PlayerGroups.Where(g => g.NameKey != null).ToDictionaryAsync(g => g.NameKey!, g => g.Name, ct);
        var count = 0;
        foreach (var reg in await ActiveRegistrations(eventId).ToListAsync(ct))
        {
            var key = PlayerGroup.Key(reg.CharacterGroup);
            if (key.Length == 0 || (!request.Overwrite && !string.IsNullOrWhiteSpace(reg.AssignedGroup))) continue;
            reg.AssignedGroup = names.GetValueOrDefault(key) ?? PlayerGroup.Clean(reg.CharacterGroup);
            count++;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { updated = count });
    }

    private IQueryable<Registration> ActiveRegistrations(Guid eventId) =>
        db.Registrations.Where(r => r.EventId == eventId && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred");

    private Task<Guid?> EventIdAsync(string slug, CancellationToken ct) =>
        db.Events.Where(e => e.Slug == slug).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);

    private Task<CampGroup?> FindAsync(string slug, Guid id, CancellationToken ct) =>
        db.CampGroups.FirstOrDefaultAsync(g => g.Id == id && g.Event.Slug == slug, ct);

    private static string? Invalid(CampGroupRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return "Bitte einen Namen eingeben.";
        if (req.Name.Trim().Length > CampGroup.MaxNameLength) return $"Der Name ist zu lang (höchstens {CampGroup.MaxNameLength} Zeichen).";
        if (req.Color == null || !ColorPattern().IsMatch(req.Color)) return "Ungültiger Farbcode (erwartet #rrggbb).";
        if (!string.IsNullOrEmpty(req.Symbol) && !SymbolPattern().IsMatch(req.Symbol)) return "Unbekanntes Symbol.";
        return null;
    }

    // \z statt $: $ ließe einen Zeilenumbruch am Ende zu
    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z")]
    private static partial Regex ColorPattern();

    [GeneratedRegex(@"^[a-z0-9_]{1,40}\z")]
    private static partial Regex SymbolPattern();
}

public record CampGroupRequest(string? Name, string? Color, string? Symbol);
public record CampGroupMemberRequest(string? Name, Guid? CampGroupId);
public record RegistrationCampGroupRequest(Guid? CampGroupId);
public record ImportGroupsRequest(bool Overwrite);
