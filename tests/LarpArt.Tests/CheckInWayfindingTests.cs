using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

// Wegweiser im Check-In: Karten der Spielerverteilung und Platz je Anmeldung (Bett, Platz auf dem Plan, frei auf der Karte)
public class CheckInWayfindingTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Event ev = new() { Id = Guid.NewGuid(), Title = "Con", Slug = "con", StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow };

    public CheckInWayfindingTests()
    {
        db.Add(ev);
        db.SaveChanges();
    }

    private Registration Person(bool deleted = false)
    {
        var r = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Mia", LastName = "Muster", Email = "mia@example.com", Address = "Weg 1",
            Status = "Paid", CryptCode = Guid.NewGuid().ToString("N"), CreatedAt = DateTime.UtcNow, IsDeleted = deleted,
        };
        db.Add(r);
        return r;
    }

    private DistributionPosition Area(string name, string? image = null, int sort = 0)
    {
        var p = new DistributionPosition { Id = Guid.NewGuid(), EventId = ev.Id, Name = name, BackgroundImageUrl = image, SortOrder = sort };
        db.Add(p);
        return p;
    }

    [Fact]
    public async Task Bed_in_a_room_on_the_map()
    {
        var area = Area("Haupthaus", "/uploads/distribution-bg/haus.webp");
        var room = new DistributionRoom { Id = Guid.NewGuid(), EventId = ev.Id, PositionId = area.Id, Name = "Zimmer 3", BedCount = 4, X = 25, Y = 60 };
        var mia = Person();
        db.AddRange(room, new DistributionAssignment { Id = Guid.NewGuid(), RoomId = room.Id, RegistrationId = mia.Id, SlotIndex = 1 });
        await db.SaveChangesAsync();

        var data = await CheckInWayfinding.LoadAsync(db, ev.Id, default);

        var a = Assert.Single(data.Areas);
        Assert.Equal(("Haupthaus", "/uploads/distribution-bg/haus.webp"), (a.Name, a.ImageUrl));
        Assert.Null(a.Plan);
        Assert.Equal(new WayfindingRoomDto(room.Id, "Zimmer 3", 25, 60), Assert.Single(a.Rooms));
        var place = Assert.Single(data.Places);
        Assert.Equal(new WayfindingPlaceDto(mia.Id, area.Id, "Haupthaus / Zimmer 3 (2/4)", 25, 60, room.Id, null), place);
    }

    [Fact]
    public async Task Room_without_place_on_the_map_has_only_the_label()
    {
        var area = Area("Haupthaus");
        var room = new DistributionRoom { Id = Guid.NewGuid(), EventId = ev.Id, PositionId = area.Id, Name = "Kammer", BedCount = 1 };
        var loose = new DistributionRoom { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Ohne Areal", BedCount = 1, X = 10, Y = 10 };
        var mia = Person();
        var tom = Person();
        db.AddRange(room, loose,
            new DistributionAssignment { Id = Guid.NewGuid(), RoomId = room.Id, RegistrationId = mia.Id },
            new DistributionAssignment { Id = Guid.NewGuid(), RoomId = loose.Id, RegistrationId = tom.Id });
        await db.SaveChangesAsync();

        var data = await CheckInWayfinding.LoadAsync(db, ev.Id, default);

        Assert.Empty(Assert.Single(data.Areas).Rooms);
        var forMia = data.Places.Single(p => p.RegistrationId == mia.Id);
        Assert.Equal((area.Id, "Haupthaus / Kammer", (double?)null, (double?)null), (forMia.AreaId, forMia.Label, forMia.X, forMia.Y));
        var forTom = data.Places.Single(p => p.RegistrationId == tom.Id);
        Assert.Equal(((Guid?)null, "Ohne Areal", (double?)null), (forTom.AreaId, forTom.Label, forTom.X));
    }

    [Fact]
    public async Task Place_on_a_drawn_plot_and_free_on_the_map()
    {
        var area = Area("Zeltwiese");
        var plot = new SitePlanShape
        {
            Id = Guid.NewGuid(), Kind = "pitch", Name = "Platz 7", Assignable = true, Distances = true,
            Points = [[0, 0], [50, 0], [50, 40], [0, 40]],
        };
        var doc = new SitePlanDocument { Width = 1000, Height = 600, UnitsPerMeter = 10, Shapes = [plot] };
        db.Add(new SitePlan { PositionId = area.Id, Json = doc.ToJson(), UpdatedAt = DateTime.UtcNow });
        var mia = Person();
        var tom = Person();
        db.AddRange(
            new DistributionMarker { Id = Guid.NewGuid(), PositionId = area.Id, RegistrationId = mia.Id, ShapeId = plot.Id, X = 2.5, Y = 3 },
            new DistributionMarker { Id = Guid.NewGuid(), PositionId = area.Id, RegistrationId = tom.Id, X = 80, Y = 70 });
        await db.SaveChangesAsync();

        var data = await CheckInWayfinding.LoadAsync(db, ev.Id, default);

        var a = Assert.Single(data.Areas);
        Assert.Equal(plot.Id, Assert.Single(a.Plan!.Shapes).Id);
        Assert.Equal(new WayfindingPlaceDto(mia.Id, area.Id, "Platz 7", 2.5, 3, null, plot.Id), data.Places.Single(p => p.RegistrationId == mia.Id));
        Assert.Equal(new WayfindingPlaceDto(tom.Id, area.Id, "Zeltwiese", 80, 70, null, null), data.Places.Single(p => p.RegistrationId == tom.Id));
    }

    [Fact]
    public async Task Deleted_registrations_and_other_events_stay_out()
    {
        var area = Area("Wiese");
        var other = new Event { Id = Guid.NewGuid(), Title = "Andere", Slug = "andere", StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow };
        var otherArea = new DistributionPosition { Id = Guid.NewGuid(), EventId = other.Id, Name = "Fremd" };
        var gone = Person(deleted: true);
        db.AddRange(other, otherArea,
            new DistributionMarker { Id = Guid.NewGuid(), PositionId = area.Id, RegistrationId = gone.Id, X = 1, Y = 1 });
        await db.SaveChangesAsync();

        var data = await CheckInWayfinding.LoadAsync(db, ev.Id, default);

        Assert.Equal("Wiese", Assert.Single(data.Areas).Name);
        Assert.Empty(data.Places);
    }

    [Fact]
    public async Task Areas_in_the_order_of_the_distribution()
    {
        Area("B", sort: 2);
        Area("A", sort: 1);
        await db.SaveChangesAsync();

        var data = await CheckInWayfinding.LoadAsync(db, ev.Id, default);

        Assert.Equal(["A", "B"], data.Areas.Select(a => a.Name));
    }

    [Fact]
    public void ETag_changes_with_the_content()
    {
        Assert.Equal(CheckInWayfinding.ETagOf([1, 2, 3]), CheckInWayfinding.ETagOf([1, 2, 3]));
        Assert.NotEqual(CheckInWayfinding.ETagOf([1, 2, 3]), CheckInWayfinding.ETagOf([1, 2, 4]));
        Assert.StartsWith("\"", CheckInWayfinding.ETagOf([1]));
    }
}
