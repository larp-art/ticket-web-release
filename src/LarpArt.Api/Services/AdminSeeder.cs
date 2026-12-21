using System.Security.Cryptography;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;

namespace LarpArt.Api.Services;

/// <summary>
/// Legt beim Start den ersten Admin an — aber nur, solange es noch KEINEN Admin gibt.
///
/// - E-Mail aus <c>Seed:AdminEmail</c> (Installer: SEED_ADMIN_EMAIL), sonst <see cref="DefaultEmail"/>.
/// - Passwort aus <c>Seed:AdminPassword</c> (Installer: secrets/Seed__AdminPassword). Fehlt es (Instanz nicht über
///   scripts/install.sh aufgesetzt), wird ein zufälliges erzeugt und EINMALIG ins Log geschrieben
///   (<c>docker compose logs api | grep Startpasswort</c>) — bewusst kein festes Standardpasswort, das in einer
///   öffentlichen Doku stünde und jede so gestartete Instanz bis zum ersten Login übernehmbar machen würde.
/// - Das Konto muss beim ersten Login ein eigenes Passwort setzen (MustChangePassword, serverseitig erzwungen,
///   siehe PasswordChangeEnforcementMiddleware).
///
/// Ein bestehendes Konto wird NICHT mehr zum Admin hochgestuft (früher bei jedem Start): wer sich vorher mit der
/// Seed-Adresse registriert hatte, wäre so beim nächsten Neustart Admin geworden.
/// </summary>
public static class AdminSeeder
{
    public const string DefaultEmail = "admin@larp-art.eu";
    public const string AdminRole = "Admin";

    // Ohne leicht verwechselbare Zeichen (0/O, 1/l/I), weil das Passwort oft abgetippt wird.
    private const string PasswordAlphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static async Task SeedAsync(UserManager<ApplicationUser> userManager, IConfiguration config, ILogger logger)
    {
        if ((await userManager.GetUsersInRoleAsync(AdminRole)).Count > 0)
            return;

        var email = config["Seed:AdminEmail"]?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email)) email = DefaultEmail;

        var password = config["Seed:AdminPassword"];
        var generated = string.IsNullOrEmpty(password);
        if (generated) password = GeneratePassword();

        if (await userManager.FindByEmailAsync(email) is not null || await userManager.FindByNameAsync(email) is not null)
        {
            logger.LogError(
                "Es gibt noch keinen Admin, aber die Seed-Adresse {Email} gehört schon einem Konto ohne Admin-Rolle. " +
                "Aus Sicherheitsgründen wird es nicht automatisch hochgestuft — andere SEED_ADMIN_EMAIL setzen oder " +
                "die Rolle von Hand vergeben (README, \"Erster Admin-Account\").", email);
            return;
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = "Admin",
            MustChangePassword = true,
        };
        var result = await userManager.CreateAsync(user, password!);
        if (!result.Succeeded)
        {
            logger.LogError("Admin-Konto {Email} konnte nicht angelegt werden: {Errors}",
                email, string.Join(" ", result.Errors.Select(e => e.Description)));
            return;
        }
        await userManager.AddToRoleAsync(user, AdminRole);

        if (generated)
            logger.LogWarning(
                "Admin-Konto {Email} angelegt. Startpasswort: {Password} — gilt nur für den ersten Login, danach muss " +
                "ein eigenes Passwort gesetzt werden.", email, password);
        else
            logger.LogInformation("Admin-Konto {Email} aus der Seed-Konfiguration angelegt.", email);
    }

    /// <summary>20 Zufallszeichen, garantiert mit Ziffer, Groß- und Kleinbuchstabe — Identity verlangt
    /// standardmäßig eine Ziffer (RequireDigit), ohne würde das Anlegen in ~5 % der Fälle scheitern.</summary>
    public static string GeneratePassword()
    {
        while (true)
        {
            var password = RandomNumberGenerator.GetString(PasswordAlphabet, 20);
            if (password.Any(char.IsDigit) && password.Any(char.IsUpper) && password.Any(char.IsLower))
                return password;
        }
    }
}
