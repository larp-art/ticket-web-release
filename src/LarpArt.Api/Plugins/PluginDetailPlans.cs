using System.Text.Json;
using LarpArt.Api.Services;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Detailpläne aus einem Addon (Zeltplaner) über dem Grundriss der Spielerverteilung. Kern und Addon kennen sich nur über
/// Dienste mit Schlüssel, die aus Typen von .NET bestehen (wie <see cref="PluginEventAccess"/>):
/// <list type="bullet">
/// <item><see cref="OverlayKey"/> (vom Addon): <c>Func&lt;string slug, Guid positionId, double widthM, double heightM, double pixelWidth,
/// CancellationToken, Task&lt;string?&gt;&gt;</c> – die Objekte des Detailplans als JSON-Szene (Pfade, Kreise, Texte in Metern,
/// siehe <c>frontend/src/components/sitePlan/DetailOverlay.tsx</c>), null ohne Detailplan.</item>
/// <item><see cref="ListKey"/> (vom Addon): <c>Func&lt;string slug, CancellationToken, Task&lt;string&gt;&gt;</c> – JSON-Liste
/// <c>[{ positionId, revision }]</c> der Areale mit Detailplan.</item>
/// <item><see cref="SitePlanKey"/> (vom Kern): Grundplan eines Areals für das Addon, siehe <see cref="SitePlanAsync"/>.</item>
/// <item><see cref="GroupPlannerKey"/> (vom Kern): Freigabe eines Gruppenplaners prüfen, siehe <see cref="GroupPlannerTokens"/>.</item>
/// </list>
/// Ist kein Addon da, gibt es keine Detailansicht; der Kern zeigt dann auch keinen Knopf.
/// </summary>
public static class PluginDetailPlans
{
    public const string OverlayKey = "LarpArt.PlanOverlay";
    public const string ListKey = "LarpArt.PlanOverlayList";
    public const string SitePlanKey = "LarpArt.SitePlan";
    public const string GroupPlannerKey = "LarpArt.GroupPlanner";
    /// <summary>Vom Addon: Pfad seiner Planer-Oberfläche für Gruppenplaner (string, z. B. "/api/zeltplaner/app/group"). Der Kern
    /// hängt die Freigabe als Fragment an (#t=…).</summary>
    public const string GroupPlannerPathKey = "LarpArt.GroupPlannerPath";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static void AddPluginDetailPlans(this IServiceCollection services)
    {
        services.AddScoped<DetailPlanOverlays>();
        services.AddSingleton<GroupPlannerTokens>();
        services.AddKeyedSingleton<Func<string, Guid, CancellationToken, Task<string?>>>(SitePlanKey,
            (sp, _) => (slug, positionId, ct) => SitePlanAsync(sp, slug, positionId, ct));
        services.AddKeyedSingleton<Func<string, CancellationToken, Task<string?>>>(GroupPlannerKey,
            (sp, _) => (token, ct) => sp.GetRequiredService<GroupPlannerTokens>().CheckAsync(sp, token, ct));
    }

    /// <summary>
    /// Grundplan eines Areals der Veranstaltung als JSON: <c>{ position: { id, name, backgroundImageUrl }, revision, plan, campGroups }</c>
    /// (plan im Format des Zeltplatz-Zeichners), null, wenn es das Areal in dieser Veranstaltung nicht gibt oder es keinen Plan hat.
    /// Ohne Rechteprüfung: Das Addon fragt nur für Konten, die es selbst schon zugelassen hat (Spielerverteilung oder Gruppenplaner).
    /// </summary>
    public static async Task<string?> SitePlanAsync(IServiceProvider services, string slug, Guid positionId, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.SitePlans.AsNoTracking()
            .Where(s => s.PositionId == positionId && s.Position.Event.Slug == slug)
            .Select(s => new { s.Json, s.Revision, s.Position.EventId, s.Position.Id, s.Position.Name, s.Position.BackgroundImageUrl })
            .FirstOrDefaultAsync(ct);
        if (row == null) return null;
        var camps = await CampGroupLookup.LoadAsync(db, row.EventId, ct);
        using var plan = JsonDocument.Parse(row.Json);
        return JsonSerializer.Serialize(new
        {
            position = new { id = row.Id, name = row.Name, backgroundImageUrl = row.BackgroundImageUrl },
            revision = row.Revision,
            plan = plan.RootElement,
            campGroups = camps.Groups.Select(g => new { g.Id, g.Name, g.Color }),
        }, Web);
    }
}

/// <summary>Detailpläne eines Addons für die Seiten des Kerns abrufen (Rechte prüft der aufrufende Controller).</summary>
public sealed class DetailPlanOverlays(IServiceProvider services, AppDbContext db)
{
    /// <summary>Breite, für die Strichstärken und Schriften der Szene berechnet werden (Bildschirmpixel)</summary>
    public const double DefaultPixelWidth = 1600;

    private Func<string, Guid, double, double, double, CancellationToken, Task<string?>>? Overlay =>
        (services as IKeyedServiceProvider)?.GetKeyedService(typeof(Func<string, Guid, double, double, double, CancellationToken, Task<string?>>), PluginDetailPlans.OverlayKey)
            as Func<string, Guid, double, double, double, CancellationToken, Task<string?>>;

    private Func<string, CancellationToken, Task<string>>? List =>
        (services as IKeyedServiceProvider)?.GetKeyedService(typeof(Func<string, CancellationToken, Task<string>>), PluginDetailPlans.ListKey)
            as Func<string, CancellationToken, Task<string>>;

    /// <summary>Ist ein Addon mit Detailplänen installiert und geladen?</summary>
    public bool Available => Overlay != null && List != null;

    /// <summary>Areale mit Detailplan und ihr Stand (Revision); leer ohne Addon. Ein Fehler im Addon blendet die Detailansicht nur aus.</summary>
    public async Task<Dictionary<Guid, int>> RevisionsAsync(string slug, CancellationToken ct)
    {
        var list = List;
        if (list == null) return [];
        try
        {
            using var doc = JsonDocument.Parse(await list(slug, ct));
            var result = new Dictionary<Guid, int>();
            foreach (var item in doc.RootElement.EnumerateArray())
                if (item.TryGetProperty("positionId", out var id) && id.TryGetGuid(out var guid)
                    && item.TryGetProperty("revision", out var rev) && rev.TryGetInt32(out var revision))
                    result[guid] = revision;
            return result;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return [];
        }
    }

    /// <summary>Szene (JSON) für ein Areal der Veranstaltung, null ohne Addon, ohne Plan mit Maßstab oder ohne Detailplan.</summary>
    public async Task<string?> SceneAsync(Guid eventId, string slug, Guid positionId, double pixelWidth, CancellationToken ct)
    {
        var overlay = Overlay;
        if (overlay == null) return null;
        var json = await db.SitePlans.AsNoTracking()
            .Where(s => s.PositionId == positionId && s.Position.EventId == eventId)
            .Select(s => s.Json).FirstOrDefaultAsync(ct);
        if (json == null) return null;
        var plan = SitePlanDocument.Parse(json);
        if (plan.UnitsPerMeter is not > 0 || plan.Width <= 0 || plan.Height <= 0) return null;
        var upm = plan.UnitsPerMeter.Value;
        return await overlay(slug, positionId, plan.Width / upm, plan.Height / upm, Math.Clamp(pixelWidth, 200, 8000), ct);
    }
}
