using System.Security.Claims;
using LarpArt.Application;
using LarpArt.Domain.Entities;

namespace LarpArt.Api.Authorization;

/// <summary>Grenzt Listen über mehrere Veranstaltungen ein (Gegenstück zu <see cref="EventRoute.Any"/>).</summary>
public static class EventVisibility
{
    /// <summary>null = alle Veranstaltungen (Admin oder eine der Rollen für alle), sonst die mit mindestens einem der Rechte.</summary>
    public static async Task<List<Guid>?> IdsAsync(IPermissionService permissions, ClaimsPrincipal user, EventRights anyOf, string globalRoles,
        CancellationToken ct)
    {
        if (permissions.IsAdmin(user) || globalRoles.Split(',').Any(user.IsInRole)) return null;
        return (await permissions.AllEventRightsAsync(user, ct)).Where(e => (e.Value & anyOf) != 0).Select(e => e.Key).ToList();
    }
}
