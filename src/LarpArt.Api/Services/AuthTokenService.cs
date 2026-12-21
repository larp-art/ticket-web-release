using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

namespace LarpArt.Api.Services;

/// <summary>Stellt das Anmeldetoken der Webseite aus (Login, Profiländerung, Passwortwechsel, Zwei-Faktor-Einstellungen).</summary>
public class AuthTokenService(UserManager<ApplicationUser> userManager, TwoFactorService twoFactor, IConfiguration config)
{
    public async Task<string> IssueAsync(ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email!),
            new(ClaimTypes.Name, $"{user.FirstName} {user.LastName}"),
            // Wird bei jedem Rollenwechsel/Passwortwechsel von Identity automatisch rotiert
            // (UpdateSecurityStampAsync) — Program.cs vergleicht diese Claim bei jedem Request
            // live gegen den aktuellen DB-Wert, damit ein entzogener/kompromittierter Account
            // nicht bis zum Ablauf des 7-Tage-Tokens weiter gültig bleibt.
            new("SecurityStamp", user.SecurityStamp ?? ""),
        };
        // Startpasswort (Seed-Admin, Admin-Reset): API sperrt alles außer Passwortwechsel, siehe
        // PasswordChangeEnforcementMiddleware.
        if (user.MustChangePassword) claims.Add(new Claim(PasswordChangeEnforcementMiddleware.ClaimType, "1"));
        // Zwei-Faktor-Anmeldung ist für eine der Rollen Pflicht, aber noch nicht eingerichtet: API sperrt alles außer dem
        // eigenen Konto, siehe TwoFactorSetupEnforcementMiddleware.
        if (await MustSetUpTwoFactorAsync(user)) claims.Add(new Claim(TwoFactorSetupEnforcementMiddleware.ClaimType, "1"));
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Secret"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: config["Jwt:Issuer"],
            audience: config["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddDays(7),
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public async Task<bool> MustSetUpTwoFactorAsync(ApplicationUser user) =>
        !TwoFactorService.IsActive(user) && await twoFactor.IsRequiredAsync(user);
}
