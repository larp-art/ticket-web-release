using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>
/// Zwei-Faktor-Anmeldung: Einmalcode aus einer Authenticator-App ("app") oder Code per Mail ("email"), dazu
/// Wiederherstellungscodes und "Gerät 30 Tage merken". Ablauf beim Login (AuthController):
/// 1. Passwort richtig, 2FA an, kein gemerktes Gerät → <see cref="StartLoginAsync"/> legt eine kurzlebige Anmeldung im
///    Speicher an und gibt deren Kennung zurück (bei "email" geht der Code sofort raus). Noch kein Anmeldetoken.
/// 2. <see cref="VerifyLoginAsync"/> prüft Code bzw. Wiederherstellungscode; erst dann stellt AuthController das Token aus.
/// Falsche Codes zählen wie falsche Passwörter gegen die Kontosperre (5 Fehlversuche, 15 Minuten).
///
/// Ablage: Der App-Schlüssel liegt per DataProtection verschlüsselt in AspNetUserTokens (wie das SMTP-Passwort), die
/// Wiederherstellungscodes nur als SHA-256-Hash — sie funktionieren also auch dann noch, wenn die DataProtection-Schlüssel
/// verloren gehen. Gemerkte Geräte stehen in <see cref="TrustedDevice"/>, ebenfalls nur als Hash.
/// </summary>
public class TwoFactorService(
    UserManager<ApplicationUser> userManager,
    AppDbContext db,
    IDataProtectionProvider dataProtection,
    IMemoryCache cache,
    IEmailOutboxService emailOutbox,
    TimeProvider time)
{
    public const string MethodApp = "app";
    public const string MethodEmail = "email";
    public static bool IsValidMethod(string? m) => m is MethodApp or MethodEmail;

    public const int RecoveryCodeCount = 10;
    public static readonly TimeSpan TrustedDeviceLifetime = TimeSpan.FromDays(30);
    public const int MaxTrustedDevicesPerUser = 20;
    static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(10);
    static readonly TimeSpan EmailResendDelay = TimeSpan.FromSeconds(30);
    const int MaxAttemptsPerChallenge = 5;
    const int MaxEmailSendsPerChallenge = 3;
    const int MaxFailuresPerUser = 5;
    static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);

    const string TokenProvider = "LarpArt2FA";
    const string KeyName = "AuthenticatorKey";
    const string PendingKeyName = "PendingAuthenticatorKey";
    const string RecoveryName = "RecoveryCodes";
    const string LastStepName = "LastTotpStep";
    const string ProtectorPurpose = "LarpArt.TwoFactor.AuthenticatorKey";
    // Wiederherstellungscodes ohne leicht verwechselbare Zeichen (0/o, 1/l/i).
    const string RecoveryAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    IDataProtector Protector => dataProtection.CreateProtector(ProtectorPurpose);
    DateTimeOffset Now => time.GetUtcNow();

    // ── Status ─────────────────────────────────────────────────────────────────────────────────

    public static bool IsActive(ApplicationUser user) => user.TwoFactorEnabled && IsValidMethod(user.TwoFactorMethod);

    public async Task<IReadOnlyList<string>> RequiredRolesAsync(CancellationToken ct = default)
    {
        var json = await db.SiteSettings.AsNoTracking().Select(s => s.TwoFactorRequiredRolesJson).FirstOrDefaultAsync(ct);
        return ParseRoles(json);
    }

    public static IReadOnlyList<string> ParseRoles(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<string>>(json)?.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList() ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Eintrag in der Liste der Pflicht-Rollen: gilt für alle, denen eine Veranstaltung persönlich freigegeben ist.</summary>
    public const string EventAccessKey = "@EventAccess";

    /// <summary>Muss dieses Konto laut Einstellung einen zweiten Faktor haben (wegen einer seiner Rollen oder einer Freigabe)?</summary>
    public async Task<bool> IsRequiredAsync(ApplicationUser user, CancellationToken ct = default)
    {
        var required = await RequiredRolesAsync(ct);
        if (required.Count == 0) return false;
        var roles = await userManager.GetRolesAsync(user);
        return roles.Any(required.Contains)
            || (required.Contains(EventAccessKey) && await db.EventAccesses.AnyAsync(a => a.UserId == user.Id, ct));
    }

    public async Task<int> RecoveryCodesLeftAsync(ApplicationUser user) => (await LoadRecoveryHashesAsync(user)).Count;

    public Task<int> TrustedDeviceCountAsync(Guid userId, CancellationToken ct = default) =>
        db.TrustedDevices.CountAsync(d => d.UserId == userId && d.ExpiresAt > Now.UtcDateTime, ct);

    // ── Einrichten ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Neuen App-Schlüssel erzeugen (noch nicht aktiv, erst nach <see cref="ConfirmAppAsync"/>).</summary>
    public async Task<(string Secret, string Uri)> StartAppSetupAsync(ApplicationUser user, string issuer)
    {
        var secret = Totp.NewSecret();
        await userManager.SetAuthenticationTokenAsync(user, TokenProvider, PendingKeyName, Protector.Protect(Base32.Encode(secret)));
        return (Base32.Encode(secret), Totp.OtpAuthUri(issuer, user.Email ?? user.UserName ?? "", secret));
    }

    /// <summary>Ersten Code aus der App prüfen und die App als zweiten Faktor einschalten. Ersetzt eine bisherige Methode.</summary>
    public async Task<bool> ConfirmAppAsync(ApplicationUser user, string? code)
    {
        var pending = await userManager.GetAuthenticationTokenAsync(user, TokenProvider, PendingKeyName);
        if (pending == null) return false;
        var secret = Unprotect(pending);
        if (secret == null) return false;
        var step = Totp.Verify(secret, code, Now);
        if (step == null) return false;

        await userManager.SetAuthenticationTokenAsync(user, TokenProvider, KeyName, pending);
        await userManager.RemoveAuthenticationTokenAsync(user, TokenProvider, PendingKeyName);
        await userManager.SetAuthenticationTokenAsync(user, TokenProvider, LastStepName, step.Value.ToString());
        await EnableAsync(user, MethodApp);
        return true;
    }

    /// <summary>Bestätigungscode an die eigene Adresse schicken, bevor "Code per E-Mail" eingeschaltet wird. false = Mail ging
    /// nicht raus.</summary>
    public async Task<bool> SendEmailSetupCodeAsync(ApplicationUser user, string siteName)
    {
        var code = NewEmailCode();
        cache.Set(EmailSetupKey(user.Id), new EmailSetup(Hash(user.Id + ":" + code), user.Email!, 0), ChallengeLifetime);
        return await SendCodeMailAsync(user, code, siteName, setup: true);
    }

    public async Task<bool> ConfirmEmailAsync(ApplicationUser user, string? code)
    {
        if (!cache.TryGetValue<EmailSetup>(EmailSetupKey(user.Id), out var setup) || setup == null) return false;
        // Adresse inzwischen geändert: Der Code ging an die alte.
        if (!string.Equals(setup.Email, user.Email, StringComparison.OrdinalIgnoreCase)) { cache.Remove(EmailSetupKey(user.Id)); return false; }
        var normalized = Totp.Normalize(code);
        if (normalized is not { Length: Totp.Digits } || !FixedEquals(setup.CodeHash, Hash(user.Id + ":" + normalized)))
        {
            if (setup.Attempts + 1 >= MaxAttemptsPerChallenge) cache.Remove(EmailSetupKey(user.Id));
            else cache.Set(EmailSetupKey(user.Id), setup with { Attempts = setup.Attempts + 1 }, ChallengeLifetime);
            return false;
        }
        cache.Remove(EmailSetupKey(user.Id));
        await userManager.RemoveAuthenticationTokenAsync(user, TokenProvider, KeyName);
        await userManager.RemoveAuthenticationTokenAsync(user, TokenProvider, PendingKeyName);
        await EnableAsync(user, MethodEmail);
        return true;
    }

    async Task EnableAsync(ApplicationUser user, string method)
    {
        user.TwoFactorMethod = method;
        // SetTwoFactorEnabledAsync speichert und rotiert den SecurityStamp → andere Sitzungen müssen sich neu anmelden.
        await userManager.SetTwoFactorEnabledAsync(user, true);
    }

    /// <summary>Neue Wiederherstellungscodes (ersetzen alle bisherigen). Klartext gibt es nur jetzt.</summary>
    public async Task<IReadOnlyList<string>> NewRecoveryCodesAsync(ApplicationUser user)
    {
        var codes = Enumerable.Range(0, RecoveryCodeCount).Select(_ => NewRecoveryCode()).ToList();
        await userManager.SetAuthenticationTokenAsync(user, TokenProvider, RecoveryName,
            string.Join(';', codes.Select(c => Hash(NormalizeRecovery(c)!))));
        return codes;
    }

    /// <summary>Zweiten Faktor abschalten (selbst oder durch einen Admin): Schlüssel, Codes und gemerkte Geräte weg.</summary>
    public async Task DisableAsync(ApplicationUser user, CancellationToken ct = default)
    {
        foreach (var name in new[] { KeyName, PendingKeyName, RecoveryName, LastStepName })
            await userManager.RemoveAuthenticationTokenAsync(user, TokenProvider, name);
        await ForgetDevicesAsync(user.Id, ct);
        cache.Remove(EmailSetupKey(user.Id));
        user.TwoFactorMethod = null;
        await userManager.SetTwoFactorEnabledAsync(user, false);
    }

    // ── Login ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Zweiten Schritt der Anmeldung beginnen. Gibt die Kennung zurück, die der Client mit dem Code zurückschickt, und
    /// ob die Mail mit dem Code nicht rausging.</summary>
    public async Task<(string Id, bool CodeMailFailed)> StartLoginAsync(ApplicationUser user, string siteName)
    {
        var id = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = new LoginChallenge(id, user.Id, user.SecurityStamp ?? "", user.TwoFactorMethod!, Now.UtcDateTime + ChallengeLifetime);
        cache.Set(ChallengeKey(id), challenge, ChallengeLifetime);
        return (id, user.TwoFactorMethod == MethodEmail && !await SendLoginCodeAsync(user, challenge, siteName));
    }

    /// <summary>NotPossible = zu früh, zu oft oder Anmeldung abgelaufen.</summary>
    public enum ResendResult { Sent, NotPossible, MailFailed }

    /// <summary>Mailcode erneut schicken.</summary>
    public async Task<ResendResult> ResendLoginCodeAsync(string? challengeId, string siteName)
    {
        var challenge = GetChallenge(challengeId);
        if (challenge == null || challenge.Method != MethodEmail) return ResendResult.NotPossible;
        if (challenge.EmailSends >= MaxEmailSendsPerChallenge || Now.UtcDateTime - challenge.EmailSentAt < EmailResendDelay) return ResendResult.NotPossible;
        var user = await userManager.FindByIdAsync(challenge.UserId.ToString());
        if (user == null) return ResendResult.NotPossible;
        return await SendLoginCodeAsync(user, challenge, siteName) ? ResendResult.Sent : ResendResult.MailFailed;
    }

    public enum VerifyResult { Ok, WrongCode, Expired, LockedOut }

    /// <summary>
    /// Code (App oder Mail, 6 Ziffern) oder Wiederherstellungscode prüfen. Bei Ok ist die Anmeldung verbraucht; der Nutzer
    /// steht in <paramref name="user"/>, <paramref name="usedRecoveryCode"/> sagt, ob ein Wiederherstellungscode verbraucht wurde.
    /// </summary>
    public async Task<(VerifyResult Result, ApplicationUser? User, bool UsedRecoveryCode)> VerifyLoginAsync(string? challengeId, string? code)
    {
        var challenge = GetChallenge(challengeId);
        if (challenge == null) return (VerifyResult.Expired, null, false);
        var user = await userManager.FindByIdAsync(challenge.UserId.ToString());
        // Passwort oder 2FA-Einstellung inzwischen geändert (SecurityStamp rotiert): neu anmelden.
        if (user == null || user.SecurityStamp != challenge.SecurityStamp || !IsActive(user))
        {
            cache.Remove(ChallengeKey(challengeId!));
            return (VerifyResult.Expired, null, false);
        }
        if (await userManager.IsLockedOutAsync(user))
        {
            cache.Remove(ChallengeKey(challengeId!));
            return (VerifyResult.LockedOut, null, false);
        }

        var ok = false;
        var usedRecovery = false;
        var digits = Totp.Normalize(code);
        if (digits is { Length: Totp.Digits })
        {
            if (user.TwoFactorMethod == MethodApp) ok = await VerifyAppCodeAsync(user, digits);
            else ok = challenge.EmailCodeHash != null && FixedEquals(challenge.EmailCodeHash, Hash(challenge.Id + ":" + digits));
        }
        else if (await RedeemRecoveryCodeAsync(user, code))
        {
            ok = true;
            usedRecovery = true;
        }

        if (!ok)
        {
            challenge.Attempts++;
            if (await CountFailureAsync(user))
            {
                cache.Remove(ChallengeKey(challengeId!));
                return (VerifyResult.LockedOut, null, false);
            }
            if (challenge.Attempts >= MaxAttemptsPerChallenge)
            {
                cache.Remove(ChallengeKey(challengeId!));
                return (VerifyResult.Expired, null, false);
            }
            return (VerifyResult.WrongCode, null, false);
        }

        cache.Remove(ChallengeKey(challengeId!));
        cache.Remove(FailureKey(user.Id));
        return (VerifyResult.Ok, user, usedRecovery);
    }

    /// <summary>
    /// Falsche Codes je Konto zählen, unabhängig von der Anmeldung: nach <see cref="MaxFailuresPerUser"/> innerhalb von 15 Minuten
    /// wird das Konto 15 Minuten gesperrt (wie nach falschen Passwörtern). Eigener Zähler statt AccessFailedCount, weil ein
    /// richtiges Passwort den Identity-Zähler zurücksetzt — sonst ließe sich mit bekanntem Passwort beliebig oft raten.
    /// Gibt true zurück, wenn das Konto jetzt gesperrt ist.
    /// </summary>
    async Task<bool> CountFailureAsync(ApplicationUser user)
    {
        var failures = cache.TryGetValue<int>(FailureKey(user.Id), out var n) ? n + 1 : 1;
        if (failures < MaxFailuresPerUser)
        {
            cache.Set(FailureKey(user.Id), failures, FailureWindow);
            return false;
        }
        cache.Remove(FailureKey(user.Id));
        await userManager.SetLockoutEnabledAsync(user, true);
        await userManager.SetLockoutEndDateAsync(user, Now + FailureWindow);
        return true;
    }

    async Task<bool> VerifyAppCodeAsync(ApplicationUser user, string code)
    {
        var stored = await userManager.GetAuthenticationTokenAsync(user, TokenProvider, KeyName);
        var secret = stored == null ? null : Unprotect(stored);
        if (secret == null) return false;
        var lastText = await userManager.GetAuthenticationTokenAsync(user, TokenProvider, LastStepName);
        long? last = long.TryParse(lastText, out var l) ? l : null;
        var step = Totp.Verify(secret, code, Now, last);
        if (step == null) return false;
        await userManager.SetAuthenticationTokenAsync(user, TokenProvider, LastStepName, step.Value.ToString());
        return true;
    }

    async Task<bool> RedeemRecoveryCodeAsync(ApplicationUser user, string? code)
    {
        var normalized = NormalizeRecovery(code);
        if (normalized == null) return false;
        var hashes = await LoadRecoveryHashesAsync(user);
        var hash = Hash(normalized);
        var match = hashes.FirstOrDefault(h => FixedEquals(h, hash));
        if (match == null) return false;
        hashes.Remove(match);
        await userManager.SetAuthenticationTokenAsync(user, TokenProvider, RecoveryName, string.Join(';', hashes));
        return true;
    }

    async Task<List<string>> LoadRecoveryHashesAsync(ApplicationUser user)
    {
        var stored = await userManager.GetAuthenticationTokenAsync(user, TokenProvider, RecoveryName);
        return string.IsNullOrEmpty(stored) ? [] : stored.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    LoginChallenge? GetChallenge(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 100) return null;
        return cache.TryGetValue<LoginChallenge>(ChallengeKey(id), out var c) && c != null && c.ExpiresAt > Now.UtcDateTime ? c : null;
    }

    async Task<bool> SendLoginCodeAsync(ApplicationUser user, LoginChallenge challenge, string siteName)
    {
        var (sentAt, sends) = (challenge.EmailSentAt, challenge.EmailSends);
        var code = NewEmailCode();
        // Hash an die Anmeldung gebunden: Ein Code passt nur zu genau dieser Anmeldung. Ein neu angeforderter ersetzt den alten.
        challenge.EmailCodeHash = Hash(challenge.Id + ":" + code);
        challenge.EmailSentAt = Now.UtcDateTime;
        challenge.EmailSends++;
        if (await SendCodeMailAsync(user, code, siteName, setup: false)) return true;
        // Nicht verschickt: Wartezeit und Anzahl zählen nicht, es lässt sich gleich noch einmal versuchen
        (challenge.EmailSentAt, challenge.EmailSends) = (sentAt, sends);
        return false;
    }

    // ── Gemerkte Geräte ────────────────────────────────────────────────────────────────────────

    /// <summary>Ist das Token ein gültiges gemerktes Gerät dieses Kontos? Verlängert die Frist nicht, nur "zuletzt genutzt".</summary>
    public async Task<bool> IsTrustedDeviceAsync(ApplicationUser user, string? deviceToken, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(deviceToken) || deviceToken.Length > 100) return false;
        var hash = Hash(deviceToken);
        var device = await db.TrustedDevices.FirstOrDefaultAsync(d => d.TokenHash == hash, ct);
        if (device == null || device.UserId != user.Id || device.ExpiresAt <= Now.UtcDateTime) return false;
        device.LastUsedAt = Now.UtcDateTime;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Gerät für 30 Tage merken. Gibt das Token zurück, das nur der Client speichert.</summary>
    public async Task<string> TrustDeviceAsync(ApplicationUser user, string? label, CancellationToken ct = default)
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var now = Now.UtcDateTime;
        db.TrustedDevices.RemoveRange(await db.TrustedDevices.Where(d => d.UserId == user.Id && d.ExpiresAt <= now).ToListAsync(ct));
        db.TrustedDevices.Add(new TrustedDevice
        {
            UserId = user.Id,
            TokenHash = Hash(token),
            Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim()[..Math.Min(label.Trim().Length, TrustedDevice.MaxLabelLength)],
            CreatedAt = now,
            LastUsedAt = now,
            ExpiresAt = now + TrustedDeviceLifetime,
        });
        await db.SaveChangesAsync(ct);

        // Höchstzahl je Konto: die ältesten fallen heraus.
        var surplus = await db.TrustedDevices.Where(d => d.UserId == user.Id).OrderByDescending(d => d.CreatedAt)
            .Skip(MaxTrustedDevicesPerUser).ToListAsync(ct);
        if (surplus.Count > 0)
        {
            db.TrustedDevices.RemoveRange(surplus);
            await db.SaveChangesAsync(ct);
        }
        return token;
    }

    // Laden und löschen statt ExecuteDelete: wenige Zeilen je Konto, und so geht es auch mit der InMemory-DB der Tests.
    public async Task<int> ForgetDevicesAsync(Guid userId, CancellationToken ct = default) =>
        await RemoveDevicesAsync(db.TrustedDevices.Where(d => d.UserId == userId), ct);

    public async Task<bool> ForgetDeviceAsync(Guid userId, Guid deviceId, CancellationToken ct = default) =>
        await RemoveDevicesAsync(db.TrustedDevices.Where(d => d.UserId == userId && d.Id == deviceId), ct) > 0;

    async Task<int> RemoveDevicesAsync(IQueryable<TrustedDevice> query, CancellationToken ct)
    {
        var devices = await query.ToListAsync(ct);
        if (devices.Count == 0) return 0;
        db.TrustedDevices.RemoveRange(devices);
        await db.SaveChangesAsync(ct);
        return devices.Count;
    }

    public Task<List<TrustedDevice>> ListDevicesAsync(Guid userId, CancellationToken ct = default) =>
        db.TrustedDevices.AsNoTracking().Where(d => d.UserId == userId && d.ExpiresAt > Now.UtcDateTime)
            .OrderByDescending(d => d.LastUsedAt).ToListAsync(ct);

    /// <summary>"Firefox unter Windows" o. ä. aus dem User-Agent — nur zur Wiedererkennung in der Geräteliste.</summary>
    public static string DescribeUserAgent(string? ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return L.T("auth.device.unknown");
        string browser = ua.Contains("Edg/") ? "Edge" : ua.Contains("OPR/") ? "Opera" : ua.Contains("Firefox/") ? "Firefox"
            : ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Safari/") ? "Safari" : "Browser";
        string? os = ua.Contains("Android") ? "Android" : ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS"
            : ua.Contains("Windows") ? "Windows" : ua.Contains("Mac OS X") ? "macOS" : ua.Contains("Linux") ? "Linux" : null;
        return os == null ? browser : L.T("auth.device.browserOnSystem", ("browser", browser), ("system", os));
    }

    // ── Mails ──────────────────────────────────────────────────────────────────────────────────

    async Task<bool> SendCodeMailAsync(ApplicationUser user, string code, string siteName, bool setup)
    {
        var name = WebUtility.HtmlEncode(user.FirstName);
        var site = WebUtility.HtmlEncode(siteName);
        var html = setup
            ? $"""
               <p>{L.T("auth.mail.greeting", ("name", name))}</p>
               <p>{L.T("auth.codeMail.setupIntro", ("site", site))}</p>
               <p style="font-size:1.6em;font-weight:bold;letter-spacing:0.2em">{code}</p>
               <p>{L.T("auth.codeMail.setupValidity")}</p>
               """
            : $"""
               <p>{L.T("auth.mail.greeting", ("name", name))}</p>
               <p>{L.T("auth.codeMail.loginIntro", ("site", site))}</p>
               <p style="font-size:1.6em;font-weight:bold;letter-spacing:0.2em">{code}</p>
               <p>{L.T("auth.codeMail.loginValidity")}</p>
               """;
        return await emailOutbox.QueueAsync(user.Email!, setup ? L.T("auth.codeMail.setupSubject") : L.T("auth.codeMail.loginSubject", ("code", code)), html,
            L.T("auth.codeMail.label", ("name", $"{user.FirstName} {user.LastName}")), sendImmediately: true, noResend: true) == null;
    }

    /// <summary>
    /// Hinweis an die eigene Adresse, wenn sich an der Zwei-Faktor-Anmeldung etwas ändert. Die Person löst ihn fast immer
    /// selbst aus, er geht dann in der Sprache ihrer Anfrage raus. Löst ihn jemand anderes aus (Admin setzt zurück):
    /// inAccountLanguage, und what ebenfalls in der Sprache des Kontos übergeben.
    /// </summary>
    public Task SendNoticeAsync(ApplicationUser user, string what, string siteName, bool inAccountLanguage = false)
    {
        // Bezeichnung im Postausgang: Sprache der Anfrage
        var label = L.T("auth.noticeMail.label", ("name", $"{user.FirstName} {user.LastName}"));
        string subject, html;
        using (inAccountLanguage ? L.Use(user.Language) : null)
        {
            subject = L.T("auth.noticeMail.subject");
            html = $"""
                <p>{L.T("auth.mail.greeting", ("name", WebUtility.HtmlEncode(user.FirstName)))}</p>
                <p>{WebUtility.HtmlEncode(what)}</p>
                <p>{L.T("auth.noticeMail.ifNotYou", ("site", WebUtility.HtmlEncode(siteName)))}</p>
                """;
        }
        return emailOutbox.QueueAsync(user.Email!, subject, html, label, sendImmediately: true);
    }

    // ── Hilfen ─────────────────────────────────────────────────────────────────────────────────

    byte[]? Unprotect(string stored)
    {
        try { return Base32.Decode(Protector.Unprotect(stored)); }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }

    static string NewEmailCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    static string NewRecoveryCode()
    {
        var chars = Enumerable.Range(0, 10).Select(_ => RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)]).ToArray();
        return new string(chars, 0, 5) + "-" + new string(chars, 5, 5);
    }

    /// <summary>Groß-/Kleinschreibung, Leerzeichen und Bindestrich egal; null, wenn es kein Wiederherstellungscode sein kann.</summary>
    static string? NormalizeRecovery(string? code)
    {
        if (code == null) return null;
        var s = new string(code.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToLowerInvariant();
        return s.Length == 10 && s.All(RecoveryAlphabet.Contains) ? s : null;
    }

    static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static string ChallengeKey(string id) => "2fa-login:" + id;
    static string EmailSetupKey(Guid userId) => "2fa-email-setup:" + userId;
    static string FailureKey(Guid userId) => "2fa-failures:" + userId;

    sealed class LoginChallenge(string id, Guid userId, string securityStamp, string method, DateTime expiresAt)
    {
        public string Id { get; } = id;
        public Guid UserId { get; } = userId;
        public string SecurityStamp { get; } = securityStamp;
        public string Method { get; } = method;
        public DateTime ExpiresAt { get; } = expiresAt;
        public string? EmailCodeHash { get; set; }
        public DateTime EmailSentAt { get; set; }
        public int EmailSends { get; set; }
        public int Attempts { get; set; }
    }

    sealed record EmailSetup(string CodeHash, string Email, int Attempts);
}
