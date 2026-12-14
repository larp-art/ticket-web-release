using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Abgleich Spielerverteilung ↔ Location: Updates laden (Keine/Auswahl/Alle) und "In Location übernehmen"
public class LocationAreaSyncTests
{
    private readonly string name = Guid.NewGuid().ToString();
    private readonly IFileStorageService files = Substitute.For<IFileStorageService>();
    private readonly Location location = new() { Id = Guid.NewGuid(), Name = "Burg", Address = "Weg 1" };
    private readonly LocationArea haus, wiese;
    private readonly LocationRoom zimmer;

    public LocationAreaSyncTests()
    {
        haus = new LocationArea { Id = Guid.NewGuid(), LocationId = location.Id, Name = "Haus", SortOrder = 0, BackgroundImageUrl = "/uploads/haus.png" };
        wiese = new LocationArea { Id = Guid.NewGuid(), LocationId = location.Id, Name = "Wiese", SortOrder = 1 };
        zimmer = new LocationRoom { Id = Guid.NewGuid(), LocationAreaId = haus.Id, Name = "Zimmer 1", Capacity = 4, Notes = "Etagenbetten" };
        using var db = Db();
        db.AddRange(location, haus, wiese, zimmer);
        foreach (var slug in new[] { "con", "con2" })
            db.Add(new Event { Id = Guid.NewGuid(), Title = slug, Slug = slug, LocationId = location.Id, StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow });
        db.SaveChanges();
    }

