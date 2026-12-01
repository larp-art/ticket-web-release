using System.Security.Claims;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Zwei-Faktor-Anmeldung im eigenen Konto (Mein Konto → Zwei-Faktor-Anmeldung). Einschalten, Wechseln und Abschalten verlangen
/// das aktuelle Passwort — wer nur kurz an ein Anmeldetoken kommt, soll weder eine eigene App eintragen noch den Schutz entfernen
/// können. Jede Änderung rotiert den SecurityStamp (andere Sitzungen werden abgemeldet); die Antwort enthält deshalb ein neues
/// Token. Über jede Änderung geht ein Hinweis an die eigene Adresse.
/// </summary>
[ApiController]
[Route("api/auth/two-factor")]
[Authorize]
public class TwoFactorController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    TwoFactorService twoFactor,
    AuthTokenService tokens,
    AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        var active = TwoFactorService.IsActive(user);
        return Ok(new
        {
            enabled = active,
            method = active ? user.TwoFactorMethod : null,
            required = await twoFactor.IsRequiredAsync(user, ct),
            recoveryCodesLeft = active ? await twoFactor.RecoveryCodesLeftAsync(user) : 0,
            email = EmailChangeMail.Mask(user.Email ?? ""),
            devices = (await twoFactor.ListDevicesAsync(user.Id, ct))
                .Select(d => new { d.Id, d.Label, d.CreatedAt, d.LastUsedAt, d.ExpiresAt }),
        });
    }

    /// <summary>Schritt 1 "App": neuen Schlüssel erzeugen, als QR-Code und zum Abtippen. Aktiv erst nach app/confirm.</summary>
    [HttpPost("app/start")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> StartApp([FromBody] PasswordConfirmRequest request)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        if (await CheckPasswordAsync(user, request.CurrentPassword) is { } fail) return fail;

        var (secret, uri) = await twoFactor.StartAppSetupAsync(user, await SiteNameAsync());
        return Ok(new { secret = Base32.Grouped(secret), uri, qrSvg = TicketCodeRenderer.QrSvg(uri) });
    }

    /// <summary>Schritt 2 "App": ersten Code aus der App eingeben. Gibt Wiederherstellungscodes und ein neues Token zurück.</summary>
    [HttpPost("app/confirm")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ConfirmApp([FromBody] CodeRequest request)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        if (!await twoFactor.ConfirmAppAsync(user, request.Code))
            return BadRequest(new { code = "wrongCode", error = "Der Code stimmt nicht. Prüfe, ob die Uhrzeit auf dem Handy stimmt." });
        return Ok(await EnabledResultAsync(user, "Für dein Konto ist jetzt die Anmeldung mit Code aus einer Authenticator-App eingeschaltet."));
    }

    /// <summary>Schritt 1 "E-Mail": Bestätigungscode an die eigene Adresse.</summary>
    [HttpPost("email/start")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> StartEmail([FromBody] PasswordConfirmRequest request)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        if (await CheckPasswordAsync(user, request.CurrentPassword) is { } fail) return fail;

        if (!await twoFactor.SendEmailSetupCodeAsync(user, await SiteNameAsync())) return MailFailed.Result();
        return Ok(new { email = EmailChangeMail.Mask(user.Email ?? "") });
    }

    [HttpPost("email/confirm")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ConfirmEmail([FromBody] CodeRequest request)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        if (!await twoFactor.ConfirmEmailAsync(user, request.Code))
            return BadRequest(new { code = "wrongCode", error = "Der Code stimmt nicht oder ist abgelaufen." });
        return Ok(await EnabledResultAsync(user, "Für dein Konto ist jetzt die Anmeldung mit Code per E-Mail eingeschaltet."));
    }

    /// <summary>Neue Wiederherstellungscodes; die bisherigen gelten danach nicht mehr.</summary>
    [HttpPost("recovery-codes")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> NewRecoveryCodes([FromBody] PasswordConfirmRequest request)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        if (!TwoFactorService.IsActive(user)) return Conflict(new { code = "notEnabled", error = "Die Zwei-Faktor-Anmeldung ist nicht eingeschaltet." });
        if (await CheckPasswordAsync(user, request.CurrentPassword) is { } fail) return fail;

        var codes = await twoFactor.NewRecoveryCodesAsync(user);
        await twoFactor.SendNoticeAsync(user, "Für dein Konto wurden neue Wiederherstellungscodes erzeugt. Die bisherigen gelten nicht mehr.", await SiteNameAsync());
        return Ok(new { recoveryCodes = codes });
    }

    [HttpPost("disable")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Disable([FromBody] PasswordConfirmRequest request, CancellationToken ct)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        if (await twoFactor.IsRequiredAsync(user, ct))
            return Conflict(new { code = "required", error = "Für deine Rolle ist die Zwei-Faktor-Anmeldung Pflicht. Du kannst die Methode wechseln, aber nicht abschalten." });
        if (await CheckPasswordAsync(user, request.CurrentPassword) is { } fail) return fail;

        var wasActive = TwoFactorService.IsActive(user);
        await twoFactor.DisableAsync(user, ct);
        if (wasActive) await twoFactor.SendNoticeAsync(user, "Für dein Konto wurde die Zwei-Faktor-Anmeldung abgeschaltet.", await SiteNameAsync());
        return Ok(new { token = await tokens.IssueAsync(user) });
    }

    /// <summary>Alle gemerkten Geräte vergessen — dort wird beim nächsten Login wieder der Code verlangt.</summary>
    [HttpDelete("devices")]
    public async Task<IActionResult> ForgetDevices(CancellationToken ct)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        await twoFactor.ForgetDevicesAsync(user.Id, ct);
        return NoContent();
    }

    [HttpDelete("devices/{id:guid}")]
    public async Task<IActionResult> ForgetDevice(Guid id, CancellationToken ct)
    {
        var user = await CurrentUserAsync();
        if (user == null) return Unauthorized();
        return await twoFactor.ForgetDeviceAsync(user.Id, id, ct) ? NoContent() : NotFound();
    }

    async Task<object> EnabledResultAsync(ApplicationUser user, string notice)
    {
        var codes = await twoFactor.NewRecoveryCodesAsync(user);
        await twoFactor.SendNoticeAsync(user, notice, await SiteNameAsync());
        return new { token = await tokens.IssueAsync(user), recoveryCodes = codes };
    }

    async Task<IActionResult?> CheckPasswordAsync(ApplicationUser user, string? password)
    {
        if (string.IsNullOrEmpty(password))
            return BadRequest(new { code = "wrongPassword", error = "Bitte das aktuelle Passwort eingeben." });
        // Über SignInManager, damit falsche Passwörter gegen die Kontosperre zählen (wie ChangePassword).
        var result = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        return result.Succeeded ? null : BadRequest(new { code = "wrongPassword", error = "Das aktuelle Passwort ist falsch." });
    }

    async Task<ApplicationUser?> CurrentUserAsync() =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? await userManager.FindByIdAsync(id.ToString()) : null;

    async Task<string> SiteNameAsync() => SiteName(await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync());

    /// <summary>Name der Seite für die Authenticator-App und die Mails: Seitenname aus dem Design, sonst "Larp-Art".</summary>
    public static string SiteName(SiteSettings? settings) =>
        string.IsNullOrWhiteSpace(settings?.SiteName) ? "Larp-Art" : settings.SiteName!.Trim();
}

public record PasswordConfirmRequest(string? CurrentPassword);
public record CodeRequest(string? Code);
