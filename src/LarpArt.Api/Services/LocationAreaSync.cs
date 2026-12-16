using System.Security.Cryptography;
using System.Text.Json;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Abgleich der Areale und Räume zwischen einer Location (Vorlage für alle Veranstaltungen) und der Spielerverteilung einer
/// Veranstaltung (eigene Kopie, verknüpft über SourceAreaId/SourceRoomId). Beide Richtungen zeigen erst eine Vorschau mit
/// Prüfsumme (<c>Revision</c>); ausgeführt wird nur, was darin ausgewählt ist und sich seitdem nicht geändert hat. Gelöscht wird
/// auf der jeweils anderen Seite nie etwas.
/// </summary>
public sealed class LocationAreaSync(AppDbContext db, IFileStorageService files)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record TextChange(string? Here, string? There);
    public sealed record NumberChange(int Here, int There);

    private static string Hash(object value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, Json)));
    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Belegt diese Anmeldung ein Bett? Stornierte, übertragene und gelöschte nicht.</summary>
    private static bool IsActive(Registration r) => !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred";

    /// <summary>Angabe im Ticket für ein Bett</summary>
    public static string BedLabel(string? areaName, string roomName, int bedCount, int slotIndex)
    {
        var label = areaName != null ? $"{areaName} / {roomName}" : roomName;
        return bedCount > 1 ? $"{label} ({slotIndex + 1}/{bedCount})" : label;
    }

    private Task<List<LocationArea>> LoadAreasAsync(Guid locationId, CancellationToken ct) =>
        db.LocationAreas.Where(a => a.LocationId == locationId).Include(a => a.Rooms)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);

    private Task<List<DistributionPosition>> LoadPositionsAsync(Guid eventId, CancellationToken ct) =>
        db.DistributionPositions.Where(p => p.EventId == eventId)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ThenBy(p => p.Id).ToListAsync(ct);

    private Task<List<DistributionRoom>> LoadRoomsAsync(Guid eventId, CancellationToken ct) =>
        db.DistributionRooms.Where(r => r.EventId == eventId)
            .Include(r => r.Assignments).ThenInclude(a => a.Registration)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(ct);

    // ── Location → Veranstaltung ─────────────────────────────────────────────

    /// <summary>
    /// Ein Unterschied. <c>Type</c>: new-area und new-room ergänzen nur, area und room überschreiben den Stand der Veranstaltung.
    /// <c>AreaKey</c>: Areal, das bei einem neuen Raum mitkommen muss, weil es hier noch fehlt. <c>LosingBed</c>: Personen, für die
    /// nach dem Überschreiben kein Bett mehr da ist.
    /// </summary>
    public sealed record PullItem(string Key, string Type, string Name, string? AreaName = null, string? AreaKey = null,
        int? Capacity = null, TextChange? NameChange = null, NumberChange? BedsChange = null, TextChange? AreaChange = null, int LosingBed = 0);

    public sealed record PullPreview(string Revision, IReadOnlyList<PullItem> Items);

    private sealed record PullState(List<LocationArea> Areas, List<DistributionPosition> Positions, List<DistributionRoom> Rooms);

    private static string AreaKey(Guid id) => $"area:{id}";
    private static string RoomKey(Guid id) => $"room:{id}";

    private async Task<PullState> LoadPullAsync(Guid eventId, Guid locationId, CancellationToken ct) =>
        new(await LoadAreasAsync(locationId, ct), await LoadPositionsAsync(eventId, ct), await LoadRoomsAsync(eventId, ct));

    private static IEnumerable<LocationRoom> Sorted(IEnumerable<LocationRoom> rooms) => rooms.OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id);

    private static PullPreview Preview(Guid locationId, PullState s)
    {
        var items = new List<PullItem>();
        foreach (var src in s.Areas)
        {
            var dist = s.Positions.FirstOrDefault(p => p.SourceAreaId == src.Id);
            if (dist == null) items.Add(new PullItem(AreaKey(src.Id), "new-area", src.Name));
            else if (dist.Name != src.Name) items.Add(new PullItem(AreaKey(src.Id), "area", dist.Name, NameChange: new TextChange(dist.Name, src.Name)));

            foreach (var srcRoom in Sorted(src.Rooms))
            {
                var room = s.Rooms.FirstOrDefault(r => r.SourceRoomId == srcRoom.Id);
                if (room == null)
                {
                    items.Add(new PullItem(RoomKey(srcRoom.Id), "new-room", srcRoom.Name, dist?.Name ?? src.Name,
                        dist == null ? AreaKey(src.Id) : null, srcRoom.Capacity));
                    continue;
                }
                var name = room.Name != srcRoom.Name ? new TextChange(room.Name, srcRoom.Name) : null;
                var beds = room.BedCount != srcRoom.Capacity ? new NumberChange(room.BedCount, srcRoom.Capacity) : null;
                var area = dist != null && room.PositionId != dist.Id
                    ? new TextChange(s.Positions.FirstOrDefault(p => p.Id == room.PositionId)?.Name, dist.Name) : null;
                if (name != null || beds != null || area != null)
                    items.Add(new PullItem(RoomKey(srcRoom.Id), "room", room.Name, dist?.Name ?? src.Name, null, null, name, beds, area,
                        srcRoom.Capacity < room.BedCount ? Excess(room, srcRoom.Capacity).Count : 0));
            }
        }
        return new PullPreview(Hash(new { locationId, items }), items);
    }

    /// <summary>Personen, für die bei so vielen Betten keins mehr da ist; freie Betten davor füllen sich zuerst.</summary>
    private static List<DistributionAssignment> Excess(DistributionRoom room, int capacity)
    {
        var free = Enumerable.Range(0, capacity).Count(i => room.Assignments.All(a => a.SlotIndex != i));
        return room.Assignments.Where(a => a.SlotIndex >= capacity && IsActive(a.Registration)).OrderBy(a => a.SlotIndex).Skip(free).ToList();
    }

    public async Task<PullPreview> PreviewPullAsync(Guid eventId, Guid locationId, CancellationToken ct) =>
        Preview(locationId, await LoadPullAsync(eventId, locationId, ct));

    /// <summary>
    /// Lädt Neues (<paramref name="add"/>) und überschreibt den Stand der Veranstaltung (<paramref name="overwrite"/>), jeweils die
    /// genannten Schlüssel der Vorschau; null = alle. Gibt die Anmeldungen zurück, die ihr Bett verloren haben, oder null, wenn sich
    /// seit der Vorschau etwas geändert hat.
    /// </summary>
    public async Task<List<Guid>?> PullAsync(Guid eventId, Guid locationId, string? revision, IReadOnlyCollection<string>? add,
        IReadOnlyCollection<string>? overwrite, bool removeExcess, CancellationToken ct)
    {
        var s = await LoadPullAsync(eventId, locationId, ct);
        if (revision != null && revision != Preview(locationId, s).Revision) return null;

        var adds = add?.ToHashSet();
        var overwrites = overwrite?.ToHashSet();
        bool Adds(string key) => adds?.Contains(key) ?? true;
        bool Overwrites(string key) => overwrites?.Contains(key) ?? true;

        string? AreaName(Guid? positionId) => s.Positions.FirstOrDefault(p => p.Id == positionId)?.Name;
        string Label(DistributionRoom r, DistributionAssignment a) => BedLabel(AreaName(r.PositionId), r.Name, r.BedCount, a.SlotIndex);
        // Angaben in den Tickets vor der Änderung: Nur wer noch genau die alte Angabe hat, bekommt die neue
        var labels = s.Rooms.SelectMany(r => r.Assignments.Select(a => (Room: r, Assignment: a, Old: Label(r, a)))).ToList();
        var removed = new List<Guid>();

        foreach (var src in s.Areas)
        {
            var dist = s.Positions.FirstOrDefault(p => p.SourceAreaId == src.Id);
            var created = false;
            if (dist == null && Adds(AreaKey(src.Id)))
            {
                dist = new DistributionPosition
                {
                    Id = Guid.NewGuid(), EventId = eventId, Name = src.Name, SourceAreaId = src.Id, SortOrder = src.SortOrder,
                    BackgroundImageUrl = src.BackgroundImageUrl,
                };
                db.DistributionPositions.Add(dist);
                s.Positions.Add(dist);
                created = true;
            }
            else if (dist != null && dist.Name != src.Name && Overwrites(AreaKey(src.Id))) await RenameAsync(dist, src.Name, ct);

            foreach (var srcRoom in Sorted(src.Rooms))
            {
                var key = RoomKey(srcRoom.Id);
                var room = s.Rooms.FirstOrDefault(r => r.SourceRoomId == srcRoom.Id);
                if (room == null)
                {
                    if (dist == null || !Adds(key)) continue;
                    room = new DistributionRoom
                    {
                        Id = Guid.NewGuid(), EventId = eventId, PositionId = dist.Id, SourceRoomId = srcRoom.Id, Name = srcRoom.Name,
                        BedCount = srcRoom.Capacity, SortOrder = srcRoom.SortOrder,
                    };
                    db.DistributionRooms.Add(room);
                    s.Rooms.Add(room);
                    continue;
                }
                // Beim Löschen des Areals in der Veranstaltung blieb der Raum ohne Areal zurück: wieder hinein
                if (created && room.PositionId == null) room.PositionId = dist!.Id;
                if (!Overwrites(key)) continue;

                room.Name = srcRoom.Name;
                if (dist != null) room.PositionId = dist.Id;
                if (srcRoom.Capacity < room.BedCount) ShrinkBeds(room, srcRoom.Capacity, removeExcess, removed);
                room.BedCount = srcRoom.Capacity;
            }
        }

        foreach (var (room, assignment, old) in labels)
        {
            if (db.Entry(assignment).State == EntityState.Deleted) continue;
            if (assignment.Registration.AssignedRoom == old) assignment.Registration.AssignedRoom = Label(room, assignment);
        }
        await db.SaveChangesAsync(ct);
        return removed;
    }

    /// <summary>Areal umbenennen, auch im Ticket der Personen auf seinem Lageplan (Von-Hand-Angaben und benannte Plätze bleiben)</summary>
    private async Task RenameAsync(DistributionPosition position, string name, CancellationToken ct)
    {
        var json = await db.SitePlans.Where(p => p.PositionId == position.Id).Select(p => p.Json).FirstOrDefaultAsync(ct);
        var plan = json == null ? null : SitePlanDocument.Parse(json);
        var markers = await db.DistributionMarkers.Include(m => m.Registration).Where(m => m.PositionId == position.Id).ToListAsync(ct);
        var old = position.Name;
        position.Name = name;
        foreach (var m in markers)
        {
            var plot = m.ShapeId is { } shape ? plan?.FindPlot(shape) : null;
            if (string.IsNullOrWhiteSpace(plot?.Name) && m.Registration.AssignedRoom == old) m.Registration.AssignedRoom = name;
        }
    }

    private void ShrinkBeds(DistributionRoom room, int capacity, bool removeExcess, List<Guid> removed)
    {
        var free = new Queue<int>(Enumerable.Range(0, capacity).Where(i => room.Assignments.All(a => a.SlotIndex != i)));
        foreach (var a in room.Assignments.Where(a => a.SlotIndex >= capacity).OrderBy(a => a.SlotIndex).ToList())
        {
            var active = IsActive(a.Registration);
            if (active && free.Count > 0) { a.SlotIndex = free.Dequeue(); continue; }
            if (!removeExcess) continue;
            db.DistributionAssignments.Remove(a);
            a.Registration.AssignedRoom = null;
            if (active) removed.Add(a.RegistrationId);
        }
    }

    // ── Veranstaltung → Location ─────────────────────────────────────────────

    public sealed record PushTarget(Guid Id, string Name);

    /// <summary>
    /// Raum des Areals. <c>Status</c>: new (gibt es an der Location noch nicht), link (gleichnamiger Raum dort, wird verknüpft),
    /// linked (schon verknüpft). <c>Changed</c>: Name oder Bettenzahl weichen ab.
    /// </summary>
    public sealed record PushRoom(Guid Id, string Name, int Beds, string Status, bool Changed, string? ThereName, int? ThereBeds, string? ThereArea);

    /// <summary>
    /// <c>Targets</c>: Areale der Location, die in dieser Veranstaltung noch mit keinem Areal verknüpft sind. <c>TargetId</c> null =
    /// neues Areal. <c>Image</c>: none, same, add (dort fehlt einer) oder replace. <c>HubPush</c>: Änderungen gehen von selbst an einen Hub.
    /// </summary>
    public sealed record PushPreview(string Revision, Guid LocationId, string LocationName, bool Pulled, bool HubPush, bool Linked,
        Guid? TargetId, IReadOnlyList<PushTarget> Targets, string Name, TextChange? NameChange, string Image, bool HasPlan,
        IReadOnlyList<PushRoom> Rooms);

    private sealed record PushState(Location Location, DistributionPosition Position, LocationArea? Target, List<LocationArea> Areas,
        List<(DistributionRoom Room, LocationRoom? Source)> Rooms, PushPreview Preview);

    /// <summary>target: null = Vorschlag (verknüpftes oder gleichnamiges Areal, sonst neu), "new" oder die Id eines freien Areals.
    /// Ergebnis null = Ziel nicht (mehr) wählbar.</summary>
    private async Task<PushState?> LoadPushAsync(DistributionPosition position, Location location, string? target, CancellationToken ct)
    {
        var areas = await LoadAreasAsync(location.Id, ct);
        var positions = await LoadPositionsAsync(position.EventId, ct);
        var rooms = await LoadRoomsAsync(position.EventId, ct);

        var linked = areas.FirstOrDefault(a => a.Id == position.SourceAreaId);
        var used = positions.Where(p => p.Id != position.Id && p.SourceAreaId != null).Select(p => p.SourceAreaId!.Value).ToHashSet();
        var free = areas.Where(a => !used.Contains(a.Id)).ToList();
        LocationArea? area;
        if (linked != null) area = linked;
        else if (target == null) area = free.FirstOrDefault(a => SameName(a.Name, position.Name));
        else if (target == "new") area = null;
        else if (!Guid.TryParse(target, out var id) || (area = free.FirstOrDefault(a => a.Id == id)) == null) return null;

        var sourceRooms = areas.SelectMany(a => a.Rooms.Select(r => (Area: a, Room: r))).ToDictionary(x => x.Room.Id);
        var taken = rooms.Where(r => r.SourceRoomId != null).Select(r => r.SourceRoomId!.Value).ToHashSet();
        var pairs = new List<(DistributionRoom Room, LocationRoom? Source)>();
        var list = new List<PushRoom>();
        foreach (var room in rooms.Where(r => r.PositionId == position.Id))
        {
            var status = "linked";
            var source = room.SourceRoomId is { } sid && sourceRooms.TryGetValue(sid, out var hit) ? hit.Room : null;
            if (source == null)
            {
                source = area == null ? null : Sorted(area.Rooms).FirstOrDefault(r => !taken.Contains(r.Id) && SameName(r.Name, room.Name));
                status = source == null ? "new" : "link";
                if (source != null) taken.Add(source.Id);
            }
            pairs.Add((room, source));
            var sourceArea = source == null ? null : sourceRooms[source.Id].Area;
            list.Add(new PushRoom(room.Id, room.Name, room.BedCount, status,
                source != null && (source.Name != room.Name || source.Capacity != room.BedCount),
                source?.Name, source?.Capacity, sourceArea != null && sourceArea.Id != area?.Id ? sourceArea.Name : null));
        }

        var image = position.BackgroundImageUrl == null ? "none"
            : area?.BackgroundImageUrl == null ? "add"
            : area.BackgroundImageUrl == position.BackgroundImageUrl ? "same" : "replace";
        var hubPush = !location.HubPushDisabled && !location.IsPulled
            && await db.LocationHubs.AnyAsync(h => h.Enabled && h.AutoPush && h.Status != LocationHubStatus.Rejected, ct);
        var preview = new PushPreview("", location.Id, location.Name, location.IsPulled, hubPush, linked != null, area?.Id,
            free.Select(a => new PushTarget(a.Id, a.Name)).ToList(), position.Name,
            area != null && area.Name != position.Name ? new TextChange(position.Name, area.Name) : null, image,
            await db.SitePlans.AnyAsync(p => p.PositionId == position.Id, ct), list);
        // Auch die Bilder gehören dazu: Sonst ersetzte die Bestätigung womöglich ein anderes als das gezeigte
        preview = preview with { Revision = Hash(new { preview, here = position.BackgroundImageUrl, there = area?.BackgroundImageUrl }) };
        return new PushState(location, position, area, areas, pairs, preview);
    }

    public async Task<PushPreview?> PreviewPushAsync(DistributionPosition position, Location location, string? target, CancellationToken ct) =>
        (await LoadPushAsync(position, location, target, ct))?.Preview;

    public sealed record PushResult(Guid AreaId, bool LocationChanged);

    /// <summary>
    /// Übernimmt das Areal in die Location und verknüpft beide Seiten: legt es neu an (<paramref name="target"/> null) oder ergänzt
    /// das gewählte. Name und Grundriss nur auf Wunsch, ebenso je Raum das Anlegen bzw. Überschreiben (<paramref name="roomIds"/>).
    /// null = seit der Vorschau hat sich etwas geändert.
    /// </summary>
    public async Task<PushResult?> PushAsync(DistributionPosition position, Location location, Guid? target, string revision,
        bool name, bool image, IReadOnlyCollection<Guid> roomIds, CancellationToken ct)
    {
        var s = await LoadPushAsync(position, location, target?.ToString() ?? "new", ct);
        if (s == null || s.Preview.Revision != revision) return null;

        var changed = false;
        var area = s.Target;
        if (area == null)
        {
            area = new LocationArea
            {
                Id = Guid.NewGuid(), LocationId = location.Id, Name = position.Name,
                SortOrder = s.Areas.Select(a => a.SortOrder).DefaultIfEmpty(-1).Max() + 1,
            };
            db.LocationAreas.Add(area);
            changed = true;
        }
        else if (name && s.Preview.NameChange != null)
        {
            area.Name = position.Name;
            changed = true;
        }
        position.SourceAreaId = area.Id;

        string? oldImage = null;
        if (image && s.Preview.Image is ("add" or "replace"))
        {
            oldImage = area.BackgroundImageUrl;
            area.BackgroundImageUrl = position.BackgroundImageUrl;
            // Neue Datei: Lizenz und Urheber gelten nicht mehr
            area.FloorPlanLicense = null;
            area.FloorPlanAuthor = null;
            area.FloorPlanAiGenerated = false;
            changed = true;
        }

        var selected = roomIds.ToHashSet();
        var order = area.Rooms.Select(r => r.SortOrder).DefaultIfEmpty(-1).Max();
        foreach (var (room, source) in s.Rooms)
        {
            if (source == null)
            {
                if (!selected.Contains(room.Id)) continue;
                var added = new LocationRoom
                {
                    Id = Guid.NewGuid(), LocationAreaId = area.Id, Name = room.Name, Capacity = room.BedCount, SortOrder = ++order,
                };
                db.LocationRooms.Add(added);
                room.SourceRoomId = added.Id;
                changed = true;
                continue;
            }
            room.SourceRoomId = source.Id;
            if (!selected.Contains(room.Id) || (source.Name == room.Name && source.Capacity == room.BedCount)) continue;
            source.Name = room.Name;
            source.Capacity = room.BedCount;
            changed = true;
        }

        await db.SaveChangesAsync(ct);
        if (oldImage != null) await FloorPlanFiles.DeleteIfUnusedAsync(db, files, oldImage, ct);
        return new PushResult(area.Id, changed);
    }

    // ── Grundriss automatisch an die Location ────────────────────────────────

    /// <summary>Grundriss bei der Location ersetzt: welche Location, und welches Bild das Areal dort vorher hatte.</summary>
    public sealed record FloorPlanCopy(Guid LocationId, string? OldImage);

    /// <summary>
    /// Neuer Grundriss eines Areals der Spielerverteilung: auch beim verknüpften Areal der Location dieser Veranstaltung speichern
    /// (dieselbe Datei), damit er für alle Veranstaltungen an der Location liegt. Nur der Grundriss, keine gezeichneten Pläne.
    /// Lizenz und Urheber gelten für die neue Datei nicht mehr. Speichert nicht; null = nichts zu tun (Areal nicht verknüpft,
    /// gehört zu einer anderen Location oder hat dieses Bild schon).
    /// </summary>
    public async Task<FloorPlanCopy?> CopyFloorPlanToLocationAsync(DistributionPosition position, CancellationToken ct)
    {
        if (position.SourceAreaId is not { } areaId || position.BackgroundImageUrl == null) return null;
        var locationId = await db.Events.Where(e => e.Id == position.EventId).Select(e => e.LocationId).FirstOrDefaultAsync(ct);
        if (locationId == null) return null;
        var area = await db.LocationAreas.FirstOrDefaultAsync(a => a.Id == areaId && a.LocationId == locationId, ct);
        if (area == null || area.BackgroundImageUrl == position.BackgroundImageUrl) return null;

        var old = area.BackgroundImageUrl;
        area.BackgroundImageUrl = position.BackgroundImageUrl;
        area.FloorPlanLicense = null;
        area.FloorPlanAuthor = null;
        area.FloorPlanAiGenerated = false;
        return new FloorPlanCopy(area.LocationId, old);
    }
}