    private AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);

    // Jeder Aufruf mit eigenem Kontext, wie bei echten Anfragen
    private async Task<T> Run<T>(Func<DistributionLocationController, Task<T>> action)
    {
        await using var db = Db();
        return await action(new DistributionLocationController(db, files));
    }

    private T Read<T>(Func<AppDbContext, T> query) { using var db = Db(); return query(db); }

    private void Change(Action<AppDbContext> change) { using var db = Db(); change(db); db.SaveChanges(); }

    private static JsonElement Json(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private async Task<JsonElement> Diff(string slug = "con") => Json(await Run(c => c.LocationDiff(slug, default)));

    private Task<IActionResult> Pull(string? revision, string[]? add, string[]? overwrite, bool remove = false, string slug = "con") =>
        Run(c => c.SyncLocation(slug, new SyncLocationRequest(remove, revision, add, overwrite), default));

    private async Task PullAll(string slug = "con") => Assert.IsType<OkObjectResult>(await Pull(null, null, null, slug: slug));

    private static string[] Types(JsonElement diff) => diff.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("type").GetString()!).ToArray();

    private DistributionPosition Pos(string areaName, string slug = "con") => Read(db => db.DistributionPositions.Single(p => p.Event.Slug == slug && p.Name == areaName));
    private DistributionRoom Room(string roomName, string slug = "con") => Read(db => db.DistributionRooms.Single(r => r.Event.Slug == slug && r.Name == roomName));

    private Guid AddPerson(Guid roomId, int slot, string? ticket, string status = "Paid")
    {
        var id = Guid.NewGuid();
        Change(db =>
        {
            db.Add(new Registration
            {
                Id = id, EventId = db.Events.Single(e => e.Slug == "con").Id, FirstName = "P" + slot, LastName = "Test", Email = $"p{slot}@example.com",
                Address = "Weg 1", Status = status, CryptCode = id.ToString("N"), CreatedAt = DateTime.UtcNow, AssignedRoom = ticket,
            });
            db.Add(new DistributionAssignment { Id = Guid.NewGuid(), RoomId = roomId, RegistrationId = id, SlotIndex = slot });
        });
        return id;
    }

    private string? Ticket(Guid id) => Read(db => db.Registrations.Single(r => r.Id == id).AssignedRoom);

    // ── Updates laden ────────────────────────────────────────────────────────

    [Fact]
    public async Task New_things_can_be_chosen_one_by_one()
    {
        var diff = await Diff();
        Assert.Equal("Burg", diff.GetProperty("locationName").GetString());
        Assert.Equal(["new-area", "new-room", "new-area"], Types(diff));
        var room = diff.GetProperty("items")[1];
        Assert.Equal($"area:{haus.Id}", room.GetProperty("areaKey").GetString());
        Assert.Equal(4, room.GetProperty("capacity").GetInt32());
        var revision = diff.GetProperty("revision").GetString();

        // Raum ohne sein Areal geht nicht, nur die Wiese kommt
        Assert.IsType<OkObjectResult>(await Pull(revision, [$"room:{zimmer.Id}", $"area:{wiese.Id}"], []));
        Assert.Equal(["Wiese"], Read(db => db.DistributionPositions.Select(p => p.Name).ToArray()));
        Assert.Equal(0, Read(db => db.DistributionRooms.Count()));

        // Areal ohne den Raum, danach der Raum einzeln
        Assert.IsType<OkObjectResult>(await Pull(null, [$"area:{haus.Id}"], []));
        Assert.Equal("/uploads/haus.png", Pos("Haus").BackgroundImageUrl);
        Assert.Equal(["new-room"], Types(await Diff()));
        Assert.IsType<OkObjectResult>(await Pull(null, [$"room:{zimmer.Id}"], []));
        Assert.Equal(Pos("Haus").Id, Room("Zimmer 1").PositionId);
        Assert.False((await Diff()).GetProperty("hasChanges").GetBoolean());
    }

    /// <summary>Eigene Änderungen an Areal und Raum: Name des Areals, Name, Betten und Areal des Raums</summary>
    private void ChangeHere() => Change(db =>
    {
        var other = new DistributionPosition { Id = Guid.NewGuid(), EventId = db.Events.Single(e => e.Slug == "con").Id, Name = "Eigenes", SortOrder = 9 };
        db.Add(other);
        db.DistributionPositions.Single(p => p.Event.Slug == "con" && p.Name == "Haus").Name = "Haupthaus";
        var r = db.DistributionRooms.Single(r => r.Event.Slug == "con");
        r.Name = "Orga";
        r.BedCount = 6;
        r.PositionId = other.Id;
    });

    [Fact]
    public async Task None_keeps_own_changes_but_loads_new_things()
    {
        await PullAll();
        ChangeHere();
        Change(db => db.Add(new LocationArea { Id = Guid.NewGuid(), LocationId = location.Id, Name = "Scheune", SortOrder = 2 }));

        var diff = await Diff();
        Assert.Equal(["area", "room", "new-area"], Types(diff));
        var items = diff.GetProperty("items");
        Assert.Equal("Haupthaus", items[0].GetProperty("nameChange").GetProperty("here").GetString());
        Assert.Equal("Haus", items[0].GetProperty("nameChange").GetProperty("there").GetString());
        Assert.Equal("Orga", items[1].GetProperty("nameChange").GetProperty("here").GetString());
        Assert.Equal(6, items[1].GetProperty("bedsChange").GetProperty("here").GetInt32());
        Assert.Equal(4, items[1].GetProperty("bedsChange").GetProperty("there").GetInt32());
        Assert.Equal("Eigenes", items[1].GetProperty("areaChange").GetProperty("here").GetString());
        Assert.Equal("Haupthaus", items[1].GetProperty("areaChange").GetProperty("there").GetString());

        Assert.IsType<OkObjectResult>(await Pull(diff.GetProperty("revision").GetString(), [items[2].GetProperty("key").GetString()!], []));
        Assert.Equal("Scheune", Pos("Scheune").Name);
        Assert.Equal("Haupthaus", Pos("Haupthaus").Name);
        var room = Room("Orga");
        Assert.Equal((6, Pos("Eigenes").Id), (room.BedCount, room.PositionId));
        Assert.Equal(["area", "room"], Types(await Diff()));
    }

    [Fact]
    public async Task Selection_overwrites_only_the_chosen_ones()
    {
        await PullAll();
        ChangeHere();
        Assert.IsType<OkObjectResult>(await Pull((await Diff()).GetProperty("revision").GetString(), [], [$"room:{zimmer.Id}"]));
        var room = Room("Zimmer 1");
        Assert.Equal((4, Pos("Haupthaus").Id), (room.BedCount, room.PositionId));
        Assert.Equal(["area"], Types(await Diff()));
    }

    [Fact]
    public async Task All_overwrites_everything_and_own_areas_stay()
    {
        await PullAll();
        ChangeHere();
        // Wie ältere Oberflächen: ohne Auswahl gilt alles
        await PullAll();
        Assert.Equal(["Eigenes", "Haus", "Wiese"], Read(db => db.DistributionPositions.Select(p => p.Name).OrderBy(n => n).ToArray()));
        Assert.Equal(Pos("Haus").Id, Room("Zimmer 1").PositionId);
        Assert.False((await Diff()).GetProperty("hasChanges").GetBoolean());
        // Nur diese Veranstaltung und nie die Location
        Assert.Empty(Read(db => db.DistributionPositions.Where(p => p.Event.Slug == "con2").ToList()));
        Assert.Equal(("Haus", 4), Read(db => (db.LocationAreas.Single(a => a.Id == haus.Id).Name, db.LocationRooms.Single().Capacity)));
    }

    [Fact]
    public async Task Outdated_preview_changes_nothing()
    {
        await PullAll();
        ChangeHere();
        var old = (await Diff()).GetProperty("revision").GetString();
        Change(db => db.LocationRooms.Single().Capacity = 1);
        Assert.IsType<ConflictObjectResult>(await Pull(old, null, null));
        Assert.Equal(6, Room("Orga").BedCount);
    }

    [Fact]
    public async Task Fewer_beds_fill_free_ones_first_and_update_tickets()
    {
        await PullAll();
        var room = Room("Zimmer 1");
        Change(db => db.LocationRooms.Single().Capacity = 2);
        var first = AddPerson(room.Id, 0, "Haus / Zimmer 1 (1/4)");
        var third = AddPerson(room.Id, 2, "Haus / Zimmer 1 (3/4)");
        Assert.Equal(0, (await Diff()).GetProperty("items")[0].GetProperty("losingBed").GetInt32());

        var fourth = AddPerson(room.Id, 3, "von Hand");
        var cancelled = AddPerson(room.Id, 1, "Haus / Zimmer 1 (2/4)", "Cancelled");
        // Das stornierte Bett 2 zählt als belegt: beide verlören ihr Bett
        Assert.Equal(2, (await Diff()).GetProperty("items")[0].GetProperty("losingBed").GetInt32());
        Change(db => db.DistributionAssignments.Remove(db.DistributionAssignments.Single(a => a.RegistrationId == cancelled)));
        Assert.Equal(1, (await Diff()).GetProperty("items")[0].GetProperty("losingBed").GetInt32());

        var result = Json(await Pull(null, [], [$"room:{zimmer.Id}"], remove: true));
        Assert.Equal([fourth], result.GetProperty("removedAssignments").EnumerateArray().Select(x => x.GetGuid()));
        Assert.Equal("Haus / Zimmer 1 (1/2)", Ticket(first));
        Assert.Equal("Haus / Zimmer 1 (2/2)", Ticket(third));
        Assert.Null(Ticket(fourth));
        Assert.Equal([0, 1], Read(db => db.DistributionAssignments.Select(a => a.SlotIndex).OrderBy(i => i).ToArray()));
    }

    [Fact]
    public async Task Without_removing_people_keep_their_place()
    {
        await PullAll();
        var room = Room("Zimmer 1");
        Change(db => db.LocationRooms.Single().Capacity = 1);
        AddPerson(room.Id, 0, null);
        var second = AddPerson(room.Id, 1, "von Hand");
        var result = Json(await Pull(null, [], [$"room:{zimmer.Id}"]));
        Assert.Equal(0, result.GetProperty("removedAssignments").GetArrayLength());
        Assert.Equal(2, Read(db => db.DistributionAssignments.Count()));
        Assert.Equal("von Hand", Ticket(second));
    }

    [Fact]
    public async Task Renamed_areas_change_tickets_except_manual_entries()
    {
        await PullAll();
        var inBed = AddPerson(Room("Zimmer 1").Id, 0, "Haus / Zimmer 1 (1/4)");
        var manual = AddPerson(Room("Zimmer 1").Id, 1, "Sonderplatz");
        var onMap = AddPerson(Room("Zimmer 1").Id, 2, "Haus");
        Change(db =>
        {
            db.DistributionAssignments.Remove(db.DistributionAssignments.Single(a => a.RegistrationId == onMap));
            db.Add(new DistributionMarker { Id = Guid.NewGuid(), RegistrationId = onMap, PositionId = db.DistributionPositions.Single(p => p.Event.Slug == "con" && p.Name == "Haus").Id });
            db.LocationAreas.Single(a => a.Id == haus.Id).Name = "Burgfried";
        });
        Assert.IsType<OkObjectResult>(await Pull(null, [], [$"area:{haus.Id}"]));
        Assert.Equal("Burgfried / Zimmer 1 (1/4)", Ticket(inBed));
        Assert.Equal("Sonderplatz", Ticket(manual));
        Assert.Equal("Burgfried", Ticket(onMap));
    }

    [Fact]
    public async Task Deleted_area_comes_back_only_if_chosen_and_takes_its_rooms_along()
    {
        await PullAll();
        // Wie DeletePosition: Der Raum bleibt ohne Areal zurück (in der Datenbank ON DELETE SET NULL)
        Change(db =>
        {
            db.DistributionRooms.Single().PositionId = null;
            db.DistributionPositions.Remove(db.DistributionPositions.Single(p => p.Name == "Haus"));
        });
        Assert.Equal(["new-area"], Types(await Diff()));
        Assert.IsType<OkObjectResult>(await Pull(null, [], []));
        Assert.Null(Room("Zimmer 1").PositionId);
        Assert.IsType<OkObjectResult>(await Pull(null, [$"area:{haus.Id}"], []));
        Assert.Equal(Pos("Haus").Id, Room("Zimmer 1").PositionId);
    }

    // ── In Location übernehmen ───────────────────────────────────────────────

    private static IAuthorizationService Auth(bool allowed)
    {
        var auth = Substitute.For<IAuthorizationService>();
        auth.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), "EditLocations")
            .Returns(allowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        return auth;
    }

    private Task<IActionResult> Preview(Guid id, string? target = null, string slug = "con", bool allowed = true) =>
        Run(c => c.PreviewPush(slug, id, target, Auth(allowed), default));

    private async Task<IActionResult> Push(Guid id, PushToLocationRequest request, string slug = "con", bool allowed = true)
    {
        await using var db = Db();
        var hub = new LocationHubSync(db, null!, null!, null!, new LocationHubSignal(), NullLogger<LocationHubSync>.Instance);
        return await new DistributionLocationController(db, files).Push(slug, id, request, Auth(allowed), hub, default);
    }

    private static string Revision(JsonElement preview) => preview.GetProperty("revision").GetString()!;

    /// <summary>Eigenes Areal der Veranstaltung mit zwei Räumen</summary>
    private (Guid Area, Guid R1, Guid R2) AddOwnArea(string areaName = "Zeltwiese", string? image = "/uploads/eigen.png", string first = "Platz A")
    {
        var (a, r1, r2) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Change(db =>
        {
            var ev = db.Events.Single(e => e.Slug == "con").Id;
            db.Add(new DistributionPosition { Id = a, EventId = ev, Name = areaName, BackgroundImageUrl = image, SortOrder = 5 });
            db.Add(new DistributionRoom { Id = r1, EventId = ev, PositionId = a, Name = first, BedCount = 3, SortOrder = 0, PositionDetail = "nur hier", X = 5, Y = 5 });
            db.Add(new DistributionRoom { Id = r2, EventId = ev, PositionId = a, Name = "Platz B", BedCount = 2, SortOrder = 1 });
        });
        return (a, r1, r2);
    }

    [Fact]
    public async Task New_area_goes_to_the_location_once_and_is_offered_to_other_events()
    {
        await PullAll();
        await PullAll("con2");
        var (area, r1, _) = AddOwnArea();
        var preview = Json(await Preview(area));
        Assert.False(preview.GetProperty("linked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("targetId").ValueKind);
        Assert.Equal("add", preview.GetProperty("image").GetString());
        Assert.Equal(0, preview.GetProperty("targets").GetArrayLength());
        Assert.All(preview.GetProperty("rooms").EnumerateArray(), r => Assert.Equal("new", r.GetProperty("status").GetString()));

        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(null, Revision(preview), Image: true, Rooms: [r1])));
        var saved = Read(db => db.LocationAreas.Include(a => a.Rooms).Single(a => a.Name == "Zeltwiese"));
        Assert.Equal((location.Id, "/uploads/eigen.png", 2), (saved.LocationId, saved.BackgroundImageUrl, saved.SortOrder));
        var room = Assert.Single(saved.Rooms);
        Assert.Equal(("Platz A", 3, (string?)null), (room.Name, room.Capacity, room.Notes));

        // Verknüpft: hier nichts Neues, der nicht gewählte Raum bleibt nur hier; die andere Veranstaltung bekommt es angeboten
        Assert.Equal(saved.Id, Pos("Zeltwiese").SourceAreaId);
        Assert.Equal(room.Id, Room("Platz A").SourceRoomId);
        Assert.Null(Room("Platz B").SourceRoomId);
        Assert.False((await Diff()).GetProperty("hasChanges").GetBoolean());
        Assert.Equal(["new-area", "new-room"], Types(await Diff("con2")));
        Assert.DoesNotContain("Zeltwiese", Read(db => db.DistributionPositions.Where(p => p.Event.Slug == "con2").Select(p => p.Name).ToList()));

        // Zweiter Versuch mit der alten Vorschau legt nichts doppelt an, eine neue kennt die Verknüpfung
        Assert.IsType<ConflictObjectResult>(await Push(area, new PushToLocationRequest(null, Revision(preview), Rooms: [r1])));
        Assert.Equal(1, Read(db => db.LocationAreas.Count(a => a.Name == "Zeltwiese")));
        var again = Json(await Preview(area, "new"));
        Assert.True(again.GetProperty("linked").GetBoolean());
        Assert.Equal(saved.Id, again.GetProperty("targetId").GetGuid());
        Assert.Equal("same", again.GetProperty("image").GetString());
        Assert.Equal(["linked", "new"], again.GetProperty("rooms").EnumerateArray().Select(r => r.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Same_names_are_linked_and_overwritten_only_on_request()
    {
        // Haus noch nicht geladen, aber hier von Hand angelegt; andere Schreibweise und Bettenzahl
        var (area, r1, r2) = AddOwnArea(" haus", "/uploads/neu.png", "zimmer 1");
        var preview = Json(await Preview(area));
        Assert.Equal(haus.Id, preview.GetProperty("targetId").GetGuid());
        Assert.Equal("replace", preview.GetProperty("image").GetString());
        var rooms = preview.GetProperty("rooms");
        Assert.Equal(("link", true, 4), (rooms[0].GetProperty("status").GetString(), rooms[0].GetProperty("changed").GetBoolean(), rooms[0].GetProperty("thereBeds").GetInt32()));

        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(haus.Id, Revision(preview))));
        Assert.Equal(("Haus", "/uploads/haus.png"), Read(db => db.LocationAreas.Where(a => a.Id == haus.Id).Select(a => new ValueTuple<string, string?>(a.Name, a.BackgroundImageUrl)).Single()));
        Assert.Equal(("Zimmer 1", 4), Read(db => (db.LocationRooms.Single().Name, db.LocationRooms.Single().Capacity)));
        Assert.Equal(zimmer.Id, Room("zimmer 1").SourceRoomId);
        // Nichts doppelt: nur noch die Abweichungen (und die Wiese)
        Assert.Equal(["area", "room", "new-area"], Types(await Diff()));

        // Auf Wunsch überschreiben: Name, Grundriss (Lizenz gilt nicht mehr), Raum; Hinweise am Raum bleiben
        Change(db => { var a = db.LocationAreas.Single(a => a.Id == haus.Id); a.FloorPlanLicense = "CC0-1.0"; a.FloorPlanAuthor = "Mira"; a.FloorPlanAiGenerated = true; });
        preview = Json(await Preview(area));
        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(haus.Id, Revision(preview), true, true, [r1, r2])));
        var saved = Read(db => db.LocationAreas.Include(a => a.Rooms).Single(a => a.Id == haus.Id));
        Assert.Equal((" haus", "/uploads/neu.png", null, null, false), (saved.Name, saved.BackgroundImageUrl, saved.FloorPlanLicense, saved.FloorPlanAuthor, saved.FloorPlanAiGenerated));
        Assert.Equal(["Platz B:2:", "zimmer 1:3:Etagenbetten"], saved.Rooms.Select(r => $"{r.Name}:{r.Capacity}:{r.Notes}").OrderBy(x => x, StringComparer.Ordinal));
        files.Received(1).TryDelete("/uploads/haus.png");
        files.DidNotReceive().TryDelete("/uploads/neu.png");
        Assert.Equal(["new-area"], Types(await Diff()));
    }

    [Fact]
    public async Task Old_image_stays_while_another_event_uses_it()
    {
        await PullAll("con2");
        var (area, _, _) = AddOwnArea("Haus", "/uploads/neu.png");
        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(haus.Id, Revision(Json(await Preview(area))), Image: true)));
        Assert.Equal("/uploads/haus.png", Pos("Haus", "con2").BackgroundImageUrl);
        files.DidNotReceiveWithAnyArgs().TryDelete(default!);
    }

    [Fact]
    public async Task Target_can_be_chosen_but_not_one_that_is_taken()
    {
        await PullAll();
        Change(db => db.DistributionPositions.Remove(db.DistributionPositions.Single(p => p.Name == "Wiese")));
        var (area, _, _) = AddOwnArea();
        var preview = Json(await Preview(area, wiese.Id.ToString()));
        Assert.Equal(["Wiese"], preview.GetProperty("targets").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.Equal("Wiese", preview.GetProperty("nameChange").GetProperty("there").GetString());
        // Haus gehört schon zu einem anderen Areal dieser Veranstaltung
        Assert.IsType<ConflictObjectResult>(await Preview(area, haus.Id.ToString()));
        Assert.IsType<ConflictObjectResult>(await Preview(area, "quatsch"));
        Assert.IsType<ConflictObjectResult>(await Push(area, new PushToLocationRequest(haus.Id, Revision(preview))));
        // Vorschau für die Wiese gilt nicht für ein neues Areal
        Assert.IsType<ConflictObjectResult>(await Push(area, new PushToLocationRequest(null, Revision(preview))));
        Assert.Equal(2, Read(db => db.LocationAreas.Count()));
        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(wiese.Id, Revision(preview))));
        Assert.Equal(wiese.Id, Pos("Zeltwiese").SourceAreaId);
    }

    [Fact]
    public async Task Room_moved_to_an_own_area_is_not_created_twice()
    {
        await PullAll();
        var (area, r1, r2) = AddOwnArea();
        Change(db => db.DistributionRooms.Single(r => r.Name == "Zimmer 1").PositionId = area);
        var moved = Room("Zimmer 1");
        var preview = Json(await Preview(area));
        var entry = preview.GetProperty("rooms").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == moved.Id);
        Assert.Equal(("linked", "Haus"), (entry.GetProperty("status").GetString(), entry.GetProperty("thereArea").GetString()));
        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(null, Revision(preview), Rooms: [moved.Id, r1, r2])));
        Assert.Equal(haus.Id, Read(db => db.LocationRooms.Single(r => r.Name == "Zimmer 1").LocationAreaId));
        Assert.Equal(3, Read(db => db.LocationRooms.Count()));
    }

    [Fact]
    public async Task Needs_the_right_to_edit_locations_a_location_and_the_own_event()
    {
        var (area, _, _) = AddOwnArea();
        var revision = Revision(Json(await Preview(area)));
        Assert.Equal(403, Assert.IsType<ObjectResult>(await Preview(area, allowed: false)).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>(await Push(area, new PushToLocationRequest(null, revision), allowed: false)).StatusCode);
        Assert.IsType<NotFoundResult>(await Preview(area, slug: "con2"));
        Assert.IsType<NotFoundResult>(await Push(area, new PushToLocationRequest(null, revision), "con2"));
        Change(db => db.Events.Single(e => e.Slug == "con").LocationId = null);
        Assert.IsType<BadRequestObjectResult>(await Preview(area));
        Assert.IsType<BadRequestObjectResult>(await Push(area, new PushToLocationRequest(null, revision)));
        Assert.IsType<BadRequestObjectResult>(await Pull(null, null, null));
        Assert.Equal(JsonValueKind.Null, (await Diff()).GetProperty("locationName").ValueKind);
        Assert.Equal(2, Read(db => db.LocationAreas.Count()));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]   // "nicht pushen"
    [InlineData(false, true, false)]   // vom Hub gezogen
    public async Task Hub_gets_the_change_only_from_own_pushed_locations(bool disabled, bool pulled, bool expected)
    {
        Change(db =>
        {
            db.Add(new LocationHub { Id = Guid.NewGuid(), Name = "Hub", BaseUrl = "https://hub.example", Status = LocationHubStatus.Active });
            var l = db.Locations.Single();
            l.HubPushDisabled = disabled;
            l.PulledRecordId = pulled ? Guid.NewGuid() : null;
        });
        var (area, _, _) = AddOwnArea();
        var preview = Json(await Preview(area));
        Assert.Equal((expected, pulled), (preview.GetProperty("hubPush").GetBoolean(), preview.GetProperty("pulled").GetBoolean()));
        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(null, Revision(preview))));
        Assert.Equal(expected, Read(db => db.LocationHubLinks.Any(l => l.Dirty)));
    }

    [Fact]
    public async Task Only_linking_does_not_touch_the_location()
    {
        Change(db => db.Add(new LocationHub { Id = Guid.NewGuid(), Name = "Hub", BaseUrl = "https://hub.example", Status = LocationHubStatus.Active }));
        var (area, _, _) = AddOwnArea("Wiese");
        Assert.IsType<OkObjectResult>(await Push(area, new PushToLocationRequest(wiese.Id, Revision(Json(await Preview(area))))));
        Assert.Equal(wiese.Id, Pos("Wiese").SourceAreaId);
        Assert.False(Read(db => db.LocationHubLinks.Any()));
        Assert.Null(Read(db => db.LocationAreas.Single(a => a.Id == wiese.Id).BackgroundImageUrl));
    }

    // ── Hinweis auf Neuerungen ausblenden (Spielerverteilung), wieder einblenden bei der Location ──

    private async Task<T> RunLocations<T>(Func<LocationsController, Task<T>> action)
    {
        await using var db = Db();
        return await action(new LocationsController(db, null!, null!, null!));
    }

    [Fact]
    public async Task Hide_news_per_event_and_show_again_at_the_location()
    {
        Assert.False((await Diff()).GetProperty("hidden").GetBoolean());
        Assert.IsType<NoContentResult>(await Run(c => c.HideLocationNews("con", default)));
        var diff = await Diff();
        Assert.True(diff.GetProperty("hidden").GetBoolean());
        Assert.True(diff.GetProperty("hasChanges").GetBoolean());   // Neuerungen bleiben, nur der Hinweis ist weg
        Assert.False((await Diff("con2")).GetProperty("hidden").GetBoolean());

        // Zweimal ausblenden behält den ersten Zeitpunkt
        var first = Read(db => db.Events.Single(e => e.Slug == "con").LocationNewsHiddenAt);
        await Run(c => c.HideLocationNews("con", default));
        Assert.Equal(first, Read(db => db.Events.Single(e => e.Slug == "con").LocationNewsHiddenAt));

        var list = Json(await RunLocations(c => c.HiddenNews(location.Id, default)));
        Assert.Equal(["con"], list.EnumerateArray().Select(e => e.GetProperty("slug").GetString()!).ToArray());

        var eventId = Read(db => db.Events.Single(e => e.Slug == "con").Id);
        Assert.IsType<NoContentResult>(await RunLocations(c => c.ShowNews(location.Id, eventId, default)));
        Assert.False((await Diff()).GetProperty("hidden").GetBoolean());
        Assert.Empty(Json(await RunLocations(c => c.HiddenNews(location.Id, default))).EnumerateArray());
    }

    [Fact]
    public async Task Show_news_only_for_events_of_this_location()
    {
        await Run(c => c.HideLocationNews("con", default));
        var eventId = Read(db => db.Events.Single(e => e.Slug == "con").Id);
        Assert.IsType<NotFoundResult>(await RunLocations(c => c.ShowNews(Guid.NewGuid(), eventId, default)));
        Assert.True((await Diff()).GetProperty("hidden").GetBoolean());
    }

    [Fact]
    public async Task Hide_news_needs_a_location()
    {
        Change(db => db.Events.Single(e => e.Slug == "con2").LocationId = null);
        Assert.IsType<BadRequestObjectResult>(await Run(c => c.HideLocationNews("con2", default)));
        Assert.IsType<NotFoundResult>(await Run(c => c.HideLocationNews("gibt-es-nicht", default)));
    }

    // ── Neuerungen im Hub (eigene Leiste, geladen wird im Location-Modul) ───

    private static JsonElement? HubNews(JsonElement diff) =>
        diff.GetProperty("hubNews").ValueKind == JsonValueKind.Null ? null : diff.GetProperty("hubNews");

    private Guid AddHub(bool enabled = true)
    {
        var id = Guid.NewGuid();
        Change(db => db.Add(new LocationHub { Id = id, Name = "Larp-Locations", BaseUrl = "https://hub.example", Enabled = enabled }));
        return id;
    }

    [Fact]
    public async Task Hub_news_of_a_pulled_location_are_their_own_notice()
    {
        var hub = AddHub();
        Change(db => { var l = db.Locations.Single(); l.PulledFromHubId = hub; l.PulledRecordId = Guid.NewGuid(); });
        var diff = await Diff();
        Assert.Null(HubNews(diff));
        Assert.Equal(location.Id, diff.GetProperty("locationId").GetGuid());

        Change(db => db.Locations.Single().HubUpdateRevision = 7);
        diff = await Diff();
        Assert.Equal("update", HubNews(diff)!.Value.GetProperty("kind").GetString());
        // Unabhängig von den Änderungen der gespeicherten Informationen, auch wenn deren Hinweis ausgeblendet ist
        Assert.True(diff.GetProperty("hasChanges").GetBoolean());
        Assert.IsType<NoContentResult>(await Run(c => c.HideLocationNews("con", default)));
        Assert.NotNull(HubNews(await Diff()));

        // Hub abgeschaltet: kein Hinweis
        Change(db => db.LocationHubs.Single().Enabled = false);
        Assert.Null(HubNews(await Diff()));
    }

    [Fact]
    public async Task Hub_news_of_an_own_location_are_open_variants()
    {
        var hub = AddHub();
        var variants = HubVariants.Write([new HubVariant(Guid.NewGuid(), 1, DateTime.UtcNow, "Quelle", "Mira"), new HubVariant(Guid.NewGuid(), 1, DateTime.UtcNow, "Quelle", "Jo")]);
        Change(db => db.Add(new LocationHubLink { Id = Guid.NewGuid(), LocationId = location.Id, HubId = hub, HubRecordId = Guid.NewGuid(), VariantsJson = variants }));
        var news = HubNews(await Diff())!.Value;
        Assert.Equal(("variants", 2), (news.GetProperty("kind").GetString(), news.GetProperty("count").GetInt32()));

        Change(db => db.LocationHubLinks.Single().Withdraw = true);
        Assert.Null(HubNews(await Diff()));
    }

    [Fact]
    public async Task Without_location_there_are_no_hub_news()
    {
        Change(db => db.Events.Single(e => e.Slug == "con").LocationId = null);
        var diff = await Diff();
        Assert.Null(HubNews(diff));
        Assert.Equal(JsonValueKind.Null, diff.GetProperty("locationId").ValueKind);
    }

    // ── Grundriss automatisch an die Location ────────────────────────────────

    private LocationHubSync HubSync(AppDbContext db) => new(db, Substitute.For<IHttpClientFactory>(), new EphemeralDataProtectionProvider(),
        new ConfigurationBuilder().Build(), new LocationHubSignal(), NullLogger<LocationHubSync>.Instance);

    private async Task<JsonElement> UploadPlan(Guid positionId, string url, string slug = "con")
    {
        files.SaveImageAsync(default, default, default!, default).ReturnsForAnyArgs(url);
        await using var db = Db();
        var file = new FormFile(new MemoryStream([1, 2, 3]), 0, 3, "file", "plan.png");
        return Json(await new PlayerDistributionController(db, files).UploadPositionBackground(slug, positionId, file, HubSync(db), default));
    }

    private LocationArea Area(Guid id) => Read(db => db.LocationAreas.Single(a => a.Id == id));

    [Fact]
    public async Task New_floor_plan_of_a_linked_area_is_saved_at_the_location()
    {
        await PullAll();
        Change(db => { var a = db.LocationAreas.Single(a => a.Id == haus.Id); a.FloorPlanLicense = "CC0-1.0"; a.FloorPlanAuthor = "Mira"; });
        var before = Read(db => db.Locations.Single().UpdatedAt);

        var result = await UploadPlan(Pos("Haus").Id, "/uploads/neu.png");
        Assert.True(result.GetProperty("savedAtLocation").GetBoolean());
        var saved = Area(haus.Id);
        // Neue Datei: Lizenz und Urheber gelten nicht mehr
        Assert.Equal(("/uploads/neu.png", null, null), (saved.BackgroundImageUrl, saved.FloorPlanLicense, saved.FloorPlanAuthor));
        Assert.True(Read(db => db.Locations.Single().UpdatedAt) > before);
        files.Received(1).TryDelete("/uploads/haus.png");
        files.DidNotReceive().TryDelete("/uploads/neu.png");
        // Kein Hinweis auf Änderungen: der Grundriss gehört nicht zum Abgleich
        Assert.Empty(Types(await Diff()));

        // Auch beim Ergänzen: ein Areal ohne Grundriss bekommt ihn
        var wieseUrl = "/uploads/wiese.png";
        Assert.True((await UploadPlan(Pos("Wiese").Id, wieseUrl)).GetProperty("savedAtLocation").GetBoolean());
        Assert.Equal(wieseUrl, Area(wiese.Id).BackgroundImageUrl);
    }

    [Fact]
    public async Task Old_floor_plan_stays_while_another_event_uses_it()
    {
        await PullAll();
        await PullAll("con2");
        await UploadPlan(Pos("Haus").Id, "/uploads/neu.png");
        Assert.Equal("/uploads/neu.png", Area(haus.Id).BackgroundImageUrl);
        Assert.Equal("/uploads/haus.png", Pos("Haus", "con2").BackgroundImageUrl);
        files.DidNotReceiveWithAnyArgs().TryDelete(default!);
    }

    [Fact]
    public async Task Own_areas_and_other_locations_keep_their_floor_plan()
    {
        // Eigenes Areal der Veranstaltung, nicht verknüpft: die Location bleibt, wie sie ist
        var (own, _, _) = AddOwnArea("Zeltwiese", null);
        Assert.False((await UploadPlan(own, "/uploads/zelt.png")).GetProperty("savedAtLocation").GetBoolean());
        Assert.Equal(["/uploads/haus.png"], Read(db => db.LocationAreas.Where(a => a.BackgroundImageUrl != null).Select(a => a.BackgroundImageUrl!).ToArray()));

        // Die Veranstaltung ist inzwischen an einer anderen Location: das alte Areal bleibt unberührt
        await PullAll();
        var other = new Location { Id = Guid.NewGuid(), Name = "Anderswo" };
        Change(db => { db.Add(other); db.Events.Single(e => e.Slug == "con").LocationId = other.Id; });
        Assert.False((await UploadPlan(Pos("Haus").Id, "/uploads/neu.png")).GetProperty("savedAtLocation").GetBoolean());
        Assert.Equal("/uploads/haus.png", Area(haus.Id).BackgroundImageUrl);
    }
}
