using System.Security.Cryptography;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Plugins;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Wegweiser im Check-In: Wo soll eine eingecheckte Person hin? Liefert die Areale der Spielerverteilung als Karte (Bild,
/// gezeichneter Lageplan, Zimmer) und je Anmeldung ihren Platz darauf. Einzuschalten je Veranstaltung in der Kachel „Check-In“,
/// getrennt für den Check-In der Webseite (<see cref="Domain.Entities.Event.CheckInMapWeb"/>) und die Check-In-App
/// (<see cref="Domain.Entities.Event.CheckInMapApp"/>).
///
/// Koordinaten: X/Y in Prozent der Kartenfläche, wie in der Spielerverteilung. Mit gezeichnetem Plan ist die Fläche der Plan
/// (Breite × Höhe in Planeinheiten, das Bild darin eingepasst), sonst das Bild selbst.
/// </summary>
public static class CheckInWayfinding
{
    /// <param name="details">Detailpläne eines Addons (Zeltplaner): Mit Addon bekommt jedes Areal mit Detailplan dessen Szene
    /// (<see cref="WayfindingAreaDto.Detail"/>), sonst bleibt sie leer.</param>
    public static async Task<WayfindingDto> LoadAsync(AppDbContext db, Guid eventId, CancellationToken ct,
        DetailPlanOverlays? details = null, string? slug = null)
    {
        var positions = await db.DistributionPositions.AsNoTracking()
            .Where(p => p.EventId == eventId)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ThenBy(p => p.Id)
            .ToListAsync(ct);
        var positionIds = positions.Select(p => p.Id).ToList();
        var plans = (await db.SitePlans.AsNoTracking().Where(p => positionIds.Contains(p.PositionId)).ToListAsync(ct))
            .ToDictionary(p => p.PositionId, p => SitePlanDocument.Parse(p.Json));
        var rooms = await db.DistributionRooms.AsNoTracking()
            .Where(r => r.EventId == eventId)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id)
            .ToListAsync(ct);
        var assignments = await db.DistributionAssignments.AsNoTracking()
            .Where(a => a.Room.EventId == eventId && !a.Registration.IsDeleted)
            .Select(a => new { a.RegistrationId, a.RoomId, a.SlotIndex })
            .ToListAsync(ct);
        var markers = await db.DistributionMarkers.AsNoTracking()
            .Where(m => m.Position.EventId == eventId && !m.Registration.IsDeleted)
            .Select(m => new { m.RegistrationId, m.PositionId, m.ShapeId, m.X, m.Y })
            .ToListAsync(ct);

        var positionById = positions.ToDictionary(p => p.Id);
        var roomById = rooms.ToDictionary(r => r.Id);

        var areas = positions.Select(p => new WayfindingAreaDto(
            p.Id, p.Name, p.BackgroundImageUrl, plans.GetValueOrDefault(p.Id),
            rooms.Where(r => r.PositionId == p.Id && r.X != null && r.Y != null)
                .Select(r => new WayfindingRoomDto(r.Id, r.Name, r.X!.Value, r.Y!.Value)).ToList()))
            .ToList();

        if (details is { Available: true } && slug != null)
        {
            var revisions = await details.RevisionsAsync(slug, ct);
            for (var i = 0; i < areas.Count; i++)
            {
                if (areas[i].Plan == null || !revisions.ContainsKey(areas[i].Id)) continue;
                var scene = await details.SceneAsync(eventId, slug, areas[i].Id, DetailPlanOverlays.DefaultPixelWidth, ct);
                if (scene == null) continue;
                using var parsed = JsonDocument.Parse(scene);
                areas[i] = areas[i] with { Detail = parsed.RootElement.Clone() };
            }
        }

        var places = new List<WayfindingPlaceDto>();
        foreach (var a in assignments)
        {
            if (!roomById.TryGetValue(a.RoomId, out var room)) continue;
            var area = room.PositionId is { } pid ? positionById.GetValueOrDefault(pid) : null;
            var onMap = area != null && room.X != null && room.Y != null;
            places.Add(new WayfindingPlaceDto(
                a.RegistrationId, area?.Id,
                LocationAreaSync.BedLabel(area?.Name, room.Name, room.BedCount, a.SlotIndex),
                onMap ? room.X : null, onMap ? room.Y : null, room.Id, null));
        }
        foreach (var m in markers)
        {
            if (!positionById.TryGetValue(m.PositionId, out var area)) continue;
            var plot = m.ShapeId is { } sid ? plans.GetValueOrDefault(area.Id)?.FindPlot(sid) : null;
            places.Add(new WayfindingPlaceDto(
                m.RegistrationId, area.Id, SitePlansController.PlaceLabel(area, plot), m.X, m.Y, null, plot?.Id));
        }

        return new WayfindingDto(areas, places.OrderBy(p => p.RegistrationId).ToList());
    }

    /// <summary>Kennung des Inhalts (ETag): Die App lädt die Karten nur neu, wenn sich etwas geändert hat.</summary>
    public static string ETagOf(byte[] body) => "\"" + Convert.ToHexStringLower(SHA256.HashData(body))[..32] + "\"";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>Karten und Plätze des Wegweisers (siehe <see cref="CheckInWayfinding"/>).</summary>
public record WayfindingDto(List<WayfindingAreaDto> Areas, List<WayfindingPlaceDto> Places);

/// <summary>Ein Areal. ImageUrl relativ zur Instanz (/uploads/…), Plan = gezeichneter Lageplan (Format wie im Editor) oder null.
/// Detail = Szene des Detailplans (Addon Zeltplaner: Zelte, Dächer, Wege … als Pfade, Kreise und Texte in Metern) oder null.</summary>
public record WayfindingAreaDto(Guid Id, string Name, string? ImageUrl, SitePlanDocument? Plan, List<WayfindingRoomDto> Rooms,
    JsonElement? Detail = null);

/// <summary>Zimmer mit Platz auf der Karte (X/Y in Prozent)</summary>
public record WayfindingRoomDto(Guid Id, string Name, double X, double Y);

/// <summary>
/// Platz einer Anmeldung: Bett in einem Zimmer (RoomId) oder Platz auf dem Plan (ShapeId = gezeichneter Platz, sonst frei auf der
/// Karte). Label wie im Ticket („Areal / Zimmer (1/4)“). Ohne X/Y liegt das Zimmer nicht auf der Karte, ohne AreaId gehört es zu
/// keinem Areal.
/// </summary>
public record WayfindingPlaceDto(Guid RegistrationId, Guid? AreaId, string Label, double? X, double? Y, Guid? RoomId, Guid? ShapeId);
