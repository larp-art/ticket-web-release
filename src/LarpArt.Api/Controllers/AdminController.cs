using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize]
public class AdminController(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    AppDbContext db,
    IExportService exportService,
    IEmailOutboxService emailOutbox,
    IEmailTemplateService emailTemplates,
    IConfiguration config,
    IWebHostEnvironment env,
    LarpArt.Api.Services.TwoFactorService twoFactor) : ControllerBase
{
    string UploadsDir =>
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads");

    [Authorize(Roles = "Admin")]
    [HttpGet("users")]
    public async Task<IActionResult> GetUsers(CancellationToken ct)
    {
        var users = await db.Users.OrderBy(u => u.LastName).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;

        var result = new List<object>();
        foreach (var user in users)
        {
            var roles = await userManager.GetRolesAsync(user);
            result.Add(new
            {
                user.Id, user.Email, user.FirstName, user.LastName,
                user.CreatedAt, user.UnlimitedTickets,
                TwoFactorMethod = LarpArt.Api.Services.TwoFactorService.IsActive(user) ? user.TwoFactorMethod : null,
                LockedUntil = user.LockoutEnabled && user.LockoutEnd > now ? user.LockoutEnd : null,
                Roles = roles
            });
        }

        return Ok(result);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("users/{userId}/roles")]
    public async Task<IActionResult> AssignRole(Guid userId, [FromBody] RoleRequest request)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user == null) return NotFound();

        if (!await roleManager.RoleExistsAsync(request.Role))
            return BadRequest(new { error = $"Rolle '{request.Role}' existiert nicht." });

        await userManager.AddToRoleAsync(user, request.Role);
        // Rotiert den SecurityStamp, den Program.cs bei jedem Request live gegen die JWT-Claim
        // abgleicht — ohne das würde die neue Rolle erst nach dem nächsten eigenen Login
        // wirksam (Rollen sind fest im Token gebacken).
        await userManager.UpdateSecurityStampAsync(user);
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("users/{userId}/roles/{role}")]
    public async Task<IActionResult> RemoveRole(Guid userId, string role)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user == null) return NotFound();

        if (role == "Admin")
        {
            var admins = await userManager.GetUsersInRoleAsync("Admin");
            if (!admins.Any(a => a.Id != user.Id))
                return BadRequest(new { error = "Das ist der einzige Admin-Account. Weise zuerst einer anderen Person die Admin-Rolle zu." });
        }

        await userManager.RemoveFromRoleAsync(user, role);
        // Siehe Kommentar in AssignRole — erzwingt sofortigen Re-Login statt bis zu 7 Tage
        // Gültigkeit des alten Tokens mit der entzogenen Rolle.
        await userManager.UpdateSecurityStampAsync(user);
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("users/{userId}/unlimited-tickets")]
    public async Task<IActionResult> SetUnlimitedTickets(Guid userId, [FromBody] UnlimitedTicketsRequest request)
    {
        var user = await db.Users.FindAsync(userId);
        if (user == null) return NotFound();

        user.UnlimitedTickets = request.Enabled;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("users/{userId}/unlock")]
    public async Task<IActionResult> UnlockUser(Guid userId)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user == null) return NotFound();

        if (user.LockoutEnabled) await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        return NoContent();
    }

    /// <summary>
    /// Zwei-Faktor-Anmeldung eines Kontos zurücksetzen, z. B. wenn das Handy weg ist und keine Wiederherstellungscodes mehr da
    /// sind. Danach reicht wieder das Passwort; ist 2FA für eine Rolle des Kontos Pflicht, muss es beim nächsten Login neu
    /// eingerichtet werden. Die Person bekommt einen Hinweis per Mail.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost("users/{userId}/two-factor/reset")]
    public async Task<IActionResult> ResetTwoFactor(Guid userId, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user == null) return NotFound();
        if (!LarpArt.Api.Services.TwoFactorService.IsActive(user)) return NoContent();

        await twoFactor.DisableAsync(user, ct);
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        await twoFactor.SendNoticeAsync(user, "Ein Admin hat die Zwei-Faktor-Anmeldung deines Kontos zurückgesetzt. Du kannst sie unter „Mein Konto“ neu einrichten.",
            TwoFactorController.SiteName(settings));
        return NoContent();
    }

    // Löscht nur das Benutzerkonto (inkl. Rollen/Logins/Tokens per Identity-Cascade).
    // Anmeldungen (Registration) hängen an der E-Mail, nicht am Konto, und bleiben erhalten.
    // Bestellungen/Ticket-Bewerbungen referenzieren das Konto per UserId ohne Fremdschlüssel —
    // Konten mit solchen Datensätzen werden abgelehnt, statt verwaiste Buchungsdaten zu erzeugen.
    // Bereits ausgestellte Tokens des gelöschten Kontos scheitern sofort an der
    // SecurityStamp-Prüfung in Program.cs (Nutzer nicht mehr gefunden).
    [Authorize(Roles = "Admin")]
    [HttpDelete("users/{userId}")]
    public async Task<IActionResult> DeleteUser(Guid userId, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user == null) return NotFound();

        if (User.FindFirstValue(ClaimTypes.NameIdentifier) == user.Id.ToString())
            return BadRequest(new { error = "Du kannst dein eigenes Konto nicht löschen." });

        if (await userManager.IsInRoleAsync(user, "Admin"))
        {
            var admins = await userManager.GetUsersInRoleAsync("Admin");
            if (!admins.Any(a => a.Id != user.Id))
                return BadRequest(new { error = "Das ist der einzige Admin-Account und kann nicht gelöscht werden." });
        }

        var orderCount = await db.Orders.CountAsync(o => o.UserId == user.Id, ct);
        var applicationCount = await db.TicketApplications.CountAsync(a => a.UserId == user.Id, ct);
        if (orderCount > 0 || applicationCount > 0)
            return BadRequest(new { error = $"Das Konto hat {orderCount} Bestellung(en) und {applicationCount} Ticket-Bewerbung(en) und kann deshalb nicht gelöscht werden." });

        var result = await userManager.DeleteAsync(user);
        if (!result.Succeeded)
            return BadRequest(new { error = string.Join(" ", result.Errors.Select(e => e.Description)) });

        return NoContent();
    }

    [Authorize(Roles = "Admin,Kassenwart,Ticketverwaltung")]
    [HttpGet("exports/users")]
    public async Task<IActionResult> ExportUsers(CancellationToken ct)
    {
        var bytes = await exportService.ExportUsersToExcelAsync(ct);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "benutzer.xlsx");
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("roles")]
    public IActionResult GetRoles()
    {
        var roles = roleManager.Roles.Select(r => r.Name).ToList();
        return Ok(roles);
    }

    // ── Einladungen ────────────────────────────────────────────────────────────

    [Authorize(Roles = "Admin")]
    [HttpGet("invitations")]
    public async Task<IActionResult> GetInvitations(CancellationToken ct)
    {
        var items = await db.InvitationTokens
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new
            {
                t.Id, t.Token, t.RestrictToEmail,
                t.CreatedByEmail, t.CreatedAt, t.ExpiresAt,
                t.UsedAt, t.UsedByEmail,
                IsExpired = t.ExpiresAt < DateTime.UtcNow,
            })
            .ToListAsync(ct);
        return Ok(items);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("invitations")]
    public async Task<IActionResult> CreateInvitation([FromBody] CreateInvitationRequest request, CancellationToken ct)
    {
        var creatorEmail = User.FindFirst(ClaimTypes.Email)?.Value ?? "unknown";
        var token = new InvitationToken
        {
            Id = Guid.NewGuid(),
            Token = Guid.NewGuid().ToString("N"),
            RestrictToEmail = string.IsNullOrWhiteSpace(request.RestrictToEmail) ? null : request.RestrictToEmail.Trim().ToLowerInvariant(),
            CreatedByEmail = creatorEmail,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(request.ValidDays > 0 ? request.ValidDays : 14),
        };
        db.InvitationTokens.Add(token);
        await db.SaveChangesAsync(ct);

        var emailSent = false;
        if (token.RestrictToEmail != null)
        {
            var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
            var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
            var invitationUrl = $"{siteUrl}/register?invite={token.Token}";
            var emailContent = emailTemplates.UserInvitationEmail(invitationUrl, token.ExpiresAt, creatorEmail);
            await emailOutbox.QueueAsync(token.RestrictToEmail, emailContent.Subject, emailContent.HtmlBody, "user-invitation", sendImmediately: true, ct: ct);
            emailSent = true;
        }

        return StatusCode(StatusCodes.Status201Created, new { token.Id, token.Token, token.ExpiresAt, EmailSent = emailSent });
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("invitations/{id}")]
    public async Task<IActionResult> RevokeInvitation(Guid id, CancellationToken ct)
    {
        var token = await db.InvitationTokens.FindAsync([id], ct);
        if (token == null) return NotFound();
        db.InvitationTokens.Remove(token);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Bild-Optimierung ───────────────────────────────────────────────────────

    [Authorize(Roles = "Admin")]
    [HttpPost("optimize-images")]
    public async Task<IActionResult> OptimizeExistingImages(CancellationToken ct)
    {
        if (!Directory.Exists(UploadsDir))
            return Ok(new { processed = 0, skipped = 0, errors = Array.Empty<string>() });

        var files = Directory.GetFiles(UploadsDir, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
            .ToList();

        int processed = 0, skipped = 0;
        var errors = new List<string>();

        foreach (var file in files)
        {
            if (ct.IsCancellationRequested) break;
            var ext = Path.GetExtension(file);
            if (!ImageOptimizer.ShouldOptimize(ext))
            {
                skipped++;
                continue;
            }
            try
            {
                byte[] optimized;
                await using (var input = System.IO.File.OpenRead(file))
                {
                    var result = await ImageOptimizer.OptimizeAsync(input, ext, ct);
                    using var ms = new MemoryStream();
                    await result.Stream.CopyToAsync(ms, ct);
                    optimized = ms.ToArray();
                }
                await System.IO.File.WriteAllBytesAsync(file, optimized, ct);
                processed++;
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        return Ok(new { processed, skipped, errors });
    }
}

public record RoleRequest(string Role);
public record UnlimitedTicketsRequest(bool Enabled);
public record CreateInvitationRequest(string? RestrictToEmail = null, int ValidDays = 14);
