using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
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
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private readonly FakeHub fake = new();
    private readonly FakeStorage storage = new();
    private readonly IConfiguration config;

    public LocationHubPullTests()
    {
        Directory.CreateDirectory(uploads);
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
        ["documents"] = new JsonArray(
            new JsonObject { ["fileId"] = "f2", ["name"] = "Hausordnung.pdf", ["url"] = "https://hub.example/api/exchange-hub/v1/files/f2.pdf", ["license"] = "CC0-1.0", ["aiGenerated"] = true },
            new JsonObject { ["fileId"] = "f3", ["name"] = "Fremd.pdf", ["url"] = "https://evil.example/f3.pdf" }),
    };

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
        var plan = LocationHubPull.Plan(Item(Burg()), null,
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
        var l = await Pull().ApplyAsync(hub, item, null, input,
            new Dictionary<string, string> { ["name"] = "hub", ["address"] = "local", ["description"] = "local" }, false, Guid.Empty, default);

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
        var doc = saved.Documents.Single();                     // die Datei auf dem fremden Server wird nicht geladen
        Assert.Equal("Hausordnung.pdf", doc.FileName);
        Assert.True(doc.AiGenerated);
        Assert.True(File.Exists(doc.StoredPath));
        Assert.DoesNotContain(fake.Paths, p => p.Contains("evil"));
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

        var plan = LocationHubPull.Plan(item, l, null, eventProtected: false);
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
        Assert.Empty(LocationHubPull.Plan(item, l, null, eventProtected: false));
    }

    [Fact]
    public async Task Own_choice_at_pull_time_is_not_overwritten_silently()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var pull = Pull();
        var l = await pull.ApplyAsync(hub, Item(Burg(), id), null, new PullInput("Burg Rabenstein", null, "Unsere Notizen", null, null),
            new Dictionary<string, string> { ["description"] = "local" }, false, Guid.Empty, default);
        var changed = Burg();
        changed["description"] = "Neu beim Hub";
        var plan = LocationHubPull.Plan(Item(changed, id, 2), (await pull.LoadAsync(l.Id, default))!, null, eventProtected: false);
        Assert.Equal("conflict", plan.Single(p => p.Field == "description").Action);
    }

    [Fact]
    public async Task Upcoming_events_turn_every_hub_change_into_a_question()
    {
        var hub = await HubAsync();
        var id = Guid.NewGuid();
        var pull = Pull();
        var l = await pull.ApplyAsync(hub, Item(Burg(), id), null, null, null, false, Guid.Empty, default);
        db.Events.Add(new Event { Id = Guid.NewGuid(), Title = "Con", Slug = "con", LocationId = l.Id, StartDate = DateTime.UtcNow.AddDays(10), EndDate = DateTime.UtcNow.AddDays(12) });
        await db.SaveChangesAsync();
        Assert.True(await pull.EventProtectedAsync(l.Id, default));

        var changed = Burg();
        changed["maxCapacity"] = 80;
        var plan = LocationHubPull.Plan(Item(changed, id, 2), (await pull.LoadAsync(l.Id, default))!, null, eventProtected: true);
        Assert.Equal("conflict", plan.Single().Action);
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

    private sealed class FakeStorage : IFileStorageService
    {
        public Task<string?> SaveImageAsync(Stream? stream, string? originalFileName, string subfolder, CancellationToken ct = default) =>
            Task.FromResult<string?>($"/uploads/{subfolder}/{Guid.NewGuid()}{Path.GetExtension(originalFileName)}");

        public void TryDelete(string? relativeUrl) { }
    }

    /// <summary>Simulierter Exchange Hub: Liste in Seiten, einzelne Dateien.</summary>
    private sealed class FakeHub : HttpMessageHandler
    {
        public readonly List<JsonObject> Records = [];
        public int PageSize = 500;
        public readonly List<string> Paths = [];
        public readonly List<string> Auth = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.ToString());
            Auth.Add(request.Headers.Authorization?.ToString() ?? "");
            var path = request.RequestUri!.AbsolutePath.Replace("/api/exchange-hub/", "");
            if (path == "v1/whoami") return Task.FromResult(Json(new JsonObject { ["status"] = "active" }));
            if (path.StartsWith("v1/files/"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 x")) });
            if (path == "v1/datasets/locations/records")
            {
                var since = long.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["since"] ?? "0");
                var page = Records.Select((d, i) => (Rev: i + 1L, Data: d)).Where(x => x.Rev > since).Take(PageSize).ToList();
                var more = Records.Count > since + page.Count;
                return Task.FromResult(Json(new JsonObject
                {
                    ["records"] = new JsonArray(page.Select(x => (JsonNode?)new JsonObject
                    {
                        ["id"] = Guid.NewGuid().ToString(), ["revision"] = x.Rev, ["status"] = "active", ["data"] = x.Data.DeepClone(),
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
