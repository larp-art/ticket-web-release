using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
public class RolesController(
    AppDbContext db,
    RoleManager<IdentityRole<Guid>> roleManager,
    ILogger<RolesController> log) : ControllerBase
{
    [HttpGet("api/roles")]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var identityRoles = roleManager.Roles.Select(r => r.Name!).ToList();
        var roleConfigs = await db.RoleConfigs.ToListAsync(ct);

        var results = new List<object>();
        foreach (var roleName in identityRoles)
        {
            var config = roleConfigs.FirstOrDefault(r => r.RoleName == roleName);
            if (config == null)
            {
                config = new RoleConfig { RoleName = roleName, IsBuiltIn = false };
                db.RoleConfigs.Add(config);
            }
            results.Add(new
            {
                config.Id,
                RoleName = roleName,
                config.Description,
                config.IsBuiltIn,
                config.EventScope,
                config.CanCreateEvents,
                config.CanViewAll,
                config.CanManageAllRegistrations,
                config.CanManageAllApplications,
                config.CanManageAllPayments,
                config.CanManageDistribution,
                config.CanEditLocations,
                config.CanEditEvents,
                config.CanEditPaymentRecipients,
                config.CanEditPages,
                config.CanAccessOrga,
                config.CanManageOrgaFinance,
                config.CanUseCheckInApp,
                config.CanCheckInAll,
                config.CanResolveCheckInConflicts,
                config.CanManageCheckInDevice,
                config.CanManageInfomails,
                config.CanSeeAccessCode,
                config.CanSeeDashboard,
            });
        }
        await db.SaveChangesAsync(ct);
        return Ok(results);
    }

    [HttpPost("api/roles")]
    public async Task<IActionResult> Create([FromBody] CreateRoleRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RoleName))
            return BadRequest("RoleName ist erforderlich.");

        if (await roleManager.RoleExistsAsync(request.RoleName))
            return Conflict("Rolle existiert bereits.");

        var result = await roleManager.CreateAsync(new IdentityRole<Guid>(request.RoleName));
        if (!result.Succeeded)
            return BadRequest(result.Errors);

        var config = new RoleConfig
        {
            RoleName = request.RoleName,
            Description = request.Description,
            IsBuiltIn = false,
        };
        db.RoleConfigs.Add(config);
        await db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new { config.Id, config.RoleName, config.Description, config.IsBuiltIn });
    }

    [HttpPatch("api/roles/{name}")]
    public async Task<IActionResult> Update(string name, [FromBody] UpdateRoleRequest request, CancellationToken ct)
    {
        var config = await db.RoleConfigs.FirstOrDefaultAsync(r => r.RoleName == name, ct);
        if (config == null)
        {
            if (!await roleManager.RoleExistsAsync(name))
                return NotFound();
            config = new RoleConfig { RoleName = name, IsBuiltIn = false };
            db.RoleConfigs.Add(config);
        }

        if (request.EventScope != null)
        {
            if (!EventScopes.IsValid(request.EventScope)) return BadRequest(new { error = "Unbekannte Zuständigkeit." });
            if (string.Equals(name, "Admin", StringComparison.OrdinalIgnoreCase) && request.EventScope != EventScopes.All)
                return BadRequest(new { error = "Die Rolle Admin ist immer für alle Veranstaltungen zuständig." });
            config.EventScope = request.EventScope;
        }
        if (request.CanCreateEvents.HasValue) config.CanCreateEvents = request.CanCreateEvents.Value;
        if (request.Description != null) config.Description = request.Description;
        if (request.CanViewAll.HasValue) config.CanViewAll = request.CanViewAll.Value;
        if (request.CanManageAllRegistrations.HasValue) config.CanManageAllRegistrations = request.CanManageAllRegistrations.Value;
        if (request.CanManageAllApplications.HasValue) config.CanManageAllApplications = request.CanManageAllApplications.Value;
        if (request.CanManageAllPayments.HasValue) config.CanManageAllPayments = request.CanManageAllPayments.Value;
        if (request.CanManageDistribution.HasValue) config.CanManageDistribution = request.CanManageDistribution.Value;
        if (request.CanEditLocations.HasValue) config.CanEditLocations = request.CanEditLocations.Value;
        if (request.CanEditEvents.HasValue) config.CanEditEvents = request.CanEditEvents.Value;
        if (request.CanEditPaymentRecipients.HasValue) config.CanEditPaymentRecipients = request.CanEditPaymentRecipients.Value;
        if (request.CanEditPages.HasValue) config.CanEditPages = request.CanEditPages.Value;
        if (request.CanAccessOrga.HasValue) config.CanAccessOrga = request.CanAccessOrga.Value;
        if (request.CanManageOrgaFinance.HasValue) config.CanManageOrgaFinance = request.CanManageOrgaFinance.Value;
        if (request.CanUseCheckInApp.HasValue) config.CanUseCheckInApp = request.CanUseCheckInApp.Value;
        if (request.CanCheckInAll.HasValue) config.CanCheckInAll = request.CanCheckInAll.Value;
        if (request.CanResolveCheckInConflicts.HasValue) config.CanResolveCheckInConflicts = request.CanResolveCheckInConflicts.Value;
        if (request.CanManageCheckInDevice.HasValue) config.CanManageCheckInDevice = request.CanManageCheckInDevice.Value;
        if (request.CanManageInfomails.HasValue) config.CanManageInfomails = request.CanManageInfomails.Value;
        if (request.CanSeeAccessCode.HasValue) config.CanSeeAccessCode = request.CanSeeAccessCode.Value;
        if (request.CanSeeDashboard.HasValue) config.CanSeeDashboard = request.CanSeeDashboard.Value;

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("api/roles/{name}")]
    public async Task<IActionResult> Delete(string name, CancellationToken ct)
    {
        if (string.Equals(name, "Admin", StringComparison.OrdinalIgnoreCase))
            return BadRequest("Die Admin-Rolle kann nicht gelöscht werden.");

        var role = await roleManager.FindByNameAsync(name);
        if (role == null) return NotFound();

        // Mitglieder vor dem Löschen laden (danach sind die Zuordnungen weg) und ihren SecurityStamp erneuern: Rollen stecken im
        // 7 Tage gültigen Token, die gelöschte Rolle gälte sonst dort weiter (siehe AdminController.RemoveRole). Der neue
        // ConcurrencyStamp verhindert, dass eine gleichzeitige Änderung am Konto den alten SecurityStamp zurückschreibt.
        var members = await db.Users
            .Where(u => db.UserRoles.Any(ur => ur.RoleId == role.Id && ur.UserId == u.Id))
            .ToListAsync(ct);
        foreach (var user in members)
        {
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
        }

        db.RoleConfigs.RemoveRange(await db.RoleConfigs.Where(r => r.RoleName == role.Name).ToListAsync(ct));
        // Sonst bekäme eine später gleich benannte Rolle die alten Rechte und Freigaben
        db.TicketTypePermissions.RemoveRange(await db.TicketTypePermissions.Where(p => p.RoleName == role.Name).ToListAsync(ct));
        db.EventAccesses.RemoveRange(await db.EventAccesses.Where(a => a.RoleName == role.Name).ToListAsync(ct));
        db.Roles.Remove(role);

        // Alles in EINEM SaveChanges (eine Transaktion): Rolle, Rechte, Freigaben und SecurityStamps ganz oder gar nicht.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            log.LogError(ex, "Rolle {Role} konnte nicht gelöscht werden", role.Name);
            return Conflict(new { error = "Die Rolle konnte nicht gelöscht werden, es wurde nichts geändert. Bitte lade die Seite neu und versuche es noch einmal." });
        }
        return NoContent();
    }

    [HttpGet("api/roles/ticket-permissions/{categoryId:guid}")]
    public async Task<IActionResult> GetTicketPermissions(Guid categoryId, CancellationToken ct)
    {
        var roleConfigs = await db.RoleConfigs.ToListAsync(ct);
        var ticketPerms = await db.TicketTypePermissions
            .Where(p => p.CategoryId == categoryId)
            .ToListAsync(ct);

        var results = roleConfigs.Select(rc =>
        {
            var tp = ticketPerms.FirstOrDefault(p => p.RoleName == rc.RoleName);
            return new
            {
                rc.RoleName,
                rc.Description,
                rc.IsBuiltIn,
                Permission = tp == null ? null : (object)new
                {
                    tp.CanView,
                    tp.CanConfirm,
                    tp.CanManageApplications,
                    tp.CanMarkPaid,
                    tp.CanCancel,
                    tp.CanCheckIn,
                    tp.CanDoAll,
                },
            };
        });

        return Ok(results);
    }

    [HttpPut("api/roles/ticket-permissions/{categoryId:guid}")]
    public async Task<IActionResult> SetTicketPermissions(Guid categoryId, [FromBody] List<TicketPermissionEntry> entries, CancellationToken ct)
    {
        await db.TicketTypePermissions
            .Where(p => p.CategoryId == categoryId)
            .ExecuteDeleteAsync(ct);

        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.RoleName)) continue;
            db.TicketTypePermissions.Add(new TicketTypePermission
            {
                Id = Guid.NewGuid(),
                CategoryId = categoryId,
                RoleName = entry.RoleName,
                CanView = entry.CanView,
                CanConfirm = entry.CanConfirm,
                CanManageApplications = entry.CanManageApplications,
                CanMarkPaid = entry.CanMarkPaid,
                CanCancel = entry.CanCancel,
                CanCheckIn = entry.CanCheckIn,
                CanDoAll = entry.CanDoAll,
            });
        }

        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

public record CreateRoleRequest(string RoleName, string? Description);
public record UpdateRoleRequest(
    string? Description,
    bool? CanViewAll,
    bool? CanManageAllRegistrations,
    bool? CanManageAllApplications,
    bool? CanManageAllPayments,
    bool? CanManageDistribution,
    bool? CanEditLocations,
    bool? CanEditEvents,
    bool? CanEditPaymentRecipients,
    bool? CanEditPages,
    bool? CanAccessOrga = null,
    bool? CanManageOrgaFinance = null,
    bool? CanUseCheckInApp = null,
    bool? CanCheckInAll = null,
    bool? CanResolveCheckInConflicts = null,
    bool? CanManageCheckInDevice = null,
    bool? CanManageInfomails = null,
    bool? CanSeeAccessCode = null,
    bool? CanSeeDashboard = null,
    string? EventScope = null,
    bool? CanCreateEvents = null);
public record TicketPermissionEntry(
    string RoleName,
    bool CanView,
    bool CanConfirm,
    bool CanManageApplications,
    bool CanMarkPaid,
    bool CanCancel,
    bool CanDoAll,
    bool CanCheckIn = false);
