using System.Security.Claims;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Authorization;

/// <summary>
/// Nimmt eingebaute Rollen, die nicht für alle Veranstaltungen zuständig sind, bei jeder Anfrage aus den normalen Rollen heraus
/// (siehe <see cref="RoleClaims"/>). Gilt für jede Art der Anmeldung, auch für die Tokens der Check-In-App, und wirkt sofort,
/// weil die Einstellung jedes Mal aus der Datenbank kommt.
/// </summary>
public class RestrictedRolesTransformation(AppDbContext db) : IClaimsTransformation
{
    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        var builtIn = principal.FindAll(ClaimTypes.Role).Select(c => c.Value).Where(RoleClaims.BuiltIn.Contains).Distinct().ToList();
        if (builtIn.Count == 0) return principal;

        var restricted = await db.RoleConfigs.AsNoTracking()
            .Where(r => builtIn.Contains(r.RoleName) && r.EventScope != EventScopes.All)
            .Select(r => r.RoleName)
            .ToListAsync();
        if (restricted.Count == 0) return principal;

        // Läuft mehrfach je Anfrage, beim zweiten Mal gibt es nichts mehr zu tun
        return new ClaimsPrincipal(principal.Identities.Select(original =>
        {
            var identity = original.Clone();
            foreach (var claim in identity.FindAll(c => c.Type == ClaimTypes.Role && restricted.Contains(c.Value)).ToList())
            {
                identity.RemoveClaim(claim);
                identity.AddClaim(new Claim(RoleClaims.Restricted, claim.Value));
            }
            return identity;
        }));
    }
}
