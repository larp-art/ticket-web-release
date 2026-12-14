using LarpArt.Api.Authorization;
using LarpArt.Domain.Entities;
using Microsoft.AspNetCore.Authorization;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Rechteprüfung je Veranstaltung für Addons: "Darf dieses Konto in dieser Veranstaltung X?", mit denselben Regeln wie die
/// Controller des Kerns (<see cref="EventAccessAttribute"/>: Admin, die Policy für alle Veranstaltungen, sonst die Freigabeliste).
/// <para>Addons kennen die Typen des Kerns nicht. Deshalb steht die Prüfung als Dienst mit Schlüssel <see cref="ServiceKey"/>
/// bereit und besteht nur aus Typen von .NET: <c>Func&lt;HttpContext, string slug, string right, Task&lt;bool&gt;&gt;</c>. Das Recht
/// ist der Name aus <see cref="EventRights"/> ("Distribution", "Tickets", …). Unbekannte Namen ergeben immer "nein".</para>
/// </summary>
public static class PluginEventAccess
{
    public const string ServiceKey = "LarpArt.EventAccess";

    /// <summary>Policy, mit der jemand das Recht in allen Veranstaltungen hat (wie an den Controllern des Kerns)</summary>
    private static readonly Dictionary<EventRights, string> GlobalPolicies = new()
    {
        [EventRights.Distribution] = "ManageDistribution",
    };

    public static void AddPluginEventAccess(this IServiceCollection services) =>
        services.AddKeyedSingleton<Func<HttpContext, string, string, Task<bool>>>(ServiceKey, (_, _) => CheckAsync);

    public static async Task<bool> CheckAsync(HttpContext http, string slug, string right)
    {
        if (string.IsNullOrEmpty(slug) || http.User.Identity?.IsAuthenticated != true) return false;
        // Nur einzelne, benannte Rechte: keine Zahlen ("32"), keine Kombinationen ("View, Edit"), nicht None/All
        if (!Enum.TryParse<EventRights>(right, out var parsed) || parsed is EventRights.None or EventRights.All
            || !string.Equals(Enum.GetName(parsed), right, StringComparison.Ordinal))
            return false;

        var requirement = new EventAccessAttribute(parsed) { GlobalPolicy = GlobalPolicies.GetValueOrDefault(parsed), Slug = slug };
        var authorization = http.RequestServices.GetRequiredService<IAuthorizationService>();
        return (await authorization.AuthorizeAsync(http.User, http, [requirement])).Succeeded;
    }
}
