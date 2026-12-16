using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Grundriss-Dateien teilen sich mehrere Datensätze: Der Location-Abgleich übernimmt den Grundriss eines Location-Areals in die
/// Veranstaltung, Planvorlagen und damit gefüllte Pläne nutzen dasselbe Bild. Gelöscht wird eine Datei erst, wenn niemand mehr
/// darauf verweist.
/// </summary>
public static class FloorPlanFiles
{
    /// <summary>Nach dem Speichern aufrufen. Wird die Änderung erst später gespeichert, die betroffenen Location-Areale in
    /// <paramref name="exceptAreaIds"/> nennen: Ihr alter Verweis steht dann noch in der Datenbank.</summary>
    public static async Task DeleteIfUnusedAsync(AppDbContext db, IFileStorageService files, string? url, CancellationToken ct,
        params Guid[] exceptAreaIds)
    {
        if (string.IsNullOrEmpty(url)) return;
        if (await db.DistributionPositions.AnyAsync(p => p.BackgroundImageUrl == url, ct)
            || await db.LocationAreas.AnyAsync(a => a.BackgroundImageUrl == url && !exceptAreaIds.Contains(a.Id), ct)
            || await db.SitePlanTemplates.AnyAsync(t => t.BackgroundImageUrl == url, ct))
            return;
        files.TryDelete(url);
    }
}
