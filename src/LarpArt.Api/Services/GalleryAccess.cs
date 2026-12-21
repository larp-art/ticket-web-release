using System.Security.Claims;
using System.Security.Cryptography;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace LarpArt.Api.Services;

/// <summary>
/// Passwortschutz der Galerien. Zwei Stufen je Galerie:
/// <list type="bullet">
/// <item>Passwort allein: Die Seite zeigt Titel und Beschreibung, die Bilder erst nach dem Passwort. Die Bilder selbst bleiben
/// unter ihrer öffentlichen Adresse erreichbar (für wen die Adresse kennt).</item>
/// <item>Dazu <see cref="Gallery.PrivateImages"/>: Die Bilder liegen in einem nicht öffentlichen Bucket und gehen nur als
/// befristete, signierte Links hinaus (<see cref="ImageUrl"/>).</item>
/// </list>
/// Nach dem richtigen Passwort bekommt der Browser ein signiertes, befristetes Kennzeichen (Kopfzeile <see cref="KeyHeader"/>).
/// Es hängt an der Galerie und an <see cref="Gallery.PasswordStamp"/>: Ein neues Passwort macht alle alten Freigaben ungültig.
/// Admins (wie die Galerie-Verwaltung) sehen jede Galerie ohne Passwort.
/// </summary>
public sealed class GalleryAccess(IDataProtectionProvider protection, IR2StorageService storage)
{
    public const string KeyHeader = "X-Gallery-Key";
    public const int MinPasswordLength = 4;
    public const int MaxPasswordLength = 200;

    /// <summary>So lange gilt eine Freigabe nach dem Passwort.</summary>
    public static readonly TimeSpan KeyLifetime = TimeSpan.FromHours(12);

    /// <summary>So lange gelten die signierten Bildlinks einer geschützten Galerie; die Seite holt beim nächsten Laden neue.</summary>
    public static readonly TimeSpan SignedUrlLifetime = TimeSpan.FromHours(6);

    private static readonly PasswordHasher<Gallery> Hasher = new();

    private readonly ITimeLimitedDataProtector protector =
        protection.CreateProtector("LarpArt.GalleryAccess.v1").ToTimeLimitedDataProtector();

    public static bool IsProtected(Gallery g) => g.PasswordHash != null;

    /// <summary>Setzt ein neues Passwort (oder entfernt es mit null) und macht frühere Freigaben ungültig.</summary>
    public static void SetPassword(Gallery g, string? password)
    {
        g.PasswordHash = password == null ? null : Hasher.HashPassword(g, password);
        g.PasswordStamp = Guid.NewGuid();
    }

    /// <summary>Fehlertext-Schlüssel, wenn das Passwort nicht taugt, sonst null.</summary>
    public static string? PasswordProblem(string password) =>
        password.Length < MinPasswordLength ? "admin.galleries.passwordTooShort"
        : password.Length > MaxPasswordLength ? "admin.galleries.passwordTooLong"
        : null;

    public static bool CheckPassword(Gallery g, string? password)
    {
        if (g.PasswordHash == null || string.IsNullOrEmpty(password) || password.Length > MaxPasswordLength) return false;
        return Hasher.VerifyHashedPassword(g, g.PasswordHash, password) != PasswordVerificationResult.Failed;
    }

    public string CreateKey(Gallery g) => protector.Protect(Payload(g), KeyLifetime);

    public bool IsKeyValid(Gallery g, string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 2000) return false;
        try
        {
            return CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(protector.Unprotect(key)), System.Text.Encoding.UTF8.GetBytes(Payload(g)));
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Darf die Anfrage die Bilder sehen: Galerie ohne Passwort, Admin oder gültige Freigabe.</summary>
    public bool CanView(Gallery g, ClaimsPrincipal user, string? key) =>
        !IsProtected(g) || IsAdmin(user) || IsKeyValid(g, key);

    public static bool IsAdmin(ClaimsPrincipal user) => user.IsInRole("Admin");

    /// <summary>Adresse eines Bildes: signiert bei geschützten Bildern, sonst die öffentliche.</summary>
    public string ImageUrl(Gallery g, string objectKey) =>
        g.PrivateImages ? storage.GetSignedUrl(g.R2Bucket, objectKey, SignedUrlLifetime) : storage.GetPublicUrl(objectKey);

    private static string Payload(Gallery g) => $"{g.Id:N}.{g.PasswordStamp:N}";
}
