using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Authorization;

/// <summary>
/// Zugriff auf eine Veranstaltung. Hinein kommt, wer eine Rolle für alle Veranstaltungen hat (<see cref="GlobalRoles"/> oder
/// <see cref="GlobalPolicy"/>, wie ein normales <c>[Authorize]</c>), oder wer in der Freigabeliste genau dieser Veranstaltung
/// mindestens eins der Rechte hat. Admins kommen immer hinein.
/// <para>Welche Veranstaltung gemeint ist, sagt <see cref="Route"/>. Bei <see cref="EventRoute.Any"/> (Listen über mehrere
/// Veranstaltungen) reicht das Recht in irgendeiner, dann muss die Aktion das Ergebnis selbst auf die erlaubten eingrenzen.</para>
/// <para>Ob untergeordnete IDs (Anmeldung, Zimmer, Plan …) wirklich zu dieser Veranstaltung gehören, muss die Aktion prüfen.</para>
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class EventAccessAttribute(EventRights anyOf) : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public EventRights AnyOf { get; } = anyOf;

    /// <summary>Rollen (mit Komma getrennt), die in allen Veranstaltungen dürfen, sofern sie nicht eingeschränkt sind</summary>
    public string GlobalRoles { get; set; } = "";

    /// <summary>Name einer Policy, mit der jemand in allen Veranstaltungen darf</summary>
    public string? GlobalPolicy { get; set; }

    public EventRoute Route { get; set; } = EventRoute.Slug;

    /// <summary>Nur für Prüfungen aus dem Code (PluginEventAccess): Slug der Veranstaltung statt des Routenwerts</summary>
    public string? Slug { get; init; }

    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}

public enum EventRoute
{
    /// <summary>Routenwert <c>slug</c></summary>
    Slug,
    /// <summary>Routenwert <c>id</c> ist die Id der Veranstaltung</summary>
    Id,
    /// <summary>Keine bestimmte Veranstaltung: Das Recht muss es in mindestens einer geben, die Aktion grenzt selbst ein</summary>
    Any,
}

public class EventAccessHandler(IPermissionService permissions, AppDbContext db, IServiceProvider services) : AuthorizationHandler<EventAccessAttribute>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, EventAccessAttribute requirement)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true) return;

        if (permissions.IsAdmin(user) || requirement.GlobalRoles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(user.IsInRole))
        {
            context.Succeed(requirement);
            return;
        }
        // Erst hier auflösen: IAuthorizationService braucht seinerseits alle Handler
        if (requirement.GlobalPolicy is { } policy
            && (await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, policy)).Succeeded)
        {
            context.Succeed(requirement);
            return;
        }

        var shared = await permissions.AllEventRightsAsync(user);
        if (shared.Count == 0) return;
        if (requirement.Route == EventRoute.Any)
        {
            if (shared.Values.Any(rights => (rights & requirement.AnyOf) != 0)) context.Succeed(requirement);
            return;
        }

        if (context.Resource is HttpContext http && await EventIdAsync(http, requirement) is { } eventId
            && (shared.GetValueOrDefault(eventId) & requirement.AnyOf) != 0)
            context.Succeed(requirement);
    }

    private async Task<Guid?> EventIdAsync(HttpContext http, EventAccessAttribute requirement)
    {
        if (requirement.Slug == null && requirement.Route == EventRoute.Id)
            return Guid.TryParse(http.GetRouteValue("id")?.ToString(), out var id) ? id : null;
        var slug = requirement.Slug ?? http.GetRouteValue("slug")?.ToString();
        return string.IsNullOrEmpty(slug) ? null
            : await db.Events.Where(e => e.Slug == slug).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(http.RequestAborted);
    }
}
