using System.Security.Claims;
using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Freigabeliste einer Veranstaltung, für Admins und ihre Eventadmins. Beide wählen Personen aus den vorhandenen Konten (Name und
/// E-Mail-Adresse, siehe <see cref="Candidates"/>). Rollen und den Eintrag des Erstellers ändert nur ein Admin.
/// </summary>
[ApiController]
[Route("api/admin/events/{id:guid}/access")]
[EventAccess(EventRights.Admin, Route = EventRoute.Id)]
public class EventAccessController(AppDbContext db, IPermissionService permissions, UserManager<ApplicationUser> userManager,
    TwoFactorService twoFactor, ILogger<EventAccessController> logger) : ControllerBase
{
    private bool IsAdmin => permissions.IsAdmin(User);
    private Guid? CurrentUserId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    // Konten zur Auswahl: ohne Admins (sie dürfen ohnehin alles) und ohne die, die schon in der Liste stehen
    private IQueryable<ApplicationUser> Candidates(Guid eventId) => db.Users.Where(u =>
        !db.EventAccesses.Any(a => a.EventId == eventId && a.UserId == u.Id)
        && !db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Admin")));

    [HttpGet]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking().Where(e => e.Id == id).Select(e => new { e.CreatedByUserId }).FirstOrDefaultAsync(ct);
        if (ev == null) return NotFound();

        var entries = await db.EventAccesses.AsNoTracking().Where(a => a.EventId == id).ToListAsync(ct);
        var userIds = entries.SelectMany(a => new[] { a.UserId, a.GrantedByUserId }).OfType<Guid>().Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, Name = (u.FirstName + " " + u.LastName).Trim(), u.Email })
            .ToDictionaryAsync(u => u.Id, ct);

        var candidates = await Candidates(id).AsNoTracking()
            .Select(u => new { u.Id, Name = (u.FirstName + " " + u.LastName).Trim(), u.Email }).ToListAsync(ct);

        return Ok(new
        {
            isAdmin = IsAdmin,
            availableUsers = candidates.OrderBy(u => u.Name.Length > 0 ? u.Name : u.Email, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(u => u.Email, StringComparer.OrdinalIgnoreCase),
            entries = entries
                .Select(a => new
                {
                    a.Id, a.UserId, a.RoleName, Rights = EventAccess.Effective(a.Rights), a.CreatedAt,
                    Name = a.UserId is { } userId ? users.GetValueOrDefault(userId)?.Name : null,
                    Email = a.UserId is { } mailId ? users.GetValueOrDefault(mailId)?.Email : null,
                    IsCreator = a.UserId != null && a.UserId == ev.CreatedByUserId,
                    GrantedBy = a.GrantedByUserId is { } by && by != a.UserId ? users.GetValueOrDefault(by)?.Name : null,
                    CanChange = CanChange(a, ev.CreatedByUserId),
                })
                .OrderByDescending(a => a.IsCreator).ThenBy(a => a.RoleName != null).ThenBy(a => a.RoleName ?? a.Name, StringComparer.CurrentCultureIgnoreCase),
            // Nur für Admins: Rollen, die noch nicht in der Liste stehen
            availableRoles = !IsAdmin ? [] : await db.Roles
                .Where(r => r.Name != null && r.Name != "Admin" && !db.EventAccesses.Any(a => a.EventId == id && a.RoleName == r.Name))
                .Select(r => r.Name!).OrderBy(n => n).ToListAsync(ct),
        });
    }

    [HttpPost("users")]
    public async Task<IActionResult> AddUser(Guid id, [FromBody] AddEventUserRequest request, CancellationToken ct)
    {
        if (!await db.Events.AnyAsync(e => e.Id == id, ct)) return NotFound();
        if (Invalid(request.Rights) is { } invalid) return invalid;

        if (await db.EventAccesses.AnyAsync(a => a.EventId == id && a.UserId == request.UserId, ct))
            return Conflict(new { error = "Diese Person steht schon in der Liste.", code = "exists" });
        var user = await Candidates(id).FirstOrDefaultAsync(u => u.Id == request.UserId, ct);
        if (user == null)
            return NotFound(new { error = "Dieses Konto steht nicht mehr zur Auswahl. Bitte wähle noch einmal.", code = "not_available" });

        return await AddAsync(new EventAccess { EventId = id, UserId = user.Id, Rights = EventAccess.Effective(request.Rights) }, user, ct);
    }

    [HttpPost("roles")]
    public async Task<IActionResult> AddRole(Guid id, [FromBody] AddEventRoleRequest request, CancellationToken ct)
    {
        if (!IsAdmin) return Forbid();
        if (!await db.Events.AnyAsync(e => e.Id == id, ct)) return NotFound();
        if (Invalid(request.Rights) is { } invalid) return invalid;

        var role = await db.Roles.Where(r => r.Name == request.RoleName).Select(r => r.Name).FirstOrDefaultAsync(ct);
        if (role == null || role == "Admin") return BadRequest(new { error = "Diese Rolle kann nicht eingetragen werden." });
        if (await db.EventAccesses.AnyAsync(a => a.EventId == id && a.RoleName == role, ct))
            return Conflict(new { error = "Diese Rolle steht schon in der Liste.", code = "exists" });

        return await AddAsync(new EventAccess { EventId = id, RoleName = role, Rights = EventAccess.Effective(request.Rights) }, null, ct);
    }

    [HttpPut("{entryId:guid}")]
    public async Task<IActionResult> Update(Guid id, Guid entryId, [FromBody] UpdateEventAccessRequest request, CancellationToken ct)
    {
        if (Invalid(request.Rights) is { } invalid) return invalid;
        var (entry, error) = await FindAsync(id, entryId, ct);
        if (error != null) return error;

        var before = entry!.Rights;
        entry.Rights = EventAccess.Effective(request.Rights);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Freigabe geändert: Veranstaltung {EventId}, {Target}, {Before} -> {After}, durch {UserId}",
            id, Target(entry), before, entry.Rights, CurrentUserId);
        return NoContent();
    }

    [HttpDelete("{entryId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid entryId, CancellationToken ct)
    {
        var (entry, error) = await FindAsync(id, entryId, ct);
        if (error != null) return error;

        db.EventAccesses.Remove(entry!);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Freigabe entfernt: Veranstaltung {EventId}, {Target}, durch {UserId}", id, Target(entry!), CurrentUserId);
        return NoContent();
    }

    private async Task<IActionResult> AddAsync(EventAccess entry, ApplicationUser? user, CancellationToken ct)
    {
        entry.GrantedByUserId = CurrentUserId;
        db.EventAccesses.Add(entry);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Gleichzeitig doppelt eingetragen (eindeutiger Index)
            return Conflict(new { error = "Dieser Eintrag steht schon in der Liste.", code = "exists" });
        }
        logger.LogInformation("Freigabe erteilt: Veranstaltung {EventId}, {Target}, {Rights}, durch {UserId}",
            entry.EventId, Target(entry), entry.Rights, CurrentUserId);

        // Verlangt die Freigabe einen zweiten Faktor, den das Konto noch nicht hat: alte Anmeldungen beenden, beim nächsten Login
        // muss die Person ihn einrichten
        if (user != null && !TwoFactorService.IsActive(user) && (await twoFactor.RequiredRolesAsync(ct)).Contains(TwoFactorService.EventAccessKey))
            await userManager.UpdateSecurityStampAsync(user);
        return StatusCode(StatusCodes.Status201Created, new { entry.Id });
    }

    private async Task<(EventAccess? Entry, IActionResult? Error)> FindAsync(Guid id, Guid entryId, CancellationToken ct)
    {
        var entry = await db.EventAccesses.FirstOrDefaultAsync(a => a.Id == entryId && a.EventId == id, ct);
        if (entry == null) return (null, NotFound());
        var creatorId = await db.Events.Where(e => e.Id == id).Select(e => e.CreatedByUserId).FirstOrDefaultAsync(ct);
        return CanChange(entry, creatorId) ? (entry, null) : (null, StatusCode(StatusCodes.Status403Forbidden,
            new { error = "Diesen Eintrag kann nur ein Admin ändern.", code = "admin_only" }));
    }

    private bool CanChange(EventAccess entry, Guid? creatorId) =>
        IsAdmin || (entry.UserId != null && entry.UserId != creatorId);

    private BadRequestObjectResult? Invalid(EventRights rights) =>
        rights == EventRights.None || (rights & ~EventRights.All) != 0 ? BadRequest(new { error = "Bitte mindestens ein Recht wählen." }) : null;

    private static string Target(EventAccess entry) => entry.RoleName != null ? $"Rolle {entry.RoleName}" : $"Konto {entry.UserId}";
}

public record AddEventUserRequest(Guid UserId, EventRights Rights);
public record AddEventRoleRequest(string? RoleName, EventRights Rights);
public record UpdateEventAccessRequest(EventRights Rights);
