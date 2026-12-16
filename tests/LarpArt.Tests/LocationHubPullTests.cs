using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

// Ziehen vom Location-Hub: Abgleich beim Anlegen, Übernehmen mit Dateien, erneutes Ziehen mit Rückfrage bei Änderungen auf beiden Seiten.
public class LocationHubPullTests : IDisposable
{
    private const string Site = "https://tickets.example.org";
    private readonly string uploads = Path.Combine(Path.GetTempPath(), "lhp-" + Guid.NewGuid().ToString("N"));
    private readonly FailingSave save = new();
    private readonly AppDbContext db;
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private readonly FakeHub fake = new();
    private readonly FakeStorage storage = new();
    private readonly IConfiguration config;

    public LocationHubPullTests()
    {
        Directory.CreateDirectory(uploads);
        storage.Root = uploads;
        db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(save).Options);
        config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["UploadsPath"] = uploads,
            ["Email:SiteUrl"] = Site,
        }).Build();
    }

    public void Dispose()
    {
        db.Dispose();
        try { Directory.Delete(uploads, true); } catch (IOException) { }
    }

    private LocationHubSync Sync() => new(db, new Factory(fake), protection, config, new LocationHubSignal(), NullLogger<LocationHubSync>.Instance);

    private LocationHubPull Pull() => new(db, Sync(), storage, new MemoryCache(new MemoryCacheOptions()), config, NullLogger<LocationHubPull>.Instance);

    private async Task<LocationHub> HubAsync()
    {
        var h = new LocationHub { Id = Guid.NewGuid(), Name = "Larp-Locations", BaseUrl = "https://hub.example" };
        db.LocationHubs.Add(h);
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid() });
        await db.SaveChangesAsync();
        await Sync().SetApiKeyAsync(h, "ehk_test", default);
        Assert.Equal(LocationHubStatus.Active, h.Status);
        fake.Paths.Clear();
        fake.Auth.Clear();
        return h;
    }

    private static JsonObject Burg() => new()
    {
        ["name"] = "Burg Rabenstein",
        ["address"] = "Burgstraße 1, 12345 Rabenstein",
        ["description"] = "Im Wald",
        ["locationTypes"] = new JsonArray("castle", "campsite"),
        ["maxCapacity"] = 120,
        ["lat"] = 52.3758916,
        ["lng"] = 9.7320104,
        ["url"] = "https://burg.example",
        ["links"] = new JsonArray(new JsonObject { ["name"] = "Anfahrt", ["url"] = "https://burg.example/anfahrt" }),
        ["areas"] = new JsonArray(new JsonObject
        {
            ["name"] = "Haupthaus",
            ["floorPlan"] = new JsonObject { ["fileId"] = "f1", ["url"] = "https://hub.example/api/exchange-hub/v1/files/f1.png", ["license"] = "CC-BY-4.0", ["author"] = "Burgverein" },
            ["rooms"] = new JsonArray(new JsonObject { ["name"] = "Zimmer 1", ["capacity"] = 4 }, new JsonObject { ["name"] = "Zimmer 2", ["capacity"] = 6, ["notes"] = "Etagenbetten" }),
        }),
        ["documents"] = new JsonArray(Doc("f2", "Hausordnung.pdf")),
    };

    private static JsonObject Doc(string id, string name) => new()
    {
        ["fileId"] = id, ["name"] = name, ["url"] = $"https://hub.example/api/exchange-hub/v1/files/{id}.pdf", ["license"] = "CC0-1.0", ["aiGenerated"] = true,
    };

    private static JsonObject Plan(string id, string ext = ".png") => new()
    {
        ["fileId"] = id, ["url"] = $"https://hub.example/api/exchange-hub/v1/files/{id}{ext}", ["license"] = "CC0-1.0", ["author"] = "Neu",
    };

    /// <summary>Alle Dateien der Location-Dokumente auf der Platte.</summary>
    private string[] StoredFiles()
    {
        var dir = Path.Combine(uploads, "locations");
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories) : [];
    }

    private static HubItem Item(JsonObject data, Guid? id = null, long revision = 1) =>
        new(id ?? Guid.NewGuid(), "https://hub.example/api/exchange-hub/r/locations/x", revision, "active", null, DateTime.UtcNow, "Quelle", data);

    [Fact]
    public void Addresses_match_despite_spelling()
    {
        var items = new[] { Item(Burg()) };
        var m = LocationHubPull.Match(items, "Rabenstein", "burgstr. 1 12345 Rabenstein, Deutschland", null, null);
        Assert.Single(m);
        Assert.Equal("address", m[0].Reason);
    }

    [Fact]
    public void Nearby_matches_within_150_meters_only()
    {
        var items = new[] { Item(Burg()) };
        Assert.Equal("nearby", LocationHubPull.Match(items, "Andere", "Woanders 9", 52.3768, 9.7320104).Single().Reason);   // ~100 m
        Assert.Empty(LocationHubPull.Match(items, "Andere", "Woanders 9", 52.3790, 9.7320104));                               // ~350 m
        Assert.Equal("name", LocationHubPull.Match(items, "burg  rabenstein", null, null, null).Single().Reason);
    }

    [Fact]
    public void Own_pushed_locations_are_recognized()
    {
        var id = Guid.NewGuid();
        var data = Burg();
        data["sourceId"] = $"{Site}/l/{id}";
        Assert.Equal(id, LocationHubPull.OwnLocationId(Item(data), Site + "/"));
        data["sourceId"] = $"https://andere.example/l/{id}";
        Assert.Null(LocationHubPull.OwnLocationId(Item(data), Site));
    }

    [Fact]
    public void New_location_asks_only_where_the_input_differs()
    {
        var plan = Pull().Plan(Item(Burg()), null,
            new PullInput("Burg Rabenstein", "Burgweg 3, Rabenstein", "Unsere Notizen", null, null), eventProtected: false);
        var conflicts = plan.Where(p => p.Action == "conflict").Select(p => p.Field).ToList();
        Assert.Equal(["address", "description"], conflicts);
        Assert.Contains(plan, p => p.Field == "areas" && p.Action == "take" && p.Hub!.Contains("2 Räume, 10 Plätze + Grundriss"));
    }

    [Fact]
    public async Task Pulling_creates_the_location_with_files_from_the_hub_only()
    {
        var hub = await HubAsync();
        var item = Item(Burg());
        var input = new PullInput("Rabenstein", "Burgweg 3", "Unsere Notizen", null, null);
        var (l, issues) = await Pull().ApplyAsync(hub, item, null, input,
            new Dictionary<string, string> { ["name"] = "hub", ["address"] = "local", ["description"] = "local" }, false, Guid.Empty, default);
        Assert.Empty(issues);

        var saved = await db.Locations.Include(x => x.Links).Include(x => x.Documents).Include(x => x.Areas).ThenInclude(a => a.Rooms).SingleAsync();
        Assert.Equal(l.Id, saved.Id);
        Assert.Equal("Burg Rabenstein", saved.Name);           // Hub gewählt
        Assert.Equal("Burgweg 3", saved.Address);               // eigene Eingabe behalten
        Assert.Equal("Unsere Notizen", saved.Description);
        Assert.Equal(LocationType.Burg | LocationType.Zeltplatz, saved.Types);
        Assert.Equal(52.3758916, saved.Latitude);
        Assert.True(saved.HubPushDisabled);
        Assert.True(saved.IsPulled);
        Assert.Equal(item.RecordId, saved.PulledRecordId);
        Assert.Equal(["Website", "Anfahrt"], saved.Links.OrderBy(x => x.SortOrder).Select(x => x.Name));
        var area = saved.Areas.Single();
        Assert.Equal(["Zimmer 1", "Zimmer 2"], area.Rooms.OrderBy(r => r.SortOrder).Select(r => r.Name));
        Assert.Equal("CC-BY-4.0", area.FloorPlanLicense);
        Assert.NotNull(area.BackgroundImageUrl);
        var doc = saved.Documents.Single();
        Assert.Equal("Hausordnung.pdf", doc.FileName);
        Assert.True(doc.AiGenerated);
        Assert.True(File.Exists(doc.StoredPath));
        Assert.Equal(item.Revision, saved.PulledRevision);
        Assert.All(fake.Auth, a => Assert.Equal("Bearer ehk_test", a));
    }

    [Fact]
    public async Task Repull_takes_hub_changes_where_nothing_changed_here_and_asks_otherwise()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var pull = Pull();
        await pull.ApplyAsync(hub, Item(Burg(), id), null, null, null, false, Guid.Empty, default);
        var l = (await pull.LoadAsync((await db.Locations.SingleAsync()).Id, default))!;
        var roomId = l.Areas.Single().Rooms.Single(r => r.Name == "Zimmer 1").Id;

        // Hier: Beschreibung geändert. Hub: Beschreibung, Plätze und Räume geändert.
        l.Description = "Unsere Fassung";
        await db.SaveChangesAsync();
        var changed = Burg();
        changed["description"] = "Neu beim Hub";
        changed["maxCapacity"] = 140;
        ((JsonArray)changed["areas"]![0]!["rooms"]!).Add(new JsonObject { ["name"] = "Zimmer 3", ["capacity"] = 2 });
        var item = Item(changed, id, 2);

        var plan = Pull().Plan(item, l, null, eventProtected: false);
        Assert.Equal("conflict", plan.Single(p => p.Field == "description").Action);
        Assert.Equal("take", plan.Single(p => p.Field == "maxCapacity").Action);
        Assert.Equal("take", plan.Single(p => p.Field == "areas").Action);
        Assert.DoesNotContain(plan, p => p.Field == "name");

        await pull.ApplyAsync(hub, item, l, null, new Dictionary<string, string> { ["description"] = "local" }, false, Guid.Empty, default);
        l = (await pull.LoadAsync(l.Id, default))!;
        Assert.Equal("Unsere Fassung", l.Description);
        Assert.Equal(140, l.MaxCapacity);
        Assert.Equal(3, l.Areas.Single().Rooms.Count);
        Assert.Equal(roomId, l.Areas.Single().Rooms.Single(r => r.Name == "Zimmer 1").Id);   // Kennung bleibt
        Assert.Equal(2, l.PulledRevision);

        // Danach ist der Stand gemerkt: nichts mehr zu tun
        Assert.Empty(Pull().Plan(item, l, null, eventProtected: false));
    }

    [Fact]
    public async Task Own_choice_at_pull_time_is_not_overwritten_silently()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var pull = Pull();
        var (l, _) = await pull.ApplyAsync(hub, Item(Burg(), id), null, new PullInput("Burg Rabenstein", null, "Unsere Notizen", null, null),
            new Dictionary<string, string> { ["description"] = "local" }, false, Guid.Empty, default);
        var changed = Burg();
        changed["description"] = "Neu beim Hub";
        var plan = Pull().Plan(Item(changed, id, 2), (await pull.LoadAsync(l.Id, default))!, null, eventProtected: false);
        Assert.Equal("conflict", plan.Single(p => p.Field == "description").Action);
    }

    [Fact]
    public async Task Upcoming_events_turn_every_hub_change_into_a_question()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var pull = Pull();
        var (l, _) = await pull.ApplyAsync(hub, Item(Burg(), id), null, null, null, false, Guid.Empty, default);
        db.Events.Add(new Event { Id = Guid.NewGuid(), Title = "Con", Slug = "con", LocationId = l.Id, StartDate = DateTime.UtcNow.AddDays(10), EndDate = DateTime.UtcNow.AddDays(12) });
        await db.SaveChangesAsync();
        Assert.True(await pull.EventProtectedAsync(l.Id, default));

        var changed = Burg();
        changed["maxCapacity"] = 80;
        var plan = Pull().Plan(Item(changed, id, 2), (await pull.LoadAsync(l.Id, default))!, null, eventProtected: true);
        Assert.Equal("conflict", plan.Single().Action);
    }

    /// <summary>Erst gezogen, dann ändert der Hub Dokumente, Areal (Grundriss und Raum) und Plätze.</summary>
    private async Task<(LocationHub Hub, Location Location, HubItem Changed)> PulledWithHubChangesAsync()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        await Pull().ApplyAsync(hub, Item(Burg(), id), null, null, null, false, Guid.Empty, default);
        fake.Paths.Clear();
        var changed = Burg();
        changed["maxCapacity"] = 140;
        changed["documents"] = new JsonArray(Doc("f4", "Hausordnung.pdf"), Doc("f5", "Preise.pdf"));
        changed["areas"]![0]!["floorPlan"] = Plan("f6");
        ((JsonArray)changed["areas"]![0]!["rooms"]!).Add(new JsonObject { ["name"] = "Zimmer 3", ["capacity"] = 2 });
        return (hub, (await Pull().LoadAsync((await db.Locations.SingleAsync()).Id, default))!, Item(changed, id, 2));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(null)]   // Verbindung abgebrochen
    public async Task Failed_document_download_keeps_the_old_documents_and_offers_the_change_again(HttpStatusCode? failure)
    {
        var (hub, l, item) = await PulledWithHubChangesAsync();
        var old = l.Documents.Single();
        var oldBytes = await File.ReadAllBytesAsync(old.StoredPath);
        fake.Failing["f5.pdf"] = failure;   // das erste (f4) klappt, das zweite nicht

        var (_, issues) = await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.Equal(new PullIssue("documents", "Preise.pdf", PullIssue.Download), Assert.Single(issues));

        db.ChangeTracker.Clear();
        l = (await Pull().LoadAsync(l.Id, default))!;
        var kept = l.Documents.Single();
        Assert.Equal(old.Id, kept.Id);
        Assert.True(kept.AiGenerated);
        Assert.Equal(oldBytes, await File.ReadAllBytesAsync(kept.StoredPath));
        Assert.Equal([kept.StoredPath], StoredFiles());   // das schon geladene f4 ist wieder weg
        // Die übrigen Felder sind übernommen, der Stand der Dokumente nicht
        Assert.Equal(140, l.MaxCapacity);
        Assert.Equal(3, l.Areas.Single().Rooms.Count);
        Assert.Equal(1, l.PulledRevision);
        var again = Assert.Single(Pull().Plan(item, l, null, eventProtected: false));
        Assert.Equal(("documents", "take"), (again.Field, again.Action));

        // Neuer Versuch, jetzt geht es: ersetzt, alte Datei gelöscht, nichts mehr offen
        fake.Failing.Clear();
        (_, issues) = await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.Empty(issues);
        Assert.Equal(["Hausordnung.pdf", "Preise.pdf"], l.Documents.Select(d => d.FileName).Order());
        Assert.Equal(l.Documents.Select(d => d.StoredPath).Order(), StoredFiles().Order());
        Assert.DoesNotContain(old.StoredPath, StoredFiles());
        Assert.Equal(2, l.PulledRevision);
        Assert.Empty(Pull().Plan(item, l, null, eventProtected: false));
    }

    [Theory]
    [InlineData(false)]   // Antwort 503
    [InlineData(true)]    // Antwort 200, aber kein Bild (z.B. Wartungsseite)
    public async Task Failed_floor_plan_download_keeps_the_whole_areas_field(bool noImage)
    {
        var (hub, l, item) = await PulledWithHubChangesAsync();
        // Zweites Areal mit Grundriss, dessen Datei nicht kommt; der geänderte erste (f6) klappt
        ((JsonArray)item.Data["areas"]!).Add(new JsonObject { ["name"] = "Scheune", ["floorPlan"] = Plan("f7") });
        var oldPlan = l.Areas.Single().BackgroundImageUrl!;
        if (noImage) storage.Invalid = "f7"; else fake.Failing["f7.png"] = HttpStatusCode.ServiceUnavailable;

        var (_, issues) = await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.Equal(new PullIssue("areas", "Scheune", PullIssue.Download), Assert.Single(issues));

        db.ChangeTracker.Clear();
        l = (await Pull().LoadAsync(l.Id, default))!;
        var area = l.Areas.Single();
        Assert.Equal(oldPlan, area.BackgroundImageUrl);
        Assert.Equal(("CC-BY-4.0", "Burgverein"), (area.FloorPlanLicense, area.FloorPlanAuthor));
        Assert.Equal(2, area.Rooms.Count);
        Assert.Equal([oldPlan], storage.Files);           // der schon geladene neue ist wieder weg
        Assert.Equal(2, l.Documents.Count);               // Dokumente sind übernommen
        Assert.Equal(140, l.MaxCapacity);
        var again = Assert.Single(Pull().Plan(item, l, null, eventProtected: false));
        Assert.Equal(("areas", "take"), (again.Field, again.Action));

        storage.Invalid = null;
        fake.Failing.Clear();
        (_, issues) = await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.Empty(issues);
        Assert.Equal(["Haupthaus", "Scheune"], l.Areas.OrderBy(a => a.SortOrder).Select(a => a.Name));
        Assert.Equal("Neu", l.Areas.Single(a => a.Name == "Haupthaus").FloorPlanAuthor);
        Assert.DoesNotContain(oldPlan, storage.Files);
        Assert.Equal(l.Areas.Select(a => a.BackgroundImageUrl!).Order(), storage.Files.Order());
        Assert.Empty(Pull().Plan(item, l, null, eventProtected: false));
    }

    [Fact]
    public async Task Local_changes_still_ask_after_a_failed_download()
    {
        var (hub, l, item) = await PulledWithHubChangesAsync();
        var own = new LocationDocument { Id = Guid.NewGuid(), LocationId = l.Id, FileName = "Eigenes.pdf", StoredPath = Path.Combine(uploads, "eigenes.pdf") };
        db.LocationDocuments.Add(own);
        await db.SaveChangesAsync();
        fake.Failing["f4.pdf"] = HttpStatusCode.BadGateway;
        Assert.Equal("conflict", Pull().Plan(item, l, null, false).Single(p => p.Field == "documents").Action);

        await Pull().ApplyAsync(hub, item, l, null, new Dictionary<string, string> { ["documents"] = "hub" }, false, Guid.Empty, default);
        Assert.Contains(l.Documents, d => d.Id == own.Id);
        Assert.Equal("conflict", Assert.Single(Pull().Plan(item, l, null, false)).Action);   // nicht stillschweigend beim nächsten Mal
    }

    [Fact]
    public async Task New_location_gets_the_missing_files_with_the_next_pull()
    {
        var hub = await HubAsync();
        fake.Failing["f1.png"] = HttpStatusCode.NotFound;
        fake.Failing["f2.pdf"] = HttpStatusCode.NotFound;
        var item = Item(Burg());
        var (l, issues) = await Pull().ApplyAsync(hub, item, null, null, null, false, Guid.Empty, default);
        Assert.Equal(["areas", "documents"], issues.Select(i => i.Field));
        Assert.Equal("Burg Rabenstein", (await db.Locations.SingleAsync()).Name);
        Assert.Empty(l.Areas);
        Assert.Empty(l.Documents);
        Assert.Null(l.PulledRevision);
        Assert.Equal([("areas", "take"), ("documents", "take")], Pull().Plan(item, l, null, false).Select(p => (p.Field, p.Action)));

        fake.Failing.Clear();
        (_, issues) = await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.Empty(issues);
        Assert.NotNull(l.Areas.Single().BackgroundImageUrl);
        Assert.Single(l.Documents);
        Assert.Equal(1, l.PulledRevision);
    }

    [Fact]
    public async Task Files_and_areas_removed_in_the_hub_are_removed_here()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var data = Burg();
        ((JsonArray)data["areas"]!).Add(new JsonObject { ["name"] = "Scheune", ["floorPlan"] = Plan("f7") });
        var (l, _) = await Pull().ApplyAsync(hub, Item(data, id), null, null, null, false, Guid.Empty, default);
        Assert.Equal(2, storage.Files.Count);
        Assert.Single(StoredFiles());

        var changed = Burg();                                  // Scheune gibt es nicht mehr
        changed.Remove("documents");
        ((JsonObject)changed["areas"]![0]!).Remove("floorPlan");
        fake.Paths.Clear();
        var (_, issues) = await Pull().ApplyAsync(hub, Item(changed, id, 2), l, null, null, false, Guid.Empty, default);
        Assert.Empty(issues);
        var area = l.Areas.Single();
        Assert.Null(area.BackgroundImageUrl);
        Assert.Null(area.FloorPlanLicense);
        Assert.Empty(l.Documents);
        Assert.Empty(storage.Files);
        Assert.Empty(StoredFiles());
        Assert.Empty(fake.Paths);
    }

    [Fact]
    public async Task Unchanged_files_stay_untouched_when_other_fields_change()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var (l, _) = await Pull().ApplyAsync(hub, Item(Burg(), id), null, null, null, false, Guid.Empty, default);
        var (plans, docs) = (storage.Files.ToList(), StoredFiles());
        fake.Paths.Clear();
        var changed = Burg();
        changed["maxCapacity"] = 140;
        await Pull().ApplyAsync(hub, Item(changed, id, 2), l, null, null, false, Guid.Empty, default);
        Assert.Equal(140, l.MaxCapacity);
        Assert.Equal(plans, storage.Files);
        Assert.Equal(docs, StoredFiles());
        Assert.Empty(fake.Paths);
    }

    [Fact]
    public async Task Replaced_floor_plan_still_used_elsewhere_is_kept()
    {
        var (hub, l, item) = await PulledWithHubChangesAsync();
        var oldPlan = l.Areas.Single().BackgroundImageUrl!;
        db.SitePlanTemplates.Add(new SitePlanTemplate { Id = Guid.NewGuid(), Name = "Vorlage", BackgroundImageUrl = oldPlan });
        await db.SaveChangesAsync();
        await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.NotEqual(oldPlan, l.Areas.Single().BackgroundImageUrl);
        Assert.Contains(oldPlan, storage.Files);
    }

    [Fact]
    public async Task Failed_save_keeps_the_old_files_and_removes_the_new_ones()
    {
        var (hub, l, item) = await PulledWithHubChangesAsync();
        var (plans, docs) = (storage.Files.ToList(), StoredFiles());
        save.Fail = true;
        await Assert.ThrowsAsync<DbUpdateException>(() => Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default));
        Assert.Equal(3, fake.Paths.Count(p => p.Contains("/files/")));   // geladen war alles
        Assert.Equal(plans, storage.Files);
        Assert.Equal(docs, StoredFiles());
    }

    [Fact]
    public async Task Files_on_other_servers_are_never_requested_and_count_as_not_loaded()
    {
        var hub = await HubAsync();
        var data = Burg();
        ((JsonArray)data["documents"]!).Add(new JsonObject { ["fileId"] = "f3", ["name"] = "Fremd.pdf", ["url"] = "https://evil.example/f3.pdf" });
        var (l, issues) = await Pull().ApplyAsync(hub, Item(data), null, null, null, false, Guid.Empty, default);
        Assert.DoesNotContain(fake.Paths, p => p.Contains("evil"));
        Assert.Equal(new PullIssue("documents", "Fremd.pdf", PullIssue.Download), Assert.Single(issues));
        Assert.Empty(l.Documents);
        Assert.Empty(StoredFiles());
        Assert.Single(l.Areas);
    }

    [Fact]
    public async Task Pdf_floor_plan_is_reported_but_does_not_block_the_areas()
    {
        var (hub, l, item) = await PulledWithHubChangesAsync();
        var oldPlan = l.Areas.Single().BackgroundImageUrl!;
        item.Data["areas"]![0]!["floorPlan"] = Plan("f6", ".pdf");
        var (_, issues) = await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.Equal(new PullIssue("areas", "Haupthaus", PullIssue.Format), Assert.Single(issues));
        Assert.Equal(3, l.Areas.Single().Rooms.Count);
        Assert.Equal(oldPlan, l.Areas.Single().BackgroundImageUrl);
        Assert.Equal("Burgverein", l.Areas.Single().FloorPlanAuthor);   // Angaben passen weiter zum vorhandenen Grundriss
        Assert.Equal([oldPlan], storage.Files);
        Assert.Empty(Pull().Plan(item, l, null, eventProtected: false));
    }

    // ── Eigene Änderungen und gemerkter Stand ────────────────────────────────

    /// <summary>Feld hier ändern: eigenes Dokument, eigener Link, eigener Raum, eigene Adresse.</summary>
    private async Task EditHereAsync(Location l, string field)
    {
        switch (field)
        {
            case "documents": db.LocationDocuments.Add(new LocationDocument { Id = Guid.NewGuid(), LocationId = l.Id, FileName = "Eigenes.pdf", StoredPath = Path.Combine(uploads, "eigenes.pdf") }); break;
            case "links": db.LocationLinks.Add(new LocationLink { Id = Guid.NewGuid(), LocationId = l.Id, Name = "Eigener", Url = "https://eigener.example", SortOrder = 9 }); break;
            case "areas": db.LocationRooms.Add(new LocationRoom { Id = Guid.NewGuid(), LocationAreaId = l.Areas.Single().Id, Name = "Eigener Raum", SortOrder = 9 }); break;
            case "address": l.Address = "Eigene Adresse"; break;
        }
        await db.SaveChangesAsync();
    }

    private static bool HasOwn(Location l) => l.Address == "Eigene Adresse" || l.Documents.Any(d => d.FileName == "Eigenes.pdf")
        || l.Links.Any(x => x.Name == "Eigener") || l.Areas.Any(a => a.Rooms.Any(r => r.Name == "Eigener Raum"));

    /// <summary>Datensatz, in dem der Hub dieses Feld geändert hat (n unterscheidet mehrere Änderungen).</summary>
    private static HubItem Changed(Guid id, string field, int n, string? description = null)
    {
        var data = Burg();
        if (description != null) data["description"] = description;
        switch (field)
        {
            case "documents": data["documents"] = new JsonArray(Doc("neu" + n, $"Neu {n}.pdf")); break;
            case "links": data["links"] = new JsonArray(new JsonObject { ["name"] = "Neu " + n, ["url"] = "https://neu.example/" + n }); break;
            case "areas": ((JsonArray)data["areas"]![0]!["rooms"]!).Add(new JsonObject { ["name"] = "Neuer Raum " + n, ["capacity"] = n }); break;
            case "address": data["address"] = "Neue Straße " + n; break;
        }
        return Item(data, id, n);
    }

    private string? Action(HubItem item, Location l, string field, bool eventProtected = false) =>
        Pull().Plan(item, l, null, eventProtected).SingleOrDefault(p => p.Field == field)?.Action;

    private static Dictionary<string, string> Choose(string field, string side) => new() { [field] = side };

    private async Task<(LocationHub Hub, Location Location, Guid RecordId)> PulledAsync()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        await Pull().ApplyAsync(hub, Item(Burg(), id), null, null, null, false, Guid.Empty, default);
        return (hub, (await Pull().LoadAsync((await db.Locations.SingleAsync()).Id, default))!, id);
    }

    [Theory]
    [InlineData("documents")]
    [InlineData("links")]
    [InlineData("areas")]
    [InlineData("address")]
    public async Task Own_change_still_asks_after_other_fields_were_pulled(string field)
    {
        var (hub, l, id) = await PulledAsync();
        await EditHereAsync(l, field);
        // Zwei Übernahmen, die mit dem Feld nichts zu tun haben
        await Pull().ApplyAsync(hub, Changed(id, "", 2, "Beschreibung 2"), l, null, null, false, Guid.Empty, default);
        await Pull().ApplyAsync(hub, Changed(id, "", 3, "Beschreibung 3"), l, null, null, false, Guid.Empty, default);
        Assert.Equal("Beschreibung 3", l.Description);

        var item = Changed(id, field, 4, "Beschreibung 3");
        Assert.Equal("conflict", Action(item, l, field));

        // Für den Hub entschieden: ersetzt, danach gilt das Feld wieder als unverändert
        await Pull().ApplyAsync(hub, item, l, null, Choose(field, "hub"), false, Guid.Empty, default);
        Assert.False(HasOwn(l));
        Assert.Null(Action(item, l, field));
        Assert.Equal("take", Action(Changed(id, field, 5, "Beschreibung 3"), l, field));
    }

    [Theory]
    [InlineData("documents", true)]
    [InlineData("links", true)]
    [InlineData("areas", true)]
    [InlineData("address", true)]
    // Hier gar nicht geändert: nur wegen einer Veranstaltung gefragt und "hier behalten" gewählt
    [InlineData("documents", false)]
    [InlineData("links", false)]
    [InlineData("areas", false)]
    [InlineData("address", false)]
    public async Task Keeping_the_own_version_asks_again_only_for_a_new_hub_state(string field, bool editedHere)
    {
        var (hub, l, id) = await PulledAsync();
        if (editedHere) await EditHereAsync(l, field);
        var before = LocationHubPull.LocalValue(field, l);
        for (var n = 2; n <= 4; n++)
        {
            var item = Changed(id, field, n);
            Assert.Equal("conflict", Action(item, l, field, eventProtected: !editedHere && n == 2));
            await Pull().ApplyAsync(hub, item, l, null, Choose(field, "local"), eventProtected: !editedHere && n == 2, Guid.Empty, default);
            db.ChangeTracker.Clear();
            l = (await Pull().LoadAsync(l.Id, default))!;
            Assert.Equal(before, LocationHubPull.LocalValue(field, l));
            Assert.Equal(n, l.PulledRevision);
            Assert.Empty(Pull().Plan(item, l, null, false));   // derselbe Stand fragt nicht noch einmal
            Assert.Empty(Pull().Plan(item, l, null, true));
        }
    }

    [Fact]
    public async Task Inputs_kept_when_creating_still_ask_after_other_fields_were_pulled()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var data = Burg();
        data.Remove("description");   // beim Hub leer, hier eingegeben: keine Rückfrage beim Anlegen
        var (l, _) = await Pull().ApplyAsync(hub, Item(data, id), null, new PullInput("Unser Name", "Burgweg 3", "Unsere Notizen", 50, 8),
            new Dictionary<string, string> { ["name"] = "local", ["address"] = "local", ["coordinates"] = "local" }, false, Guid.Empty, default);
        Assert.Empty(Pull().Plan(Item(data, id), l, null, false));
        data = (JsonObject)data.DeepClone();
        data["maxCapacity"] = 140;
        await Pull().ApplyAsync(hub, Item(data, id, 2), l, null, null, false, Guid.Empty, default);

        data = (JsonObject)data.DeepClone();
        data["name"] = "Neuer Name";
        data["address"] = "Neue Straße 1";
        data["description"] = "Vom Hub";
        data["lat"] = 51.0;
        Assert.Equal([("name", "conflict"), ("address", "conflict"), ("description", "conflict"), ("coordinates", "conflict")],
            Pull().Plan(Item(data, id, 3), l, null, false).Select(p => (p.Field, p.Action)));
    }

    private async Task<string> PullAllAsync(LocationHub hub)
    {
        var controller = new LocationHubsController(db, Sync(), Pull(), new LocationHubSignal(), config)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var r = JsonSerializer.SerializeToNode(((OkObjectResult)await controller.PullAll(hub.Id, default)).Value)!;
        return $"neu {r["created"]}, aktualisiert {r["updated"]}, gleich {r["unchanged"]}, Rückfragen {r["conflicts"]!.AsArray().Count}";
    }

    [Theory]
    [InlineData("documents")]
    [InlineData("links")]
    [InlineData("areas")]
    [InlineData("address")]
    public async Task Pull_all_never_overwrites_own_changes(string field)
    {
        var hub = await HubAsync();
        fake.Records.Add(Burg());
        Assert.Equal("neu 1, aktualisiert 0, gleich 0, Rückfragen 0", await PullAllAsync(hub));
        var l = (await Pull().LoadAsync((await db.Locations.SingleAsync()).Id, default))!;
        await EditHereAsync(l, field);
        fake.Records[0] = Changed(Guid.Empty, "", 2, "Beschreibung 2").Data;
        Assert.Equal("neu 0, aktualisiert 1, gleich 0, Rückfragen 0", await PullAllAsync(hub));

        // Auch weitere Änderungen bleiben bis zur Entscheidung offen, nichts davon geht verloren
        var snapshot = l.PulledSnapshotJson;
        fake.Records[0] = Changed(Guid.Empty, field, 3, "Beschreibung 3").Data;
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal("neu 0, aktualisiert 0, gleich 0, Rückfragen 1", await PullAllAsync(hub));
            Assert.True(HasOwn(l));
            Assert.Equal("Beschreibung 2", l.Description);
            Assert.Equal(snapshot, l.PulledSnapshotJson);
        }
    }

    [Fact]
    public async Task Pull_all_leaves_changes_open_while_an_event_protects_the_location()
    {
        var hub = await HubAsync();
        fake.Records.Add(Burg());
        await PullAllAsync(hub);
        var l = (await Pull().LoadAsync((await db.Locations.SingleAsync()).Id, default))!;
        var con = new Event { Id = Guid.NewGuid(), Title = "Con", Slug = "con", LocationId = l.Id, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) };
        db.Events.Add(con);
        await db.SaveChangesAsync();
        fake.Records[0] = Changed(Guid.Empty, "documents", 2).Data;
        Assert.Equal("neu 0, aktualisiert 0, gleich 0, Rückfragen 1", await PullAllAsync(hub));
        Assert.Equal("Hausordnung.pdf", l.Documents.Single().FileName);

        con.EndDate = DateTime.UtcNow.AddHours(-1);   // Veranstaltung vorbei, hier nichts geändert: jetzt ohne Rückfrage
        await db.SaveChangesAsync();
        Assert.Equal("neu 0, aktualisiert 1, gleich 0, Rückfragen 0", await PullAllAsync(hub));
        Assert.Equal("Neu 2.pdf", l.Documents.Single().FileName);
    }

    [Theory]
    [InlineData("documents")]
    [InlineData("address")]
    public async Task Undecided_fields_stay_open(string field)
    {
        var (hub, l, id) = await PulledAsync();
        await EditHereAsync(l, field);
        var item = Changed(id, field, 2, "Beschreibung 2");
        await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);   // keine Entscheidung mitgeschickt
        Assert.True(HasOwn(l));
        Assert.Equal("Beschreibung 2", l.Description);
        Assert.Equal(1, l.PulledRevision);
        Assert.Equal("conflict", Action(item, l, field));

        await Pull().ApplyAsync(hub, item, l, null, Choose(field, "local"), false, Guid.Empty, default);
        Assert.Equal(2, l.PulledRevision);
        Assert.Empty(Pull().Plan(item, l, null, false));
    }

    [Fact]
    public async Task Same_value_on_both_sides_is_no_question()
    {
        var (hub, l, id) = await PulledAsync();
        l.Address = "Neue Straße 2";
        await db.SaveChangesAsync();
        var same = Changed(id, "address", 2);
        Assert.Empty(Pull().Plan(same, l, null, false));
        // Mit der nächsten Übernahme gilt der gemeinsame Wert als abgeglichen
        await Pull().ApplyAsync(hub, Changed(id, "address", 2, "Beschreibung 2"), l, null, null, false, Guid.Empty, default);
        Assert.Equal("take", Action(Changed(id, "address", 3, "Beschreibung 2"), l, "address"));
    }

    [Fact]
    public async Task Failed_download_keeps_an_earlier_own_decision()
    {
        var (hub, l, id) = await PulledAsync();
        await Pull().ApplyAsync(hub, Changed(id, "documents", 2), l, null, Choose("documents", "local"), true, Guid.Empty, default);
        fake.Failing["neu3.pdf"] = HttpStatusCode.BadGateway;
        var item = Changed(id, "documents", 3);
        var (_, issues) = await Pull().ApplyAsync(hub, item, l, null, Choose("documents", "hub"), false, Guid.Empty, default);
        Assert.Single(issues);
        Assert.Equal("Hausordnung.pdf", l.Documents.Single().FileName);
        Assert.Equal(2, l.PulledRevision);
        Assert.Equal("conflict", Action(item, l, "documents"));

        fake.Failing.Clear();
        await Pull().ApplyAsync(hub, item, l, null, Choose("documents", "hub"), false, Guid.Empty, default);
        Assert.Equal("Neu 3.pdf", l.Documents.Single().FileName);
        Assert.Equal(3, l.PulledRevision);
        Assert.Equal("take", Action(Changed(id, "documents", 4), l, "documents"));
    }

    // ── Genauer Vergleich bei Dokumenten und Arealen ─────────────────────────

    /// <summary>Alles, was eine Übernahme in diesen Listen überschreibt und die Orga hier ändern kann.</summary>
    private async Task EditDetailAsync(Location l, string detail)
    {
        var (doc, area) = (l.Documents.Single(), l.Areas.Single());
        var room = area.Rooms.Single(r => r.Name == "Zimmer 2");
        switch (detail)
        {
            case "doc-license": doc.License = "CC-BY-4.0"; break;
            case "doc-author": doc.Author = "Wir"; break;
            case "doc-ai": doc.AiGenerated = !doc.AiGenerated; break;
            case "doc-replaced": await ReplaceDocumentAsync(l, doc, b => b[^1]++); return;   // gleicher Name, gleiche Größe
            case "doc-removed": db.LocationDocuments.Remove(doc); break;
            case "plan-license": area.FloorPlanLicense = "CC0-1.0"; break;
            case "plan-author": area.FloorPlanAuthor = "Wir"; break;
            case "plan-ai": area.FloorPlanAiGenerated = !area.FloorPlanAiGenerated; break;
            case "plan-replaced": area.BackgroundImageUrl = CopyPlan(area, b => b[^1]++); break;
            case "plan-removed": area.BackgroundImageUrl = null; break;
            case "area-name": area.Name = "Altbau"; break;
            case "area-added": db.LocationAreas.Add(new LocationArea { Id = Guid.NewGuid(), LocationId = l.Id, Name = "Scheune", SortOrder = 5 }); break;
            case "room-name": room.Name = "Saal"; break;
            case "room-capacity": room.Capacity++; break;
            case "room-notes": room.Notes = "ohne Etagenbetten"; break;
            case "room-removed": db.LocationRooms.Remove(room); break;
            default: throw new ArgumentException(detail);
        }
        await db.SaveChangesAsync();
    }

    private string CopyPlan(LocationArea area, Action<byte[]>? change = null)
    {
        var bytes = File.ReadAllBytes(storage.PathOf(area.BackgroundImageUrl!));
        change?.Invoke(bytes);
        var url = $"/uploads/distribution-bg/{Guid.NewGuid()}.png";
        Directory.CreateDirectory(Path.GetDirectoryName(storage.PathOf(url))!);
        File.WriteAllBytes(storage.PathOf(url), bytes);
        return url;
    }

    private async Task ReplaceDocumentAsync(Location l, LocationDocument old, Action<byte[]>? change = null)
    {
        var bytes = await File.ReadAllBytesAsync(old.StoredPath);
        change?.Invoke(bytes);
        var path = Path.Combine(uploads, Guid.NewGuid() + ".pdf");
        await File.WriteAllBytesAsync(path, bytes);
        l.Documents.Remove(old);
        db.LocationDocuments.Remove(old);
        db.LocationDocuments.Add(new LocationDocument
        {
            Id = Guid.NewGuid(), LocationId = l.Id, FileName = old.FileName, StoredPath = path, FileSizeBytes = bytes.Length,
            License = old.License, Author = old.Author, AiGenerated = old.AiGenerated,
        });
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("documents", "doc-license")]
    [InlineData("documents", "doc-author")]
    [InlineData("documents", "doc-ai")]
    [InlineData("documents", "doc-replaced")]
    [InlineData("documents", "doc-removed")]
    [InlineData("areas", "plan-license")]
    [InlineData("areas", "plan-author")]
    [InlineData("areas", "plan-ai")]
    [InlineData("areas", "plan-replaced")]
    [InlineData("areas", "plan-removed")]
    [InlineData("areas", "area-name")]
    [InlineData("areas", "area-added")]
    [InlineData("areas", "room-name")]
    [InlineData("areas", "room-capacity")]
    [InlineData("areas", "room-notes")]
    [InlineData("areas", "room-removed")]
    public async Task Every_own_detail_asks_before_it_is_replaced(string field, string detail)
    {
        var (hub, l, id) = await PulledAsync();
        Assert.Equal("take", Action(Changed(id, field, 2), l, field));
        await EditDetailAsync(l, detail);
        Assert.Equal("conflict", Action(Changed(id, field, 2), l, field));

        // Auch nach anderen Übernahmen und frisch geladen
        await Pull().ApplyAsync(hub, Changed(id, "", 2, "Beschreibung 2"), l, null, null, false, Guid.Empty, default);
        db.ChangeTracker.Clear();
        l = (await Pull().LoadAsync(l.Id, default))!;
        var item = Changed(id, field, 3, "Beschreibung 2");
        Assert.Equal("conflict", Action(item, l, field));
        Assert.Null(Action(Changed(id, "", 3, "Beschreibung 2"), l, field));

        // Für den Hub entschieden: danach wieder ohne Frage
        hub = await db.LocationHubs.SingleAsync();
        await Pull().ApplyAsync(hub, item, l, null, Choose(field, "hub"), false, Guid.Empty, default);
        Assert.Equal("take", Action(Changed(id, field, 4, "Beschreibung 2"), l, field));
    }

    [Theory]
    [InlineData("doc-license")]
    [InlineData("doc-replaced")]
    [InlineData("plan-author")]
    public async Task Pull_all_never_overwrites_own_details(string detail)
    {
        var hub = await HubAsync();
        fake.Records.Add(Burg());
        await PullAllAsync(hub);
        var l = (await Pull().LoadAsync((await db.Locations.SingleAsync()).Id, default))!;
        await EditDetailAsync(l, detail);
        var ids = (l.Documents.Single().Id, l.Areas.Single().BackgroundImageUrl);
        fake.Records[0] = Changed(Guid.Empty, detail.StartsWith("doc") ? "documents" : "areas", 2).Data;
        Assert.Equal("neu 0, aktualisiert 0, gleich 0, Rückfragen 1", await PullAllAsync(hub));
        Assert.Equal(ids, (l.Documents.Single().Id, l.Areas.Single().BackgroundImageUrl));
    }

    [Theory]
    [InlineData("documents")]
    [InlineData("areas")]
    public async Task Internal_changes_are_no_question(string field)
    {
        var (hub, l, id) = await PulledAsync();
        for (var n = 2; n <= 4; n++)
        {
            // Nur intern: Reihenfolge, Zeitpunkt, Konto, neue Kennung oder Adresse bei gleichem Inhalt, leer statt ohne Angabe
            var (doc, area) = (l.Documents.Single(), l.Areas.Single());
            await ReplaceDocumentAsync(l, doc);
            doc = l.Documents.Single();
            (doc.UploadedAt, doc.UploadedByUserId, doc.Author) = (DateTime.UtcNow.AddDays(n), Guid.NewGuid(), doc.Author ?? " ");
            area.BackgroundImageUrl = CopyPlan(area);
            area.SortOrder = 7;
            foreach (var (room, i) in area.Rooms.OrderByDescending(r => r.SortOrder).Select((r, i) => (r, i))) room.SortOrder = i;
            l.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            l = (await Pull().LoadAsync(l.Id, default))!;
            hub = await db.LocationHubs.SingleAsync();

            var item = Changed(id, field, n);
            Assert.Equal("take", Action(item, l, field));
            await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
            Assert.Empty(Pull().Plan(item, l, null, false));
        }
    }

    [Fact]
    public async Task Same_names_and_moved_files_are_no_question()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var data = Burg();
        data["documents"] = new JsonArray(Doc("a1", "Plan.pdf"), Doc("b22", "Plan.pdf"), Doc("c333", "Plan.pdf"));
        ((JsonArray)data["areas"]!).Add(new JsonObject { ["name"] = "Haupthaus", ["floorPlan"] = Plan("f7") });
        var (l, _) = await Pull().ApplyAsync(hub, Item(data, id), null, null, null, false, Guid.Empty, default);
        // Andere Reihenfolge beim Laden, Upload-Ordner umgezogen (die Dateien sind am alten Ort nicht mehr lesbar)
        l.Documents = l.Documents.Reverse().ToList();
        l.Areas = l.Areas.Reverse().ToList();
        foreach (var d in l.Documents) { File.Delete(d.StoredPath); d.StoredPath = "/neu/" + Path.GetFileName(d.StoredPath); }
        foreach (var a in l.Areas) File.Delete(storage.PathOf(a.BackgroundImageUrl!));
        Assert.Equal("take", Action(Changed(id, "documents", 2), l, "documents"));
        Assert.Equal("take", Action(Changed(id, "areas", 2), l, "areas"));
    }

    [Fact]
    public async Task Swapped_or_unreadable_floor_plans_ask()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var data = Burg();
        ((JsonArray)data["areas"]!).Add(new JsonObject { ["name"] = "Scheune", ["floorPlan"] = new JsonObject
            { ["fileId"] = "f7", ["url"] = "https://hub.example/api/exchange-hub/v1/files/f7.png", ["license"] = "CC-BY-4.0", ["author"] = "Burgverein" } });
        var (l, _) = await Pull().ApplyAsync(hub, Item(data, id), null, null, null, false, Guid.Empty, default);
        Assert.Equal("take", Action(Changed(id, "areas", 2), l, "areas"));
        var (a, b) = (l.Areas.First(), l.Areas.Last());
        (a.BackgroundImageUrl, b.BackgroundImageUrl) = (b.BackgroundImageUrl, a.BackgroundImageUrl);
        Assert.Equal("conflict", Action(Changed(id, "areas", 2), l, "areas"));
        (a.BackgroundImageUrl, b.BackgroundImageUrl) = (b.BackgroundImageUrl, a.BackgroundImageUrl);
        Assert.Equal("take", Action(Changed(id, "areas", 2), l, "areas"));
        a.BackgroundImageUrl = "/uploads/location-area-bg/fehlt.png";
        Assert.Equal("conflict", Action(Changed(id, "areas", 2), l, "areas"));
    }

    [Fact]
    public async Task Known_files_are_not_read_and_new_ones_only_once()
    {
        var (_, l, id) = await PulledAsync();
        var pull = Pull();
        string ActionNow() => pull.Plan(Changed(id, "documents", 2), l, null, false).Single(p => p.Field == "documents").Action;
        var bytes = await File.ReadAllBytesAsync(l.Documents.Single().StoredPath);
        File.Delete(l.Documents.Single().StoredPath);   // bekannt: wird gar nicht gelesen
        Assert.Equal("take", ActionNow());

        // Neue Kennung, gleicher Inhalt: einmal lesen, danach gemerkt
        await File.WriteAllBytesAsync(l.Documents.Single().StoredPath, bytes);
        await ReplaceDocumentAsync(l, l.Documents.Single());
        Assert.Equal("take", ActionNow());
        File.Delete(l.Documents.Single().StoredPath);
        Assert.Equal("take", ActionNow());
    }

    [Fact]
    public async Task Pdf_floor_plan_keeps_the_exact_state_of_the_old_plan()
    {
        var (hub, l, id) = await PulledAsync();
        var item = Changed(id, "areas", 2);
        item.Data["areas"]![0]!["floorPlan"] = Plan("f6", ".pdf");
        await Pull().ApplyAsync(hub, item, l, null, null, false, Guid.Empty, default);
        Assert.Equal("take", Action(Changed(id, "areas", 3), l, "areas"));
        await EditDetailAsync(l, "plan-author");
        Assert.Equal("conflict", Action(Changed(id, "areas", 3), l, "areas"));
    }

    // ── Stände früherer Versionen ────────────────────────────────────────────

    /// <summary>So verglich die vorige Version Dokumente und Areale (unverändert übernommen).</summary>
    private static string? OldLocalValue(string field, Location l)
    {
        static string? Canon(IEnumerable<JsonObject> items)
        {
            var arr = new JsonArray(items.Select(i => (JsonNode?)i).ToArray());
            return arr.Count == 0 ? null : arr.ToJsonString();
        }
        return field switch
        {
            "areas" => Canon(l.Areas.OrderBy(a => a.SortOrder).ThenBy(a => a.Name).Select(a => new JsonObject
            {
                ["name"] = a.Name, ["floorPlan"] = a.BackgroundImageUrl,
                ["rooms"] = new JsonArray(a.Rooms.OrderBy(r => r.SortOrder).ThenBy(r => r.Name).Select(r => (JsonNode?)new JsonObject
                    { ["name"] = r.Name, ["capacity"] = r.Capacity, ["notes"] = r.Notes }).ToArray()),
            })),
            "documents" => Canon(l.Documents.OrderBy(x => x.FileName).Select(x => new JsonObject { ["name"] = x.FileName, ["size"] = x.FileSizeBytes })),
            _ => LocationHubPull.LocalValue(field, l),
        };
    }

    /// <summary>So schrieb die vorige Version den Stand: bei jeder Übernahme alle Felder mit dem, was gerade hier stand.</summary>
    private static string OldSnapshot(HubItem item, Location l)
    {
        JsonObject Map(Func<string, string?> value) =>
            new(LocationHubPull.Fields.Select(f => KeyValuePair.Create(f, value(f) is { } v ? (JsonNode?)JsonValue.Create(v) : null)));
        return new JsonObject { ["hub"] = Map(f => LocationHubPull.HubValue(f, item.Data)), ["local"] = Map(f => OldLocalValue(f, l)) }.ToJsonString();
    }

    /// <summary>So plant die vorige Version (unverändert übernommen), um das Zurückwechseln zu prüfen.</summary>
    private static string? OldAction(HubItem item, Location target, string field)
    {
        var o = JsonNode.Parse(target.PulledSnapshotJson!) as JsonObject;
        static Dictionary<string, string?> Map(JsonNode? n) =>
            (n as JsonObject)?.ToDictionary(kv => kv.Key, kv => kv.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null) ?? [];
        var (snapHub, snapLocal) = (Map(o?["hub"]), Map(o?["local"]));
        var hub = LocationHubPull.HubValue(field, item.Data);
        var local = OldLocalValue(field, target);
        var localChanged = local != snapLocal.GetValueOrDefault(field)
                           || (field is not ("links" or "areas" or "documents") && snapLocal.GetValueOrDefault(field) != snapHub.GetValueOrDefault(field));
        if (hub == snapHub.GetValueOrDefault(field) || (local == snapLocal.GetValueOrDefault(field) && hub == local)) return null;
        _ = LocationHubPull.Display(field, local);
        return localChanged ? "conflict" : "take";
    }

    [Theory]
    [InlineData("documents", true)]
    [InlineData("areas", true)]
    [InlineData("links", true)]
    [InlineData("address", true)]
    [InlineData("documents", false)]
    [InlineData("areas", false)]
    public async Task Old_snapshot_asks_once_when_own_changes_cannot_be_ruled_out(string field, bool editedHere)
    {
        var (hub, l, id) = await PulledAsync();
        if (editedHere) await EditHereAsync(l, field);
        l.PulledSnapshotJson = OldSnapshot(Item(Burg(), id), l);   // die eigene Änderung gilt dort schon als abgeglichen
        Assert.Empty(Pull().Plan(Item(Burg(), id), l, null, false));   // ohne Änderung im Hub keine Frage
        Assert.Equal("conflict", Action(Changed(id, field, 2), l, field));

        // Eine andere Übernahme dazwischen schreibt den Stand neu: das Feld bleibt ungeklärt
        await Pull().ApplyAsync(hub, Changed(id, "", 2, "Beschreibung 2"), l, null, null, false, Guid.Empty, default);
        var item = Changed(id, field, 3, "Beschreibung 2");
        Assert.Equal("conflict", Action(item, l, field));
        Assert.Equal(editedHere, HasOwn(l));

        // Einmal entschieden, danach ohne Rückfrage
        await Pull().ApplyAsync(hub, item, l, null, Choose(field, "hub"), false, Guid.Empty, default);
        Assert.Empty(Pull().Plan(item, l, null, false));
        Assert.Equal("take", Action(Changed(id, field, 4, "Beschreibung 2"), l, field));
    }

    [Theory]
    [InlineData("links")]       // stand hier wie beim Hub: sicher unverändert
    [InlineData("address")]
    public async Task Old_snapshot_does_not_ask_where_both_sides_were_equal(string field)
    {
        var (hub, l, id) = await PulledAsync();
        l.PulledSnapshotJson = OldSnapshot(Item(Burg(), id), l);
        Assert.Equal("take", Action(Changed(id, field, 2), l, field));
        await Pull().ApplyAsync(hub, Changed(id, "", 2, "Beschreibung 2"), l, null, null, false, Guid.Empty, default);
        Assert.Equal("take", Action(Changed(id, field, 3, "Beschreibung 2"), l, field));

        // Danach hier geändert: wieder eine Frage
        await EditHereAsync(l, field);
        Assert.Equal("conflict", Action(Changed(id, field, 3, "Beschreibung 2"), l, field));
    }

    [Fact]
    public async Task Old_snapshot_without_files_takes_new_ones_without_asking()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var empty = new JsonObject { ["name"] = "Burg Rabenstein" };
        var (l, _) = await Pull().ApplyAsync(hub, Item(empty, id), null, null, null, false, Guid.Empty, default);
        l.PulledSnapshotJson = OldSnapshot(Item(empty, id), l);
        Assert.All(Pull().Plan(Item(Burg(), id, 2), l, null, false), p => Assert.Equal("take", p.Action));
    }

    [Theory]
    [InlineData("documents")]
    [InlineData("areas")]
    public async Task Old_snapshot_with_a_failed_download_stays_open(string field)
    {
        var (hub, l, id) = await PulledAsync();
        await EditHereAsync(l, field);
        l.PulledSnapshotJson = OldSnapshot(Item(Burg(), id), l);
        var item = Changed(id, field, 2);
        fake.Failing[field == "areas" ? "f1.png" : "neu2.pdf"] = HttpStatusCode.ServiceUnavailable;
        var (_, issues) = await Pull().ApplyAsync(hub, item, l, null, Choose(field, "hub"), false, Guid.Empty, default);
        Assert.Single(issues);
        Assert.True(HasOwn(l));
        Assert.Equal("conflict", Action(item, l, field));
    }

    [Theory]
    [InlineData("documents")]
    [InlineData("links")]
    [InlineData("areas")]
    [InlineData("address")]
    public async Task Switching_to_the_previous_version_and_back_is_safe(string field)
    {
        var (hub, l, id) = await PulledAsync();
        // Neuer Stand, vorige Version: liest ihn wie bisher. Den genaueren bei Dokumenten und Arealen kennt sie nicht und fragt lieber.
        Assert.Equal(field is "documents" or "areas" ? "conflict" : "take", OldAction(Changed(id, field, 2), l, field));
        Assert.Null(OldAction(Item(Burg(), id), l, field));
        await EditHereAsync(l, field);
        await Pull().ApplyAsync(hub, Changed(id, "", 2, "Beschreibung 2"), l, null, null, false, Guid.Empty, default);
        Assert.Equal("conflict", OldAction(Changed(id, field, 3, "Beschreibung 2"), l, field));
        var kept = Changed(id, field, 3, "Beschreibung 2");
        await Pull().ApplyAsync(hub, kept, l, null, Choose(field, "local"), false, Guid.Empty, default);
        Assert.Null(OldAction(kept, l, field));
        Assert.Equal("conflict", OldAction(Changed(id, field, 4, "Beschreibung 2"), l, field));

        // Die vorige Version schreibt den Stand neu, danach wieder die neue: lieber noch einmal fragen, dann ist es geklärt
        l.PulledSnapshotJson = OldSnapshot(kept, l);
        Assert.Null(Action(kept, l, field));
        var last = Changed(id, field, 5, "Beschreibung 2");
        Assert.Equal("conflict", Action(last, l, field));
        await Pull().ApplyAsync(hub, last, l, null, Choose(field, "hub"), false, Guid.Empty, default);
        Assert.Equal("take", Action(Changed(id, field, 6, "Beschreibung 2"), l, field));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("kaputt")]
    [InlineData("[]")]
    [InlineData("{\"v\":2}")]
    [InlineData("{\"v\":\"x\",\"hub\":5,\"local\":{\"documents\":7}}")]
    [InlineData("{\"v\":2,\"files\":{\"documents\":5,\"areas\":{\"x\":1}}}")]
    [InlineData("{\"v\":2,\"files\":[]}")]
    public async Task Unreadable_snapshots_ask_instead_of_replacing(string? json)
    {
        var (_, l, id) = await PulledAsync();
        l.PulledSnapshotJson = json;
        var plan = Pull().Plan(Changed(id, "documents", 2), l, null, false);
        Assert.Equal("conflict", plan.Single(p => p.Field == "documents").Action);
        Assert.All(plan, p => Assert.Equal("conflict", p.Action));
    }

    [Fact]
    public async Task Catalog_reads_all_pages_with_the_key()
    {
        var hub = await HubAsync();
        fake.Records.Add(Burg());
        fake.Records.Add(new JsonObject { ["name"] = "Zeltplatz Süd" });
        fake.PageSize = 1;
        var (items, error) = await Pull().CatalogAsync(hub, fresh: true, default);
        Assert.Null(error);
        Assert.Equal(["Burg Rabenstein", "Zeltplatz Süd"], items!.Select(i => i.Name));
    }

    [Fact]
    public async Task Pull_all_lists_incomplete_locations_and_catches_up_later()
    {
        var hub = await HubAsync();
        fake.Records.Add(Burg());
        fake.Records.Add(new JsonObject { ["name"] = "Zeltplatz Süd" });
        fake.Failing["f2.pdf"] = HttpStatusCode.InternalServerError;
        async Task<string> PullAll()
        {
            var controller = new LocationHubsController(db, Sync(), Pull(), new LocationHubSignal(), config)
                { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            var r = JsonSerializer.SerializeToNode(((OkObjectResult)await controller.PullAll(hub.Id, default)).Value)!;
            var incomplete = string.Join(";", r["incomplete"]!.AsArray().Select(i => $"{i!["name"]}:{i["issues"]![0]!["Field"]}"));
            return $"neu {r["created"]}, aktualisiert {r["updated"]}, gleich {r["unchanged"]}, offen {incomplete}";
        }

        Assert.Equal("neu 2, aktualisiert 0, gleich 0, offen Burg Rabenstein:documents", await PullAll());
        Assert.Equal("neu 0, aktualisiert 0, gleich 1, offen Burg Rabenstein:documents", await PullAll());
        fake.Failing.Clear();
        Assert.Equal("neu 0, aktualisiert 1, gleich 1, offen ", await PullAll());
        Assert.Equal("neu 0, aktualisiert 0, gleich 2, offen ", await PullAll());
    }

    // ── Neuerungen beim Hub (stündlich) ──────────────────────────────────────

    private LocationHubsController HubsController() =>
        new(db, Sync(), Pull(), new LocationHubSignal(), config) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    private async Task<(LocationHub Hub, Location Location)> PulledFromCatalogAsync()
    {
        fake.Records.Add(Burg());
        var hub = await HubAsync();
        var (items, _) = await Pull().CatalogAsync(hub, fresh: true, default);
        var (l, _) = await Pull().ApplyAsync(hub, items!.Single(), null, null, null, false, Guid.Empty, default);
        return (hub, l);
    }

    /// <summary>Prüfung fällig machen, Hintergrundlauf; Stand mit Neuerung oder null.</summary>
    private async Task<long?> CheckHubAsync(Location l)
    {
        l.HubCheckedAt = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();
        Assert.Equal(1, await Pull().RefreshPulledAsync(default));
        return (await db.Locations.SingleAsync()).HubUpdateRevision;
    }

    private async Task<string[]> NoticeKindsAsync() =>
        JsonSerializer.SerializeToNode(((OkObjectResult)await HubsController().Notices(default)).Value)!.AsArray()
            .Select(n => n!["kind"]!.GetValue<string>()).ToArray();

    [Fact]
    public async Task Hub_news_of_a_pulled_location_are_checked_hourly()
    {
        var (_, l) = await PulledFromCatalogAsync();
        Assert.Null(l.HubUpdateRevision);

        // Gerade erst geprüft: kein Abruf beim Hub
        fake.Paths.Clear();
        Assert.Equal(0, await Pull().RefreshPulledAsync(default));
        Assert.Empty(fake.Paths);

        // Nur der Zähler des Hubs ist weiter, der Inhalt gleich: nichts Neues
        fake.RevisionBump = 5;
        Assert.Null(await CheckHubAsync(l));
        Assert.Empty(await NoticeKindsAsync());

        fake.Records[0]["description"] = "Am See";
        fake.RevisionBump = 6;
        Assert.Equal(7, await CheckHubAsync(l));
        Assert.Equal(["update"], await NoticeKindsAsync());
        Assert.NotNull(l.HubCheckedAt);

        // Geladen: keine Neuerung mehr
        var (items, _) = await Pull().CatalogAsync((await db.LocationHubs.SingleAsync()), fresh: true, default);
        await Pull().ApplyAsync(await db.LocationHubs.SingleAsync(), items!.Single(), l, null, null, false, Guid.Empty, default);
        Assert.Equal("Am See", l.Description);
        Assert.Null(l.HubUpdateRevision);
        Assert.Null(await CheckHubAsync(l));
    }

    [Fact]
    public async Task Skipped_hub_news_come_back_only_with_a_newer_version()
    {
        var (_, l) = await PulledFromCatalogAsync();
        fake.Records[0]["description"] = "Am See";
        fake.RevisionBump = 3;
        Assert.Equal(4, await CheckHubAsync(l));

        Assert.IsType<NoContentResult>(await HubsController().SkipHubUpdate(l.Id, default));
        Assert.Null(l.HubUpdateRevision);
        Assert.Equal(4, l.HubSkippedRevision);
        Assert.Null(await CheckHubAsync(l));
        Assert.Empty(await NoticeKindsAsync());

        fake.Records[0]["description"] = "Am Fluss";
        fake.RevisionBump = 8;
        Assert.Equal(9, await CheckHubAsync(l));
        Assert.IsType<NotFoundResult>(await HubsController().SkipHubUpdate(Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Unreachable_hub_is_asked_again_only_an_hour_later()
    {
        var (hub, l) = await PulledFromCatalogAsync();
        l.HubCheckedAt = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();
        hub.ApiKeyProtected = null;   // Liste nicht abrufbar
        await db.SaveChangesAsync();

        await Pull().RefreshPulledAsync(default);
        Assert.True(l.HubCheckedAt > DateTime.UtcNow.AddMinutes(-1));
        Assert.Null(l.HubUpdateRevision);
    }

    [Fact]
    public async Task Check_compares_only_the_same_record()
    {
        var (_, l) = await PulledFromCatalogAsync();
        fake.Records[0]["description"] = "Am See";
        fake.RevisionBump = 2;
        var (items, _) = await Pull().CatalogAsync(await db.LocationHubs.SingleAsync(), fresh: true, default);
        Pull().CheckUpdate(l, items!.Single());
        Assert.Equal(3, l.HubUpdateRevision);

        // Ein anderer Datensatz (zusammengeführt) gilt nicht als Neuerung dieser Location
        l.HubUpdateRevision = null;
        Pull().CheckUpdate(l, Item(Burg(), Guid.NewGuid(), revision: 99));
        Assert.Null(l.HubUpdateRevision);
    }

    [Fact]
    public async Task Without_key_the_catalog_explains_what_is_missing()
    {
        var hub = await HubAsync();
        hub.ApiKeyProtected = null;
        await db.SaveChangesAsync();
        var (items, error) = await Pull().CatalogAsync(hub, fresh: true, default);
        Assert.Null(items);
        Assert.Contains("API-Schlüssel", error);
        Assert.Empty(fake.Paths);
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public bool Fail;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            Fail ? throw new DbUpdateException("Datenbank weg") : base.SavingChangesAsync(eventData, result, ct);
    }

    private sealed class FakeStorage : IFileStorageService
    {
        public readonly List<string> Files = [];
        /// <summary>Inhalt, der kein Bild ist.</summary>
        public string? Invalid;
        /// <summary>Upload-Ordner, in dem die Dateien wirklich liegen.</summary>
        public string Root = "";

        public string PathOf(string url) => Path.Combine(Root, url["/uploads/".Length..]);

        public async Task<string?> SaveImageAsync(Stream? stream, string? originalFileName, string subfolder, CancellationToken ct = default)
        {
            using var reader = new StreamReader(stream!);
            var content = await reader.ReadToEndAsync(ct);
            if (Invalid != null && content.Contains(Invalid)) throw new InvalidImageException("kein Bild");
            var url = $"/uploads/{subfolder}/{Guid.NewGuid()}{Path.GetExtension(originalFileName)}";
            Files.Add(url);
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(url))!);
            await File.WriteAllTextAsync(PathOf(url), content, ct);
            return url;
        }

        public void TryDelete(string? relativeUrl)
        {
            if (Files.Remove(relativeUrl!)) File.Delete(PathOf(relativeUrl!));
        }
    }

    /// <summary>Simulierter Exchange Hub: Liste in Seiten, einzelne Dateien.</summary>
    private sealed class FakeHub : HttpMessageHandler
    {
        public readonly List<JsonObject> Records = [];
        public int PageSize = 500;
        /// <summary>Zählt die Stände aller Datensätze hoch (Änderung beim Hub), ohne ihre Kennungen zu ändern.</summary>
        public long RevisionBump;
        public readonly List<string> Paths = [];
        public readonly List<string> Auth = [];
        /// <summary>Dateien, die nicht kommen: Status der Antwort, null = Verbindung abgebrochen.</summary>
        public readonly Dictionary<string, HttpStatusCode?> Failing = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.ToString());
            Auth.Add(request.Headers.Authorization?.ToString() ?? "");
            var path = request.RequestUri!.AbsolutePath.Replace("/api/exchange-hub/", "");
            if (path == "v1/whoami") return Task.FromResult(Json(new JsonObject { ["status"] = "active" }));
            if (path.StartsWith("v1/files/"))
            {
                var name = path["v1/files/".Length..];
                if (Failing.TryGetValue(name, out var status))
                    return status is { } s ? Task.FromResult(new HttpResponseMessage(s)) : throw new HttpRequestException("abgebrochen");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 " + name)) });
            }
            if (path == "v1/datasets/locations/records")
            {
                var since = long.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["since"] ?? "0");
                var page = Records.Select((d, i) => (Rev: i + 1L, Data: d)).Where(x => x.Rev > since).Take(PageSize).ToList();
                var more = Records.Count > since + page.Count;
                return Task.FromResult(Json(new JsonObject
                {
                    ["records"] = new JsonArray(page.Select(x => (JsonNode?)new JsonObject
                    {
                        ["id"] = new Guid((int)x.Rev, 0, 0, new byte[8]).ToString(), ["revision"] = x.Rev + RevisionBump, ["status"] = "active", ["data"] = x.Data.DeepClone(),
                    }).ToArray()),
                    ["nextSince"] = page.Count > 0 ? page[^1].Rev : since,
                    ["hasMore"] = more,
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"unbekannt\"}") });
        }

        private static HttpResponseMessage Json(JsonObject body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
