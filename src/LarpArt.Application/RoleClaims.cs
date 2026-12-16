using System.Security.Claims;

namespace LarpArt.Application;

/// <summary>
/// Rollen eines angemeldeten Kontos. Eingebaute Rollen, die nicht für alle Veranstaltungen zuständig sind, stehen nicht mehr als
/// normale Rolle im Konto, sondern unter <see cref="Restricted"/> (RestrictedRolesTransformation). So gilt für sie jede Prüfung
/// auf eine feste Rolle als nicht erfüllt, solange eine Stelle sie nicht ausdrücklich berücksichtigt.
/// Eigene Rollen haben keine festen Prüfungen, ihre Zuständigkeit wertet der PermissionService aus.
/// </summary>
public static class RoleClaims
{
    public const string Restricted = "restricted_role";

    /// <summary>Eingebaute Rollen mit festen Prüfungen im Code. Admin fehlt, die Rolle lässt sich nicht einschränken.</summary>
    public static readonly IReadOnlySet<string> BuiltIn = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Editor", "Registrar", "Observer", "EventManager", "Kassenwart", "CheckIn", "CheckInKeyUser", "Ticketverwaltung" };

    /// <summary>Alle Rollen, auch die eingeschränkten. Nur für Rechte verwenden, die nichts mit einzelnen Veranstaltungen zu tun haben.</summary>
    public static List<string> All(ClaimsPrincipal user) =>
        user.Claims.Where(c => c.Type is ClaimTypes.Role or Restricted).Select(c => c.Value).Distinct().ToList();

    /// <summary>Rechte, die keine einzelnen Veranstaltungen betreffen und daher auch mit eingeschränkten Rollen gelten. Infomails:
    /// nur die Vorlagen, Daten von Teilnehmenden und der Versand hängen an der Veranstaltung.</summary>
    public static bool IsIndependentOfEvents(ModulePermission module) => module is ModulePermission.Locations
        or ModulePermission.Pages or ModulePermission.PaymentRecipients or ModulePermission.Infomails or ModulePermission.Dashboard;

    public static bool HasAny(ClaimsPrincipal user, params string[] roles) => All(user).Any(roles.Contains);
}
