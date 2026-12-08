using LarpArt.Application;
using LarpArt.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace LarpArt.Infrastructure.Services;

public class OfflineTokenService(IConfiguration config) : IOfflineTokenService
{
    public string IssueOfflineToken(ClaimsPrincipal user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.FindFirstValue(ClaimTypes.NameIdentifier)!),
            new(ClaimTypes.Email, user.FindFirstValue(ClaimTypes.Email)!),
            new(ClaimTypes.Name, user.FindFirstValue(ClaimTypes.Name) ?? ""),
            new("offline", "true"),
            // Stand des Kontos beim Ausstellen, geprüft bei jeder Benutzung (TokenRevocation): Neues Passwort, geänderte Rollen
            // oder ein gelöschtes Konto machen das Token ungültig.
            new("SecurityStamp", user.FindFirstValue("SecurityStamp") ?? ""),
        };
        // Auch eingeschränkte Rollen: Ihre Zuständigkeit wertet der Server bei jeder Benutzung des Tokens neu aus
        claims.AddRange(RoleClaims.All(user).Select(r => new Claim(ClaimTypes.Role, r)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:OfflineSecret"]!));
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
}
