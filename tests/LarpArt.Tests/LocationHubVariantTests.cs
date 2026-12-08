using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

// Erweiterte Fassungen eigener, gepushter Locations beim Hub (Hinweis, Vergleich, Übernehmen, Kopie) und Löschen einer Location:
// Berichte gehen mit, Veranstaltungen brauchen die Bestätigung, der Eintrag beim Hub geht an den Hub über.
public class LocationHubVariantTests : IDisposable
{
    private readonly string uploads = Path.Combine(Path.GetTempPath(), "lhv-" + Guid.NewGuid().ToString("N"));
    private readonly AppDbContext db;
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private readonly FakeHub fake = new();
    private readonly Storage storage = new();
    private readonly IConfiguration config;
    private static readonly Guid VariantId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid OriginalId = Guid.Parse("aaaaaaaa-2222-3333-4444-555555555555");

    public LocationHubVariantTests()
    {
        Directory.CreateDirectory(uploads);
        storage.Root = uploads;
        db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["UploadsPath"] = uploads,
            ["Email:SiteUrl"] = "https://tickets.example.org",
        }).Build();
    }

    public void Dispose()
    {
        db.Dispose();
        try { Directory.Delete(uploads, true); } catch (IOException) { }
    }

    private LocationHubSync Sync() => new(db, new Factory(fake), protection, config, new LocationHubSignal(), NullLogger<LocationHubSync>.Instance);
    private LocationHubPull Pull() => new(db, Sync(), storage, new MemoryCache(new MemoryCacheOptions()), config, NullLogger<LocationHubPull>.Instance);

    private static ClaimsPrincipal Admin() => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "Admin")], "test"));

    private LocationHubsController Hubs() => new(db, Sync(), Pull(), new LocationHubSignal(), config)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Admin() } } };

    private LocationsController Locations() => new(db, null!, null!, Sync())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Admin() } } };

    private static JsonNode Body(IActionResult result)
    {
        var ok = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.True(ok.StatusCode is null or 200, $"Status {ok.StatusCode}: {JsonSerializer.Serialize(ok.Value)}");
        return JsonSerializer.SerializeToNode(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 200 };

    private async Task<(LocationHub Hub, Location Location, LocationHubLink Link)> PushedAsync()
    {
        var hub = new LocationHub { Id = Guid.NewGuid(), Name = "Larp-Locations", BaseUrl = "https://hub.example" };
        db.LocationHubs.Add(hub);
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid() });
        await db.SaveChangesAsync();
        // Erst der Schlüssel (ein neuer Schlüssel verwirft alle Verknüpfungen), dann die gepushte Location
        await Sync().SetApiKeyAsync(hub, "ehk_test_0123456789abcdef", default);
        Assert.Equal(LocationHubStatus.Active, hub.Status);
        var location = new Location { Id = Guid.NewGuid(), Name = "Faustballplatz Hörbach", Address = "Schönbacher Straße 1, 35745 Herborn", Description = "Zeltplatz mit Sanitär" };
        db.Locations.Add(location);
        var link = new LocationHubLink { Id = Guid.NewGuid(), LocationId = location.Id, HubId = hub.Id, HubRecordId = OriginalId, HubVersion = 1, HubStatus = "active", PushedAt = DateTime.UtcNow, PayloadHash = "x" };
        db.LocationHubLinks.Add(link);
        await db.SaveChangesAsync();
        fake.OwnId = location.Id;
        fake.Calls.Clear();
        return (hub, location, link);
    }

    private static JsonObject Extended() => new()
    {
        ["name"] = "Faustballplatz Hörbach",
        ["address"] = "Schönbacher Straße 1, 35745 Herborn",
        ["description"] = "Zeltplatz mit Sanitär, Strom am Platz und Feuerstelle",
        ["maxCapacity"] = 120,
        ["areas"] = new JsonArray(new JsonObject
        {
            ["name"] = "Wiese",
            ["rooms"] = new JsonArray(new JsonObject { ["name"] = "Zeltfläche A", ["capacity"] = 60 }),
        }),
        ["documents"] = new JsonArray(new JsonObject
        {
            ["fileId"] = "f2", ["name"] = "Platzordnung.pdf", ["url"] = "https://hub.example/api/exchange-hub/v1/files/f2.pdf", ["license"] = "CC0-1.0", ["author"] = "Rackelhahn",
        }),
    };

    private void Announce(int version = 2, JsonObject? data = null)
    {
        fake.Variants = new JsonArray(new JsonObject
        {
            ["id"] = VariantId.ToString(), ["version"] = version, ["contentUpdatedAt"] = "2026-12-04T10:00:00Z", ["source"] = "Rackelhahn e.V.", ["author"] = "Rackelhahn",
        });
        fake.VariantRecord = new JsonObject
        {
            ["id"] = VariantId.ToString(), ["uri"] = "https://hub.example/api/exchange-hub/r/locations/" + VariantId, ["revision"] = 40 + version, ["version"] = version,
            ["status"] = "variant", ["variantOf"] = OriginalId.ToString(), ["contentUpdatedAt"] = "2026-12-04T10:00:00Z", ["source"] = "Rackelhahn e.V.",
            ["data"] = data ?? Extended(),
        };
    }

    [Fact]
    public void Variants_are_read_and_a_newer_version_reports_again()
    {
        var link = new LocationHubLink();
        link.VariantsJson = HubVariants.Write(HubVariants.Parse(JsonNode.Parse(
            $$"""[{"id":"{{VariantId}}","version":2,"contentUpdatedAt":"2026-12-04T10:00:00Z","source":"Rackelhahn e.V."},{"id":"kaputt"},{"version":3}]""")));
        var v = Assert.Single(HubVariants.Read(link.VariantsJson));
        Assert.Equal((VariantId, 2, "Rackelhahn e.V."), (v.Id, v.Version, v.Source));
        Assert.Single(HubVariants.Open(link));

        HubVariants.MarkHandled(link, VariantId, 2);
        Assert.Empty(HubVariants.Open(link));
        // Dieselbe Fassung, neuer Stand: meldet sich wieder
        link.VariantsJson = HubVariants.Write([v with { Version = 3 }]);
        Assert.Single(HubVariants.Open(link));
        // Ältere Hubs melden keine Fassungen
        Assert.Null(HubVariants.Write(HubVariants.Parse(null)));
    }

    [Fact]
    public async Task Hub_reports_a_variant_and_the_list_shows_a_notice()
    {
        var (hub, location, link) = await PushedAsync();
        Announce();
        Assert.Empty(Body(await Hubs().Notices(default)).AsArray());

        // Der Hintergrundlauf fragt nach
        Assert.Equal(1, await Sync().RefreshVariantsAsync(default));
        Assert.NotNull(link.VariantsCheckedAt);
        var notice = Assert.Single(Body(await Hubs().Notices(default)).AsArray());
        Assert.Equal(location.Id, Guid.Parse(notice!["locationId"]!.GetValue<string>()));
        // gleich danach nicht noch einmal
        Assert.Equal(0, await Sync().RefreshVariantsAsync(default));

        var state = Body(await Hubs().State(location.Id, default));
        var v = Assert.Single(state["hubs"]![0]!["variants"]!.AsArray());
        Assert.True(v!["isNew"]!.GetValue<bool>());
        Assert.Equal("Rackelhahn e.V.", v["source"]!.GetValue<string>());

        // Ausblenden: bis zur nächsten Änderung
        Assert.Equal(204, Status(await Hubs().VariantDismiss(location.Id, hub.Id, VariantId, default)));
        Assert.Empty(Body(await Hubs().Notices(default)).AsArray());
        Announce(version: 3);
        Assert.Single(Body(await Hubs().State(location.Id, default))["hubs"]![0]!["variants"]!.AsArray(), x => x!["isNew"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Current_version_is_marked_and_the_own_version_can_be_filed_under_it()
    {
        var (hub, location, link) = await PushedAsync();
        Announce();
        fake.Variants![0]!["current"] = true;
        fake.OwnIsCurrent = false;
        await Sync().RefreshVariantsAsync(default);

        var h = Body(await Hubs().State(location.Id, default))["hubs"]![0]!;
        Assert.True(h["variants"]![0]!["current"]!.GetValue<bool>());
        Assert.False(h["ownIsCurrent"]!.GetValue<bool>());
        Assert.Null(h["ownHistorizedInto"]);

        // Eigene Version unterordnen: nur beim Hub, die Location hier bleibt
        Body(await Hubs().HistorizeOwn(location.Id, hub.Id, new HistorizeOwnRequest(VariantId), default));
        Assert.Contains(fake.Calls, c => c == $"POST v1/datasets/locations/records/{location.Id}/historize");
        Assert.Equal(VariantId, fake.OwnHistorizedInto);
        h = Body(await Hubs().State(location.Id, default))["hubs"]![0]!;
        Assert.Equal(VariantId, Guid.Parse(h["ownHistorizedInto"]!.GetValue<string>()));
        Assert.Equal("Zeltplatz mit Sanitär", (await db.Locations.SingleAsync(l => l.Id == location.Id)).Description);
        Assert.False(link.Dirty);

        // zurücknehmen
        Body(await Hubs().HistorizeOwn(location.Id, hub.Id, new HistorizeOwnRequest(null), default));
        Assert.Null(fake.OwnHistorizedInto);
        // unbekannte Version
        Assert.Equal(404, Status(await Hubs().HistorizeOwn(location.Id, hub.Id, new HistorizeOwnRequest(Guid.NewGuid()), default)));

        // Eine historisierte Fassung löst keinen Hinweis mehr aus
        fake.Variants[0]!["historizedInto"] = OriginalId.ToString();
        fake.Variants[0]!["version"] = 9;
        Body(await Hubs().State(location.Id, default));
        Assert.Empty(Body(await Hubs().Notices(default)).AsArray());
    }

    [Fact]
    public async Task Filing_reports_a_hub_that_does_not_know_it_yet()
    {
        var (hub, location, _) = await PushedAsync();
        Announce();
        await Sync().RefreshVariantsAsync(default);
        fake.HistorizeKnown = false;   // Hub vor 0.7.0
        var refused = Assert.IsType<BadRequestObjectResult>(await Hubs().HistorizeOwn(location.Id, hub.Id, new HistorizeOwnRequest(VariantId), default));
        Assert.Contains("0.7.0", JsonSerializer.Serialize(refused.Value));
    }

    [Fact]
    public async Task Selected_fields_are_adopted_and_the_location_stays_own()
    {
        var (hub, location, link) = await PushedAsync();
        Announce();
        await Sync().RefreshVariantsAsync(default);

        var plan = Body(await Hubs().VariantPlan(location.Id, hub.Id, VariantId, default));
        var fields = plan["differences"]!.AsArray().Select(d => d!["field"]!.GetValue<string>()).ToList();
        Assert.Equal(["description", "maxCapacity", "areas", "documents"], fields);   // Name und Adresse sind gleich
        Assert.Equal("Rackelhahn e.V.", plan["source"]!.GetValue<string>());

        var result = Body(await Hubs().VariantApply(location.Id, hub.Id, VariantId,
            new VariantApplyRequest(new Dictionary<string, string> { ["description"] = "hub", ["maxCapacity"] = "local", ["areas"] = "hub" }), default));
        Assert.Equal(["description", "areas"], result["taken"]!.AsArray().Select(x => x!.GetValue<string>()).ToList());

        var saved = await db.Locations.Include(l => l.Areas).ThenInclude(a => a.Rooms).Include(l => l.Documents).SingleAsync(l => l.Id == location.Id);
        Assert.Contains("Feuerstelle", saved.Description);
        Assert.Null(saved.MaxCapacity);                       // nicht gewählt
        Assert.Empty(saved.Documents);                        // nicht gewählt
        Assert.Equal(60, Assert.Single(Assert.Single(saved.Areas).Rooms).Capacity);
        // bleibt eine eigene Location und wird wieder gepusht
        Assert.False(saved.IsPulled);
        Assert.False(saved.HubPushDisabled);
        Assert.True(link.Dirty);
        // die Fassung gilt als gesehen
        Assert.Empty(HubVariants.Open(link));
    }

    [Fact]
    public async Task Complete_overwrite_takes_everything_but_keeps_what_was_never_shared()
    {
        var (hub, location, link) = await PushedAsync();
        // Eigenes Dokument ohne Rechteangaben (ging nie an den Hub) und eines mit (ging hin, fehlt in der Fassung)
        var dir = Path.Combine(uploads, "locations", location.Id.ToString());
        Directory.CreateDirectory(dir);
        LocationDocument Doc(string name, string? license)
        {
            var path = Path.Combine(dir, Guid.NewGuid() + ".pdf");
            File.WriteAllText(path, "%PDF-1.4 " + name);
            return new LocationDocument { Id = Guid.NewGuid(), LocationId = location.Id, FileName = name, StoredPath = path, ContentType = "application/pdf", License = license, Author = license == null ? null : "Wir" };
        }
        db.LocationDocuments.AddRange(Doc("Intern.pdf", null), Doc("Alt.pdf", "CC0-1.0"));
        // Eigenes Areal mit Grundriss ohne Rechteangaben, gleichnamig in der Fassung ohne Grundriss
        db.LocationAreas.Add(new LocationArea { Id = Guid.NewGuid(), LocationId = location.Id, Name = "Wiese", BackgroundImageUrl = "/uploads/location-area-bg/eigen.png" });
        db.LocationAreas.Add(new LocationArea { Id = Guid.NewGuid(), LocationId = location.Id, Name = "Altes Areal" });
        location.MaxCapacity = 80;
        await db.SaveChangesAsync();
        Announce();
        await Sync().RefreshVariantsAsync(default);

        var result = Body(await Hubs().VariantApply(location.Id, hub.Id, VariantId, new VariantApplyRequest(null, All: true), default));
        Assert.Empty(result["issues"]!.AsArray());

        var saved = await db.Locations.Include(l => l.Areas).ThenInclude(a => a.Rooms).Include(l => l.Documents).SingleAsync(l => l.Id == location.Id);
        Assert.Equal(120, saved.MaxCapacity);
        Assert.Contains("Feuerstelle", saved.Description);
        Assert.Equal(["Intern.pdf", "Platzordnung.pdf"], saved.Documents.Select(d => d.FileName).OrderBy(n => n).ToList());
        var area = Assert.Single(saved.Areas);                // "Altes Areal" gibt es in der Fassung nicht
        Assert.Equal("Wiese", area.Name);
        Assert.Equal("/uploads/location-area-bg/eigen.png", area.BackgroundImageUrl);   // nie geteilter Grundriss bleibt
        Assert.False(saved.IsPulled);
        Assert.True(link.Dirty);
    }

    [Fact]
    public async Task Variant_loads_as_an_additional_pulled_location()
    {
        var (hub, location, link) = await PushedAsync();
        Announce();
        await Sync().RefreshVariantsAsync(default);

        var first = Body(await Hubs().VariantCopy(location.Id, hub.Id, VariantId, default));
        Assert.True(first["created"]!.GetValue<bool>());
        var copyId = Guid.Parse(first["locationId"]!.GetValue<string>());
        var copy = await db.Locations.SingleAsync(l => l.Id == copyId);
        Assert.True(copy.IsPulled);
        Assert.True(copy.HubPushDisabled);
        Assert.Equal(VariantId, copy.PulledRecordId);
        Assert.Equal("Faustballplatz Hörbach (Fassung von Rackelhahn e.V.)", copy.Name);
        Assert.Equal(120, copy.MaxCapacity);
        // das Original bleibt unberührt
        Assert.Equal("Zeltplatz mit Sanitär", (await db.Locations.SingleAsync(l => l.Id == location.Id)).Description);
        Assert.Empty(HubVariants.Open(link));

        // noch einmal: dieselbe Kopie
        var again = Body(await Hubs().VariantCopy(location.Id, hub.Id, VariantId, default));
        Assert.False(again["created"]!.GetValue<bool>());
        Assert.Equal(copyId, Guid.Parse(again["locationId"]!.GetValue<string>()));
        Assert.Equal(2, await db.Locations.CountAsync());
        // und im Stand der Location steht, wo die Kopie liegt
        var v = Body(await Hubs().State(location.Id, default))["hubs"]![0]!["variants"]![0]!;
        Assert.Equal(copyId, Guid.Parse(v["copyLocationId"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Only_announced_variants_of_own_locations_can_be_used()
    {
        var (hub, location, _) = await PushedAsync();
        Announce();
        // Der Hub hat diese Fassung zu dieser Location (noch) nicht gemeldet
        Assert.Equal(404, Status(await Hubs().VariantPlan(location.Id, hub.Id, VariantId, default)));
        await Sync().RefreshVariantsAsync(default);
        // Ein gewöhnlicher Datensatz unter der Kennung ist keine Fassung
        fake.VariantRecord!["status"] = "active";
        Assert.Equal(400, Status(await Hubs().VariantApply(location.Id, hub.Id, VariantId, new VariantApplyRequest(null, All: true), default)));
        Assert.Equal("Zeltplatz mit Sanitär", (await db.Locations.SingleAsync(l => l.Id == location.Id)).Description);
    }

    [Fact]
    public async Task Deleting_takes_reports_along_asks_for_events_and_hands_the_hub_entry_over()
    {
        var (hub, location, link) = await PushedAsync();
        var ev = new Event { Id = Guid.NewGuid(), Title = "Sommerlager", Slug = "sommerlager", LocationId = location.Id, StartDate = DateTime.UtcNow.AddDays(30), EndDate = DateTime.UtcNow.AddDays(33) };
        db.Events.Add(ev);
        db.LocationReports.Add(new LocationReport { Id = Guid.NewGuid(), LocationId = location.Id, AuthorUserId = Guid.NewGuid(), Title = "War gut", VisitFrom = new DateOnly(2026, 8, 1) });
        await db.SaveChangesAsync();

        var info = Body(await Locations().DeleteInfo(location.Id, default));
        Assert.Equal("Sommerlager", info["events"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(1, info["reports"]!.GetValue<int>());
        Assert.Equal("Larp-Locations", info["hubs"]![0]!.GetValue<string>());

        // Ohne Bestätigung nicht, solange eine Veranstaltung sie verwendet
        var refused = Assert.IsType<ConflictObjectResult>(await Locations().Delete(location.Id, force: false, default));
        Assert.Contains("Sommerlager", JsonSerializer.Serialize(refused.Value));
        Assert.True(await db.Locations.AnyAsync(l => l.Id == location.Id));

        Assert.Equal(204, Status(await Locations().Delete(location.Id, force: true, default)));
        Assert.False(await db.Locations.AnyAsync(l => l.Id == location.Id));
        Assert.False(await db.LocationReports.AnyAsync());
        Assert.Null((await db.Events.SingleAsync(e => e.Id == ev.Id)).LocationId);   // die Veranstaltung bleibt

        // Beim Hub: übergeben statt löschen
        Assert.True(link.Withdraw && link.Release);
        fake.Calls.Clear();
        await Sync().ProcessAsync(default);
        Assert.Contains(fake.Calls, c => c == $"POST v1/datasets/locations/records/{location.Id}/release");
        Assert.DoesNotContain(fake.Calls, c => c.StartsWith("DELETE"));
        Assert.False(await db.LocationHubLinks.AnyAsync());
    }

    [Fact]
    public async Task Handover_waits_when_the_hub_does_not_know_it_yet()
    {
        var (_, location, link) = await PushedAsync();
        fake.ReleaseKnown = false;   // Hub vor 0.6.0
        Assert.Equal(204, Status(await Locations().Delete(location.Id, force: false, default)));   // ohne Veranstaltung keine Bestätigung nötig
        await Sync().ProcessAsync(default);
        Assert.DoesNotContain(fake.Calls, c => c.StartsWith("DELETE"));   // der Eintrag bleibt dort stehen
        var waiting = await db.LocationHubLinks.SingleAsync(l => l.Id == link.Id);
        Assert.True(waiting.Withdraw && waiting.Release);
        Assert.Contains("0.6.0", waiting.LastError);
        Assert.NotNull(waiting.NextAttemptAt);
    }

    [Fact]
    public async Task Switching_the_push_off_still_withdraws()
    {
        var (_, location, link) = await PushedAsync();
        await Sync().MarkWithdrawAsync(location.Id);
        Assert.True(link.Withdraw);
        Assert.False(link.Release);
        await Sync().ProcessAsync(default);
        Assert.Contains(fake.Calls, c => c == $"DELETE v1/datasets/locations/records/{location.Id}");
    }

    // ── Hilfen ───────────────────────────────────────────────────────────────

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Storage : IFileStorageService
    {
        public string Root = "";

        public async Task<string?> SaveImageAsync(Stream? stream, string? originalFileName, string subfolder, CancellationToken ct = default)
        {
            var url = $"/uploads/{subfolder}/{Guid.NewGuid()}{Path.GetExtension(originalFileName)}";
            var path = Path.Combine(Root, url["/uploads/".Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var file = File.Create(path);
            await stream!.CopyToAsync(file, ct);
            return url;
        }

        public void TryDelete(string? relativeUrl) { }
    }

    /// <summary>Simulierter Exchange Hub ab 0.6.0: Stand der eigenen Location mit Fassungen, die Fassung selbst, Dateien, Übergabe.</summary>
    private sealed class FakeHub : HttpMessageHandler
    {
        public Guid OwnId;
        public JsonArray? Variants;
        public JsonObject? VariantRecord;
        public bool ReleaseKnown = true;
        public bool HistorizeKnown = true;
        public bool? OwnIsCurrent;
        public Guid? OwnHistorizedInto;
        public readonly List<string> Calls = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath.Replace("/api/exchange-hub/", "");
            Calls.Add($"{request.Method} {path}");
            if (path == "v1/whoami") return Ok(new JsonObject { ["status"] = "active" });
            if (path == $"v1/datasets/locations/records/own/{OwnId}")
                return Ok(new JsonObject
                {
                    ["id"] = OriginalId.ToString(), ["version"] = 1, ["status"] = "active", ["uri"] = "https://hub.example/api/exchange-hub/r/locations/" + OriginalId,
                    ["variants"] = Variants?.DeepClone(),
                    ["isCurrent"] = OwnIsCurrent, ["historizedInto"] = OwnHistorizedInto?.ToString(),
                });
            if (path == $"v1/datasets/locations/records/{VariantId}" && VariantRecord != null) return Ok((JsonObject)VariantRecord.DeepClone());
            if (path.StartsWith("v1/files/"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 " + path)) });
            if (request.Method == HttpMethod.Post && path.EndsWith("/historize"))
            {
                if (!HistorizeKnown) return NotFound();
                var body = JsonNode.Parse(request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult());
                OwnHistorizedInto = Guid.TryParse(body?["into"]?.GetValue<string>(), out var into) ? into : null;
                return Ok(new JsonObject { ["historizedInto"] = OwnHistorizedInto?.ToString() });
            }
            if (request.Method == HttpMethod.Post && path.EndsWith("/release"))
                return ReleaseKnown ? Ok(new JsonObject { ["outcome"] = "released" }) : NotFound();
            if (request.Method == HttpMethod.Delete) return Ok(new JsonObject { ["outcome"] = "deleted" });
            if (request.Method == HttpMethod.Post && path == "v1/datasets/locations/records")
                return Ok(new JsonObject { ["results"] = new JsonArray(new JsonObject { ["outcome"] = "updated", ["id"] = OriginalId.ToString() }) });
            return NotFound();
        }

        private static Task<HttpResponseMessage> NotFound() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

        private static Task<HttpResponseMessage> Ok(JsonObject body) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") });
    }
}
