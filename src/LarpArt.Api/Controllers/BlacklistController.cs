using System.Security.Claims;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

// Blacklist der Orga: Pflege nur Admin. Wer darauf steht, merkt bei der Anmeldung nichts; die Markierung
// "Blacklist prüfen!" entsteht beim Lesen des Ticketkontingents (RegistrationsController.GetAll).
[ApiController]
[Route("api/blacklist")]
[Authorize(Roles = "Admin")]
public class BlacklistController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var entries = await db.BlacklistEntries.AsNoTracking()
            .OrderBy(e => e.LastName).ThenBy(e => e.FirstName)
            .ToListAsync(ct);

        // Treffer über alle Veranstaltungen (ohne gelöschte Anmeldungen), neueste Veranstaltung zuerst
        var hits = new Dictionary<Guid, List<object>>();
        if (entries.Count > 0)
        {
            var regs = await db.Registrations.AsNoTracking()
                .Where(r => !r.IsDeleted)
                .Select(r => new
                {
                    r.Id, r.FirstName, r.LastName, r.Email, r.BirthDate, r.Status, r.CreatedAt,
                    EventTitle = r.Event.Title, EventSlug = r.Event.Slug, EventStart = r.Event.StartDate,
                })
                .ToListAsync(ct);
            foreach (var r in regs.OrderByDescending(r => r.EventStart).ThenBy(r => r.LastName))
            {
                var m = BlacklistMatcher.Match(entries, r.FirstName, r.LastName, r.Email, r.BirthDate);
                if (m == null) continue;
                if (!hits.TryGetValue(m.EntryId, out var list)) hits[m.EntryId] = list = [];
                list.Add(new
                {
                    RegistrationId = r.Id, r.FirstName, r.LastName, r.Status, r.CreatedAt,
                    r.EventTitle, r.EventSlug, r.EventStart, m.Kind,
                });
            }
        }

        return Ok(entries.Select(e => new
        {
            e.Id, e.FirstName, e.LastName, e.Email, e.BirthDate, e.Reason,
            e.CreatedAt, e.CreatedBy, e.UpdatedAt, e.UpdatedBy,
            Matches = hits.TryGetValue(e.Id, out var list) ? list : [],
        }));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] BlacklistEntryRequest request, CancellationToken ct)
    {
        var error = Validate(request);
        if (error != null) return BadRequest(new { message = error });

        var duplicate = await FindDuplicateAsync(request, null, ct);
        if (duplicate != null)
            return Conflict(new { message = L.T("admin.blacklist.duplicate"), existingId = duplicate.Id });

        var entry = new BlacklistEntry { CreatedBy = Actor() };
        Apply(entry, request);
        db.BlacklistEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { entry.Id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] BlacklistEntryRequest request, CancellationToken ct)
    {
        var entry = await db.BlacklistEntries.FindAsync([id], ct);
        if (entry == null) return NotFound();
        var error = Validate(request);
        if (error != null) return BadRequest(new { message = error });

        var duplicate = await FindDuplicateAsync(request, id, ct);
        if (duplicate != null)
            return Conflict(new { message = L.T("admin.blacklist.duplicate"), existingId = duplicate.Id });

        Apply(entry, request);
        entry.UpdatedAt = DateTime.UtcNow;
        entry.UpdatedBy = Actor();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var entry = await db.BlacklistEntries.FindAsync([id], ct);
        if (entry == null) return NotFound();
        db.BlacklistEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    public static string? Validate(BlacklistEntryRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.FirstName) || string.IsNullOrWhiteSpace(r.LastName))
            return L.T("admin.blacklist.nameRequired");
        if (r.FirstName.Trim().Length > 200 || r.LastName.Trim().Length > 200) return L.T("admin.blacklist.nameTooLong");
        if (string.IsNullOrWhiteSpace(r.Reason)) return L.T("admin.blacklist.reasonRequired");
        if (r.Reason.Trim().Length > 2000) return L.T("admin.blacklist.reasonTooLong");
        var mail = r.Email?.Trim();
        if (!string.IsNullOrEmpty(mail) && (mail.Length > 320 || !mail.Contains('@') || mail.Any(char.IsWhiteSpace)))
            return L.T("admin.blacklist.emailInvalid");
        if (r.BirthDate is { } b && (b.Year < 1900 || b.Date > DateTime.UtcNow.Date))
            return L.T("admin.blacklist.birthDateInvalid");
        return null;
    }

    private static void Apply(BlacklistEntry entry, BlacklistEntryRequest r)
    {
        entry.FirstName = r.FirstName!.Trim();
        entry.LastName = r.LastName!.Trim();
        entry.Email = BlacklistMatcher.NormalizeEmail(r.Email);
        entry.BirthDate = r.BirthDate is { } b ? DateTime.SpecifyKind(b.Date, DateTimeKind.Utc) : null;
        entry.Reason = r.Reason!.Trim();
    }

    // Gleiche Person = gleiche E-Mail oder gleicher Name mit gleichem (oder fehlendem) Geburtsdatum
    private async Task<BlacklistEntry?> FindDuplicateAsync(BlacklistEntryRequest r, Guid? exceptId, CancellationToken ct)
    {
        var others = await db.BlacklistEntries.AsNoTracking().Where(e => e.Id != exceptId).ToListAsync(ct);
        var first = BlacklistMatcher.NormalizeName(r.FirstName);
        var last = BlacklistMatcher.NormalizeName(r.LastName);
        var mail = BlacklistMatcher.NormalizeEmail(r.Email);
        var birth = r.BirthDate?.Date;
        return others.FirstOrDefault(e =>
            (mail != null && e.Email == mail)
            || (BlacklistMatcher.NormalizeName(e.FirstName) == first && BlacklistMatcher.NormalizeName(e.LastName) == last
                && (birth == null || e.BirthDate == null || e.BirthDate.Value.Date == birth)));
    }

    private string? Actor() => User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name;
}

public class BlacklistEntryRequest
{
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public DateTime? BirthDate { get; set; }
    public string? Reason { get; set; }
}
