using LarpArt.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Neuerungen beim Hub zu übernommenen Locations: Der Hintergrundlauf holt stündlich je Hub die Liste aller Datensätze und
/// vergleicht sie mit den hier gespeicherten Locations. Neu ist, was beim Ziehen zu übernehmen oder zu entscheiden wäre
/// (<see cref="Plan"/>); bloße Zählerstände des Hubs ohne andere Inhalte gelten nicht.
/// </summary>
public partial class LocationHubPull
{
    /// <summary>Wie oft der Hintergrundlauf bei den Hubs nach Neuerungen zu übernommenen Locations fragt.</summary>
    public static readonly TimeSpan UpdateCheckEvery = TimeSpan.FromHours(1);

    /// <summary>Gibt es beim Hub etwas, das hier noch nicht geladen ist? Setzt den Stand an der (vollständig geladenen) Location,
    /// speichert nicht. Übersprungene Stände gelten erst wieder, wenn der Hub einen neueren hat.</summary>
    public void CheckUpdate(Location location, HubItem item)
    {
        location.HubCheckedAt = DateTime.UtcNow;
        if (item.RecordId != location.PulledRecordId) return;   // zusammengeführt: der Datensatz ist ein anderer
        var open = item.Revision != location.PulledRevision && Plan(item, location, null, eventProtected: false).Count > 0;
        location.HubUpdateRevision = open && item.Revision > (location.HubSkippedRevision ?? 0) ? item.Revision : null;
    }

    /// <summary>Fällige übernommene Locations je Hub prüfen: eine Abfrage der Liste je Hub, dann Vergleich mit allen von dort
    /// übernommenen. Datensätze, die beim Hub fehlen (entfernt oder zusammengeführt), bleiben ohne Hinweis.</summary>
    public async Task<int> RefreshPulledAsync(CancellationToken ct)
    {
        var checkedCount = 0;
        var before = DateTime.UtcNow - UpdateCheckEvery;
        foreach (var hub in await db.LocationHubs.Where(h => h.Enabled && h.Status == LocationHubStatus.Active).ToListAsync(ct))
        {
            var hubId = hub.Id;
            if (!await db.Locations.AnyAsync(l => l.PulledFromHubId == hubId && l.PulledRecordId != null
                                                  && (l.HubCheckedAt == null || l.HubCheckedAt < before), ct)) continue;

            var ids = await db.Locations.Where(l => l.PulledFromHubId == hubId && l.PulledRecordId != null).Select(l => l.Id).ToListAsync(ct);
            var (items, error) = await CatalogAsync(hub, fresh: true, ct);
            if (items == null)
            {
                // Nicht erreichbar: in einer Stunde wieder, nicht in jedem Lauf
                logger.LogInformation("Location-Hub {Hub}: Neuerungen nicht abrufbar ({Error})", hub.Name, error);
                foreach (var l in await db.Locations.Where(l => ids.Contains(l.Id)).ToListAsync(ct)) l.HubCheckedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                continue;
            }
            var byId = items.GroupBy(i => i.RecordId).ToDictionary(g => g.Key, g => g.First());
            foreach (var id in ids)
            {
                var location = await LoadAsync(id, ct);
                if (location == null) continue;
                if (byId.TryGetValue(location.PulledRecordId!.Value, out var item)) CheckUpdate(location, item);
                else location.HubCheckedAt = DateTime.UtcNow;
                checkedCount++;
            }
            await db.SaveChangesAsync(ct);
        }
        return checkedCount;
    }
}
