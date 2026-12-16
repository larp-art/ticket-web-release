using System.Security.Claims;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Authorization;

/// <summary>
/// Prüfung des Anmeldetokens: Gibt es das Konto noch, und ist der SecurityStamp im Token noch
/// der aktuelle? Identity erneuert ihn bei neuem Passwort, neuer E-Mail-Adresse und geänderter Zwei-Faktor-Anmeldung, der
/// Adminbereich bei geänderten Rollen. Ein Token ohne SecurityStamp gilt nie.
/// </summary>
public static class TokenRevocation
{
    public const string StampClaim = "SecurityStamp";

    public static async Task CheckAsync(TokenValidatedContext context)
    {
        var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var stamp = context.Principal?.FindFirstValue(StampClaim);
        if (userId == null)
        {
            context.Fail(L.T("auth.token.noUserId"));
            return;
        }

        var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId);
        if (user == null || string.IsNullOrEmpty(stamp) || user.SecurityStamp != stamp)
        {
            context.Fail(L.T("auth.token.revoked"));
            return;
        }
    }
}
