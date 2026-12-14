using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Gezeichnete Pläne: Speichern, Personen auf Plätzen, Vorlagen an der Location, gemeinsam genutzte Bilddateien
public class SitePlansTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IFileStorageService files = Substitute.For<IFileStorageService>();

    private SitePlansController Plans => new(db, files);
    private PlayerDistributionController Distribution => new(db, files);

    private (Event Ev, DistributionPosition Position) AddEvent(string slug = "con", Guid? locationId = null, string? image = null)
    {
        var ev = new Event { Id = Guid.NewGuid(), Title = slug, Slug = slug, LocationId = locationId, StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow };
        var pos = new DistributionPosition { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Zeltwiese", BackgroundImageUrl = image };
        db.AddRange(ev, pos);
        db.SaveChanges();
        return (ev, pos);
    }

    private Location AddLocation(string name = "Burg")
    {
        var l = new Location { Id = Guid.NewGuid(), Name = name, Address = "Weg 1" };
        db.Add(l);
        db.SaveChanges();
        return l;
    }

    private Registration AddPerson(Event ev)
    {
        var r = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Mia", LastName = "Muster", Email = "mia@example.com", Address = "Weg 1",
            Status = "Paid", CryptCode = Guid.NewGuid().ToString("N"), CreatedAt = DateTime.UtcNow,
        };
        db.Add(r);
        db.SaveChanges();
        return r;
    }

    private static SitePlanShape Plot(string name, int? capacity = null) => new()
    {
        Id = Guid.NewGuid(), Kind = "pitch", Name = name, Assignable = true, Distances = true, Capacity = capacity,
        Points = [[0, 0], [50, 0], [50, 40], [0, 40]],
    };

    private static SitePlanDocument Doc(params SitePlanShape[] shapes) => new() { Width = 1000, Height = 600, UnitsPerMeter = 10, Shapes = [.. shapes] };

    private async Task<int> SaveAsync(DistributionPosition pos, SitePlanDocument doc, int revision = 0, string slug = "con")
    {
        var result = Assert.IsType<OkObjectResult>(await Plans.SavePlan(slug, pos.Id, new SaveSitePlanRequest(revision, doc), default));
        return JsonSerializer.SerializeToElement(result.Value).GetProperty("Revision").GetInt32();
    }

    // Mit bzw. ohne eine Rolle für alle Veranstaltungen (nur damit lassen sich Vorlagen ersetzen)
    private static IAuthorizationService Auth(bool allowed)
    {
        var auth = Substitute.For<IAuthorizationService>();
        auth.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(allowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        return auth;
    }
    private static readonly IAuthorizationService Allowed = Auth(true);

    [Fact]
    public async Task Saved_plan_comes_back_unchanged()
    {
        var (_, pos) = AddEvent();
        var plot = Plot("Zeltplatz 1", 4);
        plot.Color = "#AA00ff";
        plot.Curved = true;
        plot.KeepShape = true;
        var way = new SitePlanShape { Id = Guid.NewGuid(), Kind = "way", Name = "Hauptweg", Width = 2, Points = [[0, 0], [10.25, 99]] };
        var doc = Doc(plot, way);
        doc.ImageStretch = 1.25;
        Assert.Equal(1, await SaveAsync(pos, doc));

        var json = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(await Plans.GetPlans("con", default)).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"unitsPerMeter\":10", json);
        Assert.Contains("\"points\":[[0,0],[10.25,99]]", json);
        Assert.Contains("\"capacity\":4", json);
        Assert.Contains("\"imageStretch\":1.25", json);
        Assert.Contains("\"keepShape\":true", json);
        // Ältere Pläne ohne die Angabe: aus
        Assert.False(SitePlanDocument.Parse("{\"width\":1000,\"height\":600,\"shapes\":[{\"kind\":\"pitch\"}]}").Shapes.Single().KeepShape);
        Assert.DoesNotContain("takesPeople", json);
        Assert.Empty((IEnumerable<object>)Assert.IsType<OkObjectResult>(await Plans.GetPlans("andere", default)).Value!);
    }

    [Fact]
    public void Older_plans_without_stretch_stay_undistorted()
    {
        Assert.Equal(1, SitePlanDocument.Parse("{\"width\":1000,\"height\":600}").ImageStretch);
        Assert.Equal(2.5, SitePlanDocument.Parse("{\"width\":1000,\"height\":600,\"imageStretch\":2.5}").ImageStretch);
    }

    public static TheoryData<string, Action<SitePlanDocument>> Invalid => new()
    {
        { "Format", d => d.Format = "pnp-display.map-draft" },
        { "Größe", d => d.Width = 0 },
        { "Maßstab", d => d.UnitsPerMeter = 0 },
        { "Maßstab NaN", d => d.UnitsPerMeter = double.NaN },
        { "Streckung 0", d => d.ImageStretch = 0 },
        { "Streckung NaN", d => d.ImageStretch = double.NaN },
        { "Art", d => d.Shapes[0].Kind = "<script>" },
        { "zwei Punkte", d => d.Shapes[0].Points = [[0, 0], [1, 1]] },
        { "Punkt mit drei Werten", d => d.Shapes[0].Points[0] = [1, 2, 3] },
        { "Punkt fehlt", d => d.Shapes[0].Points[0] = null! },
        { "Punkt weit draußen", d => d.Shapes[0].Points[0] = [1e9, 0] },
        { "Fläche mit Wegbreite", d => d.Shapes[0].Width = 2 },
        { "Weg ohne Breite", d => d.Shapes[0].Kind = "way" },
        { "Platzzahl", d => d.Shapes[0].Capacity = 0 },
        { "Farbe", d => d.Shapes[0].Color = "red;}" },
        { "doppelte Id", d => d.Shapes.Add(d.Shapes[0]) },
        { "Name zu lang", d => d.Shapes[0].Name = new string('x', 121) },
        { "leeres Element", d => d.Shapes.Add(null!) },
        { "keine Elemente", d => d.Shapes = null! },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Invalid_plans_are_rejected(string what, Action<SitePlanDocument> change)
    {
        var (_, pos) = AddEvent();
        var doc = Doc(Plot("A"));
        Assert.Null(doc.Validate());
        change(doc);
        Assert.True(await Plans.SavePlan("con", pos.Id, new SaveSitePlanRequest(0, doc), default) is BadRequestObjectResult, what);
        Assert.Empty(db.SitePlans);
    }

    [Fact]
    public async Task Saving_an_outdated_plan_needs_force()
    {
        var (_, pos) = AddEvent();
        await SaveAsync(pos, Doc(Plot("A")));
        await SaveAsync(pos, Doc(Plot("B")), revision: 1);

        Assert.IsType<ConflictObjectResult>(await Plans.SavePlan("con", pos.Id, new SaveSitePlanRequest(1, Doc()), default));
        Assert.Equal("B", SitePlanDocument.Parse(db.SitePlans.Single().Json).Shapes.Single().Name);

        Assert.IsType<OkObjectResult>(await Plans.SavePlan("con", pos.Id, new SaveSitePlanRequest(1, Doc(), Force: true), default));
        Assert.Empty(SitePlanDocument.Parse(db.SitePlans.Single().Json).Shapes);
    }

    [Fact]
    public async Task Plans_of_other_events_are_out_of_reach()
    {
        AddEvent();
        var (_, foreign) = AddEvent("con2");
        Assert.IsType<NotFoundResult>(await Plans.SavePlan("con", foreign.Id, new SaveSitePlanRequest(0, Doc()), default));
    }

    [Fact]
    public async Task Only_camp_groups_of_the_event_are_stored()
    {
        var (ev, pos) = AddEvent();
        var (other, _) = AddEvent("con2");
        var own = new CampGroup { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Nord" };
        var foreign = new CampGroup { Id = Guid.NewGuid(), EventId = other.Id, Name = "Fremd" };
        db.AddRange(own, foreign);
        await db.SaveChangesAsync();
        var a = Plot("A"); a.CampGroupId = own.Id;
        var b = Plot("B"); b.CampGroupId = foreign.Id;

        await SaveAsync(pos, Doc(a, b));

        var saved = SitePlanDocument.Parse(db.SitePlans.Single().Json).Shapes;
        Assert.Equal([own.Id, null], saved.Select(s => s.CampGroupId));
    }

    [Fact]
    public async Task People_live_on_plots_until_they_are_full()
    {
        var (ev, pos) = AddEvent();
        var plot = Plot("Zeltplatz 4", capacity: 1);
        var open = Plot("Wiese");
        var closed = Plot("Sperrfläche"); closed.Assignable = false;
        await SaveAsync(pos, Doc(plot, open, closed));
        var mia = AddPerson(ev);
        var ben = AddPerson(ev);

        Assert.IsType<NoContentResult>(await Distribution.SetMarker("con", mia.Id, new MarkerRequest(pos.Id, 10, 10, plot.Id), default));
        Assert.Equal("Zeltplatz 4", mia.AssignedRoom);
        // Innerhalb des Platzes verschieben zählt nicht doppelt
        Assert.IsType<NoContentResult>(await Distribution.SetMarker("con", mia.Id, new MarkerRequest(pos.Id, 11, 11, plot.Id), default));

        Assert.IsType<ConflictObjectResult>(await Distribution.SetMarker("con", ben.Id, new MarkerRequest(pos.Id, 10, 10, plot.Id), default));
        Assert.IsType<NotFoundObjectResult>(await Distribution.SetMarker("con", ben.Id, new MarkerRequest(pos.Id, 10, 10, closed.Id), default));
        Assert.Null(ben.AssignedRoom);

        // Ohne Platzzahl keine Grenze; Stornierte zählen nicht mit
        Assert.IsType<NoContentResult>(await Distribution.SetMarker("con", ben.Id, new MarkerRequest(pos.Id, 10, 10, open.Id), default));
        mia.Status = "Cancelled";
        await db.SaveChangesAsync();
        Assert.IsType<NoContentResult>(await Distribution.SetMarker("con", ben.Id, new MarkerRequest(pos.Id, 10, 10, plot.Id), default));

        // Frei auf den Plan
        await Distribution.SetMarker("con", ben.Id, new MarkerRequest(pos.Id, 50, 50), default);
        Assert.Equal("Zeltwiese", ben.AssignedRoom);
        Assert.Null((await db.DistributionMarkers.SingleAsync(m => m.RegistrationId == ben.Id)).ShapeId);
    }

    [Fact]
    public async Task Renaming_and_deleting_plots_updates_tickets_but_keeps_manual_entries()
    {
        var (ev, pos) = AddEvent();
        var plot = Plot("Zeltplatz 4");
        await SaveAsync(pos, Doc(plot));
        var mia = AddPerson(ev);
        var ben = AddPerson(ev);
        foreach (var r in new[] { mia, ben })
            await Distribution.SetMarker("con", r.Id, new MarkerRequest(pos.Id, 10, 20, plot.Id), default);
        ben.AssignedRoom = "Sanizelt";   // von Hand im Ticket
        await db.SaveChangesAsync();

        plot.Name = " Wolfslager ";
        await SaveAsync(pos, Doc(plot), revision: 1);
        Assert.Equal("Wolfslager", mia.AssignedRoom);
        Assert.Equal("Sanizelt", ben.AssignedRoom);

        await SaveAsync(pos, Doc(), revision: 2);
        Assert.Equal("Zeltwiese", mia.AssignedRoom);
        Assert.Equal("Sanizelt", ben.AssignedRoom);
        Assert.All(db.DistributionMarkers, m => { Assert.Null(m.ShapeId); Assert.Equal((10d, 20d), (m.X, m.Y)); });
    }

    [Fact]
    public async Task Template_moves_plan_and_image_to_another_event_without_camp_groups()
    {
        var location = AddLocation();
        var (ev, pos) = AddEvent(locationId: location.Id, image: "/uploads/karte.png");
        var (_, target) = AddEvent("con2", image: "/uploads/alt.png");
        var camp = new CampGroup { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Nord" };
        db.Add(camp);
        await db.SaveChangesAsync();
        var plot = Plot("Platz 1"); plot.CampGroupId = camp.Id;
        var stretched = Doc(plot);
        stretched.ImageStretch = 1.5;
        await SaveAsync(pos, stretched);

        Assert.IsType<OkObjectResult>(await Plans.SaveTemplate("con", pos.Id, new SaveSitePlanTemplateRequest("Sommer"), Allowed, default));
        Assert.IsType<ConflictObjectResult>(await Plans.SaveTemplate("con", pos.Id, new SaveSitePlanTemplateRequest("SOMMER"), Allowed, default));
        Assert.Equal(403, ((ObjectResult)await Plans.SaveTemplate("con", pos.Id, new SaveSitePlanTemplateRequest("Sommer", Replace: true), Auth(false), default)).StatusCode);
        Assert.IsType<OkObjectResult>(await Plans.SaveTemplate("con", pos.Id, new SaveSitePlanTemplateRequest("Sommer", Replace: true), Allowed, default));
        var template = await db.SitePlanTemplates.SingleAsync();

        Assert.IsType<ConflictObjectResult>(await Plans.ApplyTemplate("con2", target.Id, template.Id, new ApplySitePlanTemplateRequest(7), default));
        db.ChangeTracker.Clear();
        Assert.IsType<OkObjectResult>(await Plans.ApplyTemplate("con2", target.Id, template.Id, new ApplySitePlanTemplateRequest(0), default));

        var copy = SitePlanDocument.Parse((await db.SitePlans.SingleAsync(p => p.PositionId == target.Id)).Json);
        Assert.Equal(1.5, copy.ImageStretch);
        var copied = copy.Shapes.Single();
        Assert.Equal("Platz 1", copied.Name);
        Assert.Null(copied.CampGroupId);
        Assert.Equal("/uploads/karte.png", (await db.DistributionPositions.SingleAsync(p => p.Id == target.Id)).BackgroundImageUrl);
        files.Received(1).TryDelete("/uploads/alt.png");
        files.DidNotReceive().TryDelete("/uploads/karte.png");

        // Vorlage löschen: Das Bild nutzen noch beide Veranstaltungen
        Assert.IsType<NoContentResult>(await Plans.DeleteTemplate("con", template.Id, default));
        files.DidNotReceive().TryDelete("/uploads/karte.png");
    }

    [Fact]
    public async Task Template_needs_a_location_and_a_saved_plan()
    {
        var (_, pos) = AddEvent();
        await SaveAsync(pos, Doc());
        Assert.IsType<BadRequestObjectResult>(await Plans.SaveTemplate("con", pos.Id, new SaveSitePlanTemplateRequest("Sommer"), Allowed, default));

        var (_, empty) = AddEvent("con2", AddLocation().Id);
        Assert.IsType<BadRequestObjectResult>(await Plans.SaveTemplate("con2", empty.Id, new SaveSitePlanTemplateRequest("Sommer"), Allowed, default));
    }

    [Fact]
    public async Task Shared_floor_plan_survives_until_nobody_uses_it()
    {
        // Wie nach dem Location-Abgleich: Location-Areal und Veranstaltung verweisen auf dieselbe Datei
        var location = AddLocation();
        var area = new LocationArea { Id = Guid.NewGuid(), LocationId = location.Id, Name = "Hof", BackgroundImageUrl = "/uploads/hof.png" };
        db.Add(area);
        var (_, pos) = AddEvent(locationId: location.Id, image: "/uploads/hof.png");

        await Distribution.DeletePositionBackground("con", pos.Id, default);
        files.DidNotReceive().TryDelete(Arg.Any<string>());

        // Noch in der Datenbank, wird aber gerade ersetzt (Hub-Abgleich)
        await FloorPlanFiles.DeleteIfUnusedAsync(db, files, "/uploads/hof.png", default, area.Id);
        files.Received(1).TryDelete("/uploads/hof.png");
    }
}
