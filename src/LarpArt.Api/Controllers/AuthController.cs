using LarpArt.Api.Telemetry;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[EnableRateLimiting("auth")]
public class AuthController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IEmailOutboxService emailOutbox,
    AppDbContext db,
    TwoFactorService twoFactor,
    AuthTokenService tokens,
    IConfiguration config,
    TelemetryRecorder telemetry) : ControllerBase
{
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.InviteToken))
            return BadRequest(new { errors = new[] { "Eine Einladung ist erforderlich." } });

        var invite = await db.InvitationTokens
            .FirstOrDefaultAsync(t => t.Token == request.InviteToken.Trim(), ct);

        if (invite == null || invite.UsedAt != null || invite.ExpiresAt < DateTime.UtcNow)
            return BadRequest(new { errors = new[] { "Einladungslink ungültig oder abgelaufen." } });

        if (invite.RestrictToEmail != null &&
            !invite.RestrictToEmail.Equals(request.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { errors = new[] { "Diese Einladung ist für eine andere E-Mail-Adresse." } });

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = request.Email.Trim().ToLowerInvariant(),
            Email = request.Email.Trim().ToLowerInvariant(),
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
        };

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors.Select(e => e.Description) });

        invite.UsedAt = DateTime.UtcNow;
        invite.UsedByEmail = user.Email;
        await db.SaveChangesAsync(ct);

        return Ok(new { message = "Registrierung erfolgreich." });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var user = await FindByEmailOrGmailVariantAsync(request.Email.Trim());

        // Dieselbe Antwort für unbekannte Adresse, falsches Passwort und gesperrtes Konto: Unbekannte Adressen werden
        // nie gesperrt, eine eigene Meldung für die Sperre würde also verraten, dass es das Konto gibt.
        const string loginFailed = "Falsche Zugangsdaten oder Konto gesperrt. Wenn du sicher bist, dass das Konto existiert, wende dich an den Seitenbetreiber.";
        if (user == null)
        {
            telemetry.Count(TelemetryKeys.LoginFehlversuch);
            return Unauthorized(new { error = loginFailed });
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            telemetry.Count(TelemetryKeys.LoginFehlversuch);
            return Unauthorized(new { error = loginFailed });
        }

        // Zweiter Faktor: Noch kein Anmeldetoken, sondern eine Kennung für den zweiten Schritt (LoginTwoFactor). Ein
        // gemerktes Gerät (Häkchen "30 Tage merken") überspringt ihn.
        if (TwoFactorService.IsActive(user) && !await twoFactor.IsTrustedDeviceAsync(user, request.DeviceToken, ct))
        {
            var (challenge, codeMailFailed) = await twoFactor.StartLoginAsync(user, await SiteNameAsync());
            return Ok(new
            {
                twoFactorRequired = true,
                challenge,
                method = user.TwoFactorMethod,
                // Kein Abbruch: Code erneut anfordern oder mit einem Wiederherstellungscode anmelden geht trotzdem
                codeMailFailed,
                email = user.TwoFactorMethod == TwoFactorService.MethodEmail ? EmailChangeMail.Mask(user.Email!) : null,
            });
        }

        telemetry.Count(TelemetryKeys.LoginErfolgreich);
        return Ok(await LoginResultAsync(user, deviceToken: null));
    }

    /// <summary>Zweiter Schritt der Anmeldung: 6-stelliger Code aus der App bzw. der Mail oder ein Wiederherstellungscode.</summary>
    [HttpPost("login/two-factor")]
    public async Task<IActionResult> LoginTwoFactor([FromBody] TwoFactorLoginRequest request, CancellationToken ct)
    {
        var (result, user, usedRecoveryCode) = await twoFactor.VerifyLoginAsync(request.Challenge, request.Code);
        if (result is TwoFactorService.VerifyResult.WrongCode or TwoFactorService.VerifyResult.LockedOut)
            telemetry.Count(TelemetryKeys.LoginFehlversuch);
        switch (result)
        {
            case TwoFactorService.VerifyResult.WrongCode:
                return BadRequest(new { code = "wrongCode", error = "Der Code stimmt nicht." });
            case TwoFactorService.VerifyResult.Expired:
                return BadRequest(new { code = "expired", error = "Die Anmeldung ist abgelaufen. Bitte melde dich neu an." });
            case TwoFactorService.VerifyResult.LockedOut:
                return Unauthorized(new { code = "lockedOut", error = "Zu viele falsche Codes. Das Konto ist für 15 Minuten gesperrt." });
        }

        string? deviceToken = null;
        if (request.RememberDevice)
            deviceToken = await twoFactor.TrustDeviceAsync(user!, request.DeviceLabel ?? TwoFactorService.DescribeUserAgent(Request.Headers.UserAgent), ct);

        int? recoveryCodesLeft = null;
        if (usedRecoveryCode)
        {
            recoveryCodesLeft = await twoFactor.RecoveryCodesLeftAsync(user!);
            await twoFactor.SendNoticeAsync(user!, $"Bei deiner Anmeldung wurde ein Wiederherstellungscode verwendet. Es sind noch {recoveryCodesLeft} übrig.",
                await SiteNameAsync());
        }

        telemetry.Count(TelemetryKeys.LoginErfolgreich);
        var login = await LoginResultAsync(user!, deviceToken);
        return Ok(new { login.Token, login.RequiresPasswordChange, login.RequiresTwoFactorSetup, login.DeviceToken, recoveryCodesLeft });
    }

    /// <summary>Anmeldecode erneut per Mail schicken (frühestens nach 30 Sekunden, höchstens dreimal je Anmeldung).</summary>
    [HttpPost("login/two-factor/resend")]
    public async Task<IActionResult> ResendTwoFactorCode([FromBody] TwoFactorResendRequest request) =>
        await twoFactor.ResendLoginCodeAsync(request.Challenge, await SiteNameAsync()) switch
        {
            TwoFactorService.ResendResult.Sent => NoContent(),
            TwoFactorService.ResendResult.MailFailed => MailFailed.Result(),
            _ => BadRequest(new { code = "resendNotPossible", error = "Der Code kann gerade nicht erneut geschickt werden." }),
        };

    async Task<LoginResult> LoginResultAsync(ApplicationUser user, string? deviceToken) =>
        new(await tokens.IssueAsync(user), user.MustChangePassword, await tokens.MustSetUpTwoFactorAsync(user), deviceToken);

    record LoginResult(string Token, bool RequiresPasswordChange, bool RequiresTwoFactorSetup, string? DeviceToken);

    [HttpGet("me")]
    [Microsoft.AspNetCore.Authorization.Authorize]
    // Nicht im "auth"-Kontingent (10/15 min pro IP, gedacht gegen Passwort-Durchprobieren): jede Seite mit Login
    // fragt das eigene Profil ab, das hat sonst nach wenigen Klicks auch den Login mit 429 blockiert.
    [DisableRateLimiting]
    public async Task<IActionResult> Me()
    {
        var email = User.FindFirst(ClaimTypes.Email)?.Value;
        var user = await userManager.FindByEmailAsync(email!);
        if (user == null) return Unauthorized();

        var roles = await userManager.GetRolesAsync(user);
        return Ok(new { user.Id, user.Email, user.FirstName, user.LastName, user.CreatedAt, Roles = roles });
    }

    [HttpPut("me")]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public async Task<IActionResult> UpdateMe([FromBody] UpdateProfileRequest request)
    {
        var currentEmail = User.FindFirst(ClaimTypes.Email)?.Value;
        var user = await userManager.FindByEmailAsync(currentEmail!);
        if (user == null) return Unauthorized();

        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();
        var newEmail = request.Email?.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || string.IsNullOrWhiteSpace(newEmail))
            return BadRequest(new { errors = new[] { "Vorname, Nachname und E-Mail sind Pflichtfelder." } });

        // Eine neue Adresse wird NICHT sofort gesetzt: aktuelles Passwort nötig, dann Bestätigungslink an
        // die neue Adresse (ConfirmEmailChange), Hinweis an die bisherige — siehe EmailChangeMail.
        string? pendingEmail = null;
        if (!newEmail.Equals(user.Email, StringComparison.OrdinalIgnoreCase))
        {
            if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(newEmail))
                return BadRequest(new { errors = new[] { "Bitte eine gültige E-Mail-Adresse eingeben." } });
            if (string.IsNullOrEmpty(request.CurrentPassword))
                return BadRequest(new { errors = new[] { "Zum Ändern der E-Mail-Adresse bitte das aktuelle Passwort eingeben." } });

            // Über SignInManager, damit falsche Passwörter gegen den Lockout zählen (wie ChangePassword).
            var signInResult = await signInManager.CheckPasswordSignInAsync(user, request.CurrentPassword, lockoutOnFailure: true);
            if (!signInResult.Succeeded)
                return BadRequest(new { errors = new[] { "Aktuelles Passwort ist falsch." } });

            if (await EmailOrUserNameTakenAsync(newEmail, user.Id))
                return Conflict(new { error = "Diese E-Mail-Adresse wird bereits verwendet." });

            pendingEmail = newEmail;
        }

        user.FirstName = firstName;
        user.LastName = lastName;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors.Select(e => e.Description) });

        var mailFailed = false;
        if (pendingEmail != null)
        {
            var changeToken = await userManager.GenerateChangeEmailTokenAsync(user, pendingEmail);
            var link = EmailChangeMail.BuildConfirmLink(await SiteUrlAsync(), user.Id, pendingEmail, changeToken);
            if (await emailOutbox.QueueAsync(pendingEmail, "Neue E-Mail-Adresse bestätigen", EmailChangeMail.BuildConfirmHtml(user.FirstName, link),
                $"E-Mail-Änderung — {user.FirstName} {user.LastName}", sendImmediately: true, noResend: true) == null)
                await emailOutbox.QueueAsync(user.Email!, "Änderung deiner E-Mail-Adresse", EmailChangeMail.BuildNoticeHtml(user.FirstName, pendingEmail),
                    $"E-Mail-Änderung (Hinweis) — {user.FirstName} {user.LastName}", sendImmediately: true);
            else
                // Der Name ist gespeichert, nur die neue Adresse lässt sich ohne Bestätigungslink nicht übernehmen
                (mailFailed, pendingEmail) = (true, null);
        }

        var newToken = await tokens.IssueAsync(user);
        return Ok(new { token = newToken, pendingEmail, mailFailed });
    }

    /// <summary>Zweiter Schritt der Adressänderung (Link aus der Mail an die neue Adresse). Ohne Login
    /// erreichbar, weil der Link oft auf einem anderen Gerät geöffnet wird — der ChangeEmail-Token ist an
    /// Konto, neue Adresse und SecurityStamp gebunden. ChangeEmailAsync rotiert den SecurityStamp, damit
    /// werden alle bestehenden Sitzungen abgemeldet.</summary>
    [HttpPost("confirm-email-change")]
    public async Task<IActionResult> ConfirmEmailChange([FromBody] ConfirmEmailChangeRequest request)
    {
        var invalid = BadRequest(new { error = "Der Bestätigungslink ist ungültig oder abgelaufen." });
        var user = await userManager.FindByIdAsync(request.UserId.ToString());
        var newEmail = request.Email?.Trim().ToLowerInvariant();
        if (user == null || string.IsNullOrEmpty(newEmail) || string.IsNullOrEmpty(request.Token))
            return invalid;

        // Erneut prüfen: zwischen Anforderung und Bestätigung kann sich jemand mit der Adresse registriert haben.
        if (await EmailOrUserNameTakenAsync(newEmail, user.Id))
            return Conflict(new { error = "Diese E-Mail-Adresse wird inzwischen von einem anderen Konto verwendet." });

        var result = await userManager.ChangeEmailAsync(user, newEmail, request.Token);
        if (!result.Succeeded) return invalid;

        var userNameResult = await userManager.SetUserNameAsync(user, newEmail);
        if (!userNameResult.Succeeded)
            return BadRequest(new { errors = userNameResult.Errors.Select(e => e.Description) });

        return Ok(new { message = "Deine E-Mail-Adresse wurde geändert. Bitte melde dich mit der neuen Adresse an." });
    }

    /// <summary>Adresse ist schon als E-Mail ODER als Benutzername (UserName = E-Mail, siehe Register)
    /// eines anderen Kontos vergeben. FindBy* vergleichen normalisiert, fangen also auch Unicode-Doppelgänger.</summary>
    private async Task<bool> EmailOrUserNameTakenAsync(string email, Guid ownId)
    {
        var byEmail = await userManager.FindByEmailAsync(email);
        if (byEmail != null && byEmail.Id != ownId) return true;
        var byName = await userManager.FindByNameAsync(email);
        return byName != null && byName.Id != ownId;
    }

    [HttpPost("change-password")]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var email = User.FindFirst(ClaimTypes.Email)?.Value;
        var user = await userManager.FindByEmailAsync(email!);
        if (user == null) return Unauthorized();

        // Über SignInManager statt direkt UserManager.ChangePasswordAsync — nur so zählt ein
        // falsches aktuelles Passwort gegen den Account-Lockout (5 Fehlversuche/15 Min).
        // ChangePasswordAsync prüft das Passwort zwar auch, aber ohne Lockout-Buchführung.
        var signInResult = await signInManager.CheckPasswordSignInAsync(user, request.CurrentPassword, lockoutOnFailure: true);
        if (!signInResult.Succeeded)
            return BadRequest(new { errors = new[] { "Aktuelles Passwort ist falsch." } });

        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors.Select(e => e.Description) });

        user.MustChangePassword = false;
        await userManager.UpdateAsync(user);

        var newToken = await tokens.IssueAsync(user);
        return Ok(new { token = newToken });
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        telemetry.Count(TelemetryKeys.PasswortResetAngefordert);
        var user = await FindByEmailOrGmailVariantAsync(request.Email.Trim());
        // Mail und Link IMMER an/mit der gespeicherten Adresse (user.Email), nie an request.Email —
        // FindByEmailAsync vergleicht Unicode-normalisiert, siehe PasswordResetMail.
        if (user != null && !string.IsNullOrWhiteSpace(user.Email))
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var resetLink = PasswordResetMail.BuildResetLink(await SiteUrlAsync(), user.Email, token);

            var html = $"""
                <p>Hallo {System.Net.WebUtility.HtmlEncode(user.FirstName)},</p>
                <p>du hast eine Passwortzurücksetzung angefordert. Klicke auf den folgenden Link:</p>
                <p><a href="{resetLink}">{resetLink}</a></p>
                <p>Der Link ist 1 Stunde gültig. Falls du diese Anfrage nicht gestellt hast, ignoriere diese E-Mail.</p>
                """;

            // Kein konfigurierbares E-Mail-Rule mehr (war "PasswordReset") — ein Admin, der das
            // in Einstellungen -> E-Mail-Konfiguration versehentlich deaktiviert, hätte sonst
            // alle Nutzer ohne jede Fehlermeldung von der Passwort-Selbsthilfe ausgesperrt (die
            // Antwort hier ist immer die gleiche generische Meldung, egal ob ein Konto existiert
            // oder die Mail verschickt wurde). Wird deshalb immer sofort verschickt; ein Versandfehler steht nur im Server-Log.
            await emailOutbox.QueueAsync(user.Email, "Passwort zurücksetzen", html, $"Passwort-Reset — {user.FirstName} {user.LastName}", sendImmediately: true, noResend: true);
        }

        return Ok(new { message = "Falls ein Konto mit dieser E-Mail existiert, wurde eine E-Mail gesendet." });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        // Zusätzlich exakter (ordinaler) Abgleich mit der gespeicherten Adresse — eine nur per
        // Unicode-Normalisierung "gleiche" Adresse wird abgelehnt, siehe PasswordResetMail.
        if (user == null || !PasswordResetMail.MatchesStoredEmail(request.Email, user.Email))
            return BadRequest(new { error = "Ungültiger Link." });

        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors.Select(e => e.Description) });

        telemetry.Count(TelemetryKeys.PasswortResetAbgeschlossen);
        return Ok(new { message = "Passwort wurde erfolgreich zurückgesetzt." });
    }

    // Die eingetippte Adresse hat Vorrang: Gibt es für gmail.com und googlemail.com je ein eigenes Konto,
    // trifft jede Schreibweise nur ihr eigenes.
    private async Task<ApplicationUser?> FindByEmailOrGmailVariantAsync(string email)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user != null) return user;

        var alternate = PasswordResetMail.AlternateGmailAddress(email);
        return alternate == null ? null : await userManager.FindByEmailAsync(alternate);
    }

    // Basis-URL für Links in Mails: Website-URL aus dem Admin-UI, sonst SITE_URL — siehe SiteSettings.ResolveSiteUrl.
    async Task<string> SiteUrlAsync() =>
        SiteSettings.ResolveSiteUrl(await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(), config["Email:SiteUrl"]);

    async Task<string> SiteNameAsync() => TwoFactorController.SiteName(await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync());
}

public record RegisterRequest(string Email, string Password, string FirstName, string LastName, string? InviteToken = null);
/// <param name="DeviceToken">Token eines gemerkten Geräts (Antwort von login/two-factor mit RememberDevice) — überspringt den zweiten Faktor.</param>
public record LoginRequest(string Email, string Password, string? DeviceToken = null);
/// <param name="DeviceLabel">Optional, z. B. von der Check-In-App; sonst aus dem User-Agent.</param>
public record TwoFactorLoginRequest(string? Challenge, string? Code, bool RememberDevice = false, string? DeviceLabel = null);
public record TwoFactorResendRequest(string? Challenge);
public record ForgotPasswordRequest(string Email);
public record ResetPasswordRequest(string Email, string Token, string NewPassword);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
/// <summary>CurrentPassword ist nur Pflicht, wenn sich Email ändert (siehe AuthController.UpdateMe).</summary>
public record UpdateProfileRequest(string FirstName, string LastName, string Email, string? CurrentPassword = null);
public record ConfirmEmailChangeRequest(Guid UserId, string? Email, string? Token);
