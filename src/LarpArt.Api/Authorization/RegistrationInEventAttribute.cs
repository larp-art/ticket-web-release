using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Authorization;

/// <summary>
/// Für Routen mit <c>slug</c> (Veranstaltung) und <c>id</c> (Anmeldung): 404, wenn die Anmeldung nicht zu dieser Veranstaltung
/// gehört. Sonst ließe sich mit den Rechten einer Veranstaltung eine Anmeldung aus einer anderen bearbeiten.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RegistrationInEventAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var values = context.RouteData.Values;
        if (values.TryGetValue("id", out var rawId) && values["slug"]?.ToString() is { Length: > 0 } slug)
        {
            var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            if (!Guid.TryParse(rawId?.ToString(), out var id)
                || !await db.Registrations.AnyAsync(r => r.Id == id && r.Event.Slug == slug, context.HttpContext.RequestAborted))
            {
                context.Result = new NotFoundResult();
                return;
            }
        }
        await next();
    }
}
