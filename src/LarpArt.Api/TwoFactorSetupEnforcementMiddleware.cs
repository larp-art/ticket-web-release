using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using LarpArt.Localization;

namespace LarpArt.Api;

/// <summary>
/// Ist die Zwei-Faktor-Anmeldung für eine Rolle des Kontos Pflicht (Einstellungen → Benutzer), aber noch nicht eingerichtet, trägt
/// das Token die Claim <see cref="ClaimType"/>. Mit so einem Token geht nur: eigenes Profil lesen, Passwort ändern und die
/// Zwei-Faktor-Anmeldung einrichten. Sonst wie <see cref="PasswordChangeEnforcementMiddleware"/>: Endpunkte mit [Authorize] → 403
/// mit <c>requiresTwoFactorSetup</c> (das Frontend leitet auf /mein-konto/zwei-faktor um), alles andere läuft als anonymer Besucher.
/// Nach dem Einrichten gibt es ein neues Token ohne die Claim; ältere sind wegen des rotierten SecurityStamps ungültig.
/// </summary>
public class TwoFactorSetupEnforcementMiddleware(RequestDelegate next)
{
    public const string ClaimType = "2fa_setup";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.FindFirstValue(ClaimType) == "1" && !IsAllowed(context.Request))
        {
            var endpoint = context.GetEndpoint();
            var requiresAuth = endpoint?.Metadata.GetMetadata<IAuthorizeData>() != null
                && endpoint.Metadata.GetMetadata<IAllowAnonymous>() == null;
            if (requiresAuth)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = L.T("auth.enforcement.twoFactorSetup"),
                    requiresTwoFactorSetup = true,
                });
                return;
            }
            context.User = new ClaimsPrincipal(new ClaimsIdentity());
        }

        await next(context);
    }

    public static bool IsAllowed(HttpRequest request) =>
        PasswordChangeEnforcementMiddleware.IsAllowed(request)
        || request.Path.StartsWithSegments("/api/auth/two-factor", StringComparison.OrdinalIgnoreCase);
}

public static class TwoFactorSetupEnforcementMiddlewareExtensions
{
    public static IApplicationBuilder UseTwoFactorSetupEnforcement(this IApplicationBuilder app) =>
        app.UseMiddleware<TwoFactorSetupEnforcementMiddleware>();
}
