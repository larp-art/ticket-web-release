using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using LarpArt.Localization;

namespace LarpArt.Api;

/// <summary>
/// Solange ein Konto ein Startpasswort hat (MustChangePassword — Seed-Admin, Admin-Reset), trägt sein Token die
/// Claim <see cref="ClaimType"/>. Mit so einem Token geht nur: eigenes Profil lesen und Passwort ändern.
/// - Endpunkte mit [Authorize] → 403 mit <c>requiresPasswordChange</c> (das Frontend leitet dann auf
///   /change-password um).
/// - Alles andere (öffentliche Seiten, Design, …) läuft weiter, aber als anonymer Besucher — so greifen auch
///   Addon-Endpunkte, die den Login selbst prüfen statt per [Authorize].
/// Die Claim verschwindet mit dem neuen Token nach dem Passwortwechsel; ältere Tokens sind dann wegen des
/// rotierten SecurityStamps ungültig.
/// </summary>
public class PasswordChangeEnforcementMiddleware(RequestDelegate next)
{
    public const string ClaimType = "pwd_change";

    public async Task InvokeAsync(HttpContext context)
    {
        if (MustChangePassword(context.User) && !IsAllowed(context.Request))
        {
            var endpoint = context.GetEndpoint();
            var requiresAuth = endpoint?.Metadata.GetMetadata<IAuthorizeData>() != null
                && endpoint.Metadata.GetMetadata<IAllowAnonymous>() == null;
            if (requiresAuth)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = L.T("auth.enforcement.passwordChange"),
                    requiresPasswordChange = true,
                });
                return;
            }
            context.User = new ClaimsPrincipal(new ClaimsIdentity());
        }

        await next(context);
    }

    public static bool MustChangePassword(ClaimsPrincipal user) => user.FindFirstValue(ClaimType) == "1";

    public static bool IsAllowed(HttpRequest request) =>
        request.Path.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase)
        || (request.Path.Equals("/api/auth/me", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(request.Method));
}

public static class PasswordChangeEnforcementMiddlewareExtensions
{
    public static IApplicationBuilder UsePasswordChangeEnforcement(this IApplicationBuilder app) =>
        app.UseMiddleware<PasswordChangeEnforcementMiddleware>();
}
