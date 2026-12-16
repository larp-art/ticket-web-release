using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

// Location-Hubs: Daten nach dem Hub-Modell, Änderungserkennung, Selbstanmeldung mit Freigabe, Liefern mit Dateien, Zurückziehen.
public class LocationHubSyncTests : IDisposable
{
    private readonly string uploads = Path.Combine(Path.GetTempPath(), "lhs-" + Guid.NewGuid().ToString("N"));
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeHub hub = new();

    public LocationHubSyncTests() => Directory.CreateDirectory(uploads);

    public void Dispose()
    {
        db.Dispose();
        try { Directory.Delete(uploads, true); } catch (IOException) { }
    }

    private readonly EphemeralDataProtectionProvider protection = new();
    private const string Key = "ehk_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private LocationHubSync Sync(string? defaultUrl = null, string? defaultKey = null) => new(db, new Factory(hub), protection,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["UploadsPath"] = uploads,
            ["Email:SiteUrl"] = "https://tickets.example.org",
            ["LocationHubs:DefaultUrl"] = defaultUrl,
            ["LocationHubs:DefaultApiKey"] = defaultKey,
        }).Build(), new LocationHubSignal(), NullLogger<LocationHubSync>.Instance);

    private async Task<Location> SeedLocationAsync()
    {
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), SiteName = "Testorga" });
        var planDir = Path.Combine(uploads, "location-area-bg");
        Directory.CreateDirectory(planDir);
        await File.WriteAllBytesAsync(Path.Combine(planDir, "plan.png"), [0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);
        var docPath = Path.Combine(uploads, "hausordnung.pdf");
        await File.WriteAllBytesAsync(docPath, Encoding.ASCII.GetBytes("%PDF-1.4 test"));
        var docx = Path.Combine(uploads, "vertrag.docx");
        await File.WriteAllBytesAsync(docx, [1, 2, 3]);

        var l = new Location
        {
            Id = Guid.NewGuid(), Name = " Burg Rabenstein ", Address = "Burgweg 1", Description = "Im Wald", What3Words = "gelb.haus.baum",
            Types = LocationType.Burg | LocationType.Zeltplatz, MaxCapacity = 120,
            GoogleMapsUrl = "https://www.google.com/maps/embed?pb=!1m18!1m12!1m3!1d2436.9!2d9.7320104!3d52.3758916!2m3!1f0!2f0!3f0",
            UpdatedAt = new DateTime(2026, 11, 19, 10, 30, 0, DateTimeKind.Utc),
        };
        l.Links.Add(new LocationLink { Id = Guid.NewGuid(), Name = "Website", Url = "https://burg.example" });
        l.Links.Add(new LocationLink { Id = Guid.NewGuid(), Name = "Kaputt", Url = "javascript:alert(1)" });
        l.Documents.Add(new LocationDocument { Id = Guid.NewGuid(), FileName = "Hausordnung.pdf", StoredPath = docPath, License = "CC-BY-4.0", Author = "Burgverein" });
        l.Documents.Add(new LocationDocument { Id = Guid.NewGuid(), FileName = "Vertrag.docx", StoredPath = docx, License = "CC0-1.0", Author = "x" });
        l.Documents.Add(new LocationDocument { Id = Guid.NewGuid(), FileName = "Preise.pdf", StoredPath = docPath });   // ohne Lizenz
        var area = new LocationArea { Id = Guid.NewGuid(), Name = "Haupthaus", BackgroundImageUrl = "/uploads/location-area-bg/plan.png",
            FloorPlanLicense = "LicenseRef-Permission", FloorPlanAiGenerated = true };
        area.Rooms.Add(new LocationRoom { Id = Guid.NewGuid(), Name = "Zimmer 1", Capacity = 4, SortOrder = 0 });
        area.Rooms.Add(new LocationRoom { Id = Guid.NewGuid(), Name = "Zimmer 2", Capacity = 6, Notes = "Etagenbetten", SortOrder = 1 });
        l.Areas.Add(area);
        db.Locations.Add(l);
        await db.SaveChangesAsync();
        return l;
    }

    private async Task<LocationHub> AddHubAsync(string status = LocationHubStatus.New, bool autoPush = true)
    {
        var h = new LocationHub { Id = Guid.NewGuid(), Name = "Hub", BaseUrl = "https://hub.example", Status = status, AutoPush = autoPush };
        db.LocationHubs.Add(h);
        await db.SaveChangesAsync();
        return h;
    }

    [Fact]
    public void Location_types_map_to_hub_keys() =>
        Assert.Equal(["castle", "hostel", "campsite", "cabin_village", "other"],
            LocationHubSync.LocationTypeKeys(LocationType.Burg | LocationType.Herberge | LocationType.Zeltplatz | LocationType.Hüttendorf | LocationType.Sonstiges));

    [Fact]
    public async Task Draft_follows_the_hub_model_and_skips_unsupported_files()
    {
        var l = await SeedLocationAsync();
        var draft = Sync().BuildDraft(await db.Locations.Include(x => x.Links).Include(x => x.Documents).Include(x => x.Areas).ThenInclude(a => a.Rooms).FirstAsync(), "https://tickets.example.org");
        var d = draft.Data;
        Assert.Equal("Burg Rabenstein", (string)d["name"]!);
        Assert.Equal($"https://tickets.example.org/l/{l.Id}", (string)d["sourceId"]!);
        Assert.Equal("2026-11-19T10:30:00Z", (string)d["sourceUpdatedAt"]!);
        Assert.Equal(52.3758916, (double)d["lat"]!);                // aus dem eingebetteten Google-Link
        Assert.Equal(9.7320104, (double)d["lng"]!);
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=52.375892,9.73201", (string)d["mapsUrl"]!);
        Assert.Equal("gelb.haus.baum", (string)d["what3words"]!);
        Assert.Equal("CC-BY-4.0", (string)d["documents"]![0]!["license"]!);
        Assert.Equal("Burgverein", (string)d["documents"]![0]!["author"]!);
        Assert.Equal(["castle", "campsite"], d["locationTypes"]!.AsArray().Select(x => (string)x!).ToArray());
        Assert.Single(d["links"]!.AsArray());                       // javascript: fällt weg
        Assert.Single(d["documents"]!.AsArray());                   // docx nimmt der Hub nicht an, Preise.pdf hat keine Lizenz
        var area = d["areas"]![0]!;
        Assert.Equal(2, area["rooms"]!.AsArray().Count);
        Assert.Equal(6, (int)area["rooms"]![1]!["capacity"]!);
        Assert.Equal("LicenseRef-Permission", (string)area["floorPlan"]!["license"]!);
        Assert.True((bool)area["floorPlan"]!["aiGenerated"]!);
        Assert.Equal(2, draft.Files.Count);
        Assert.DoesNotContain("Assignment", d.ToJsonString());      // keine Teilnehmerdaten
    }

    [Fact]
    public async Task Hash_ignores_the_timestamp_but_not_file_contents()
    {
        await SeedLocationAsync();
        var sync = Sync();
        var loc = await db.Locations.Include(x => x.Links).Include(x => x.Documents).Include(x => x.Areas).ThenInclude(a => a.Rooms).FirstAsync();
        const string site = "https://tickets.example.org";
        var a = LocationHubSync.Hash(sync.BuildDraft(loc, site));
        loc.UpdatedAt = loc.UpdatedAt.AddDays(1);
        var b = LocationHubSync.Hash(sync.BuildDraft(loc, site));
        Assert.Equal(a, b);
        await File.WriteAllBytesAsync(Path.Combine(uploads, "location-area-bg", "plan.png"), [0x89, 0x50, 0x4E, 0x47, 9, 9]);
        Assert.NotEqual(a, LocationHubSync.Hash(sync.BuildDraft(loc, site)));
        loc.Areas.First().FloorPlanLicense = null;                  // Grundriss ohne Lizenz geht nicht mehr mit
        var withoutPlan = sync.BuildDraft(loc, site);
        Assert.Null(withoutPlan.Data["areas"]![0]!["floorPlan"]);
        Assert.Single(withoutPlan.Files);
    }

    [Theory]
    [InlineData("https://www.google.com/maps/embed?pb=!1m18!1m12!1m3!1d2436.9!2d9.7320104!3d52.3758916!2m3", 52.3758916, 9.7320104)]
    [InlineData("https://www.google.com/maps/place/Burg/@50.1234567,8.7654321,15z/data=!3m1!4b1!4m6!3m5!1s0x0:0x0!8m2!3d50.1239!4d8.7661", 50.1239, 8.7661)]
    [InlineData("https://www.google.com/maps/@48.5,11.25,14z", 48.5, 11.25)]
    [InlineData("https://maps.google.com/?q=47.1%2C-3.25", 47.1, -3.25)]
    public void Coordinates_are_read_from_google_links(string url, double lat, double lng)
    {
        var p = LocationGeo.FromMapsUrl(url);
        Assert.NotNull(p);
        Assert.Equal(lat, p!.Value.Lat, 6);
        Assert.Equal(lng, p.Value.Lng, 6);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://www.google.com/maps/embed?pb=x")]
    [InlineData("https://www.google.com/maps/@0,0,3z")]
    public void Links_without_coordinates_give_none(string? url) => Assert.Null(LocationGeo.FromMapsUrl(url));

    [Theory]
    [InlineData(null, null, false, false)]
    [InlineData("CC-BY-4.0", null, false, false)]
    [InlineData("CC-BY-4.0", "Orga", false, true)]
    [InlineData("CC0-1.0", null, true, true)]
    [InlineData(null, "Orga", true, false)]
    public void Files_are_shared_only_with_license_and_author_or_ai(string? license, string? author, bool ai, bool expected) =>
        Assert.Equal(expected, LocationFileRights.Shareable(license, author, ai));

    [Fact]
    public async Task Without_key_nothing_is_delivered_and_the_admin_is_told()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        hub.Approved = true;
        var sync = Sync();
        await sync.MarkChangedAsync(l.Id);
        await sync.ProcessAsync(default);
        Assert.Equal(LocationHubStatus.New, h.Status);
        Assert.Equal(LocationHubSync.NoKeyError, h.LastError);
        Assert.Equal(0, hub.Requests);
        Assert.True((await db.LocationHubLinks.SingleAsync()).Dirty);   // bleibt liegen, bis ein Schlüssel da ist
    }

    [Theory]
    [InlineData("ehk_aaaaaaaaaaaaaaaaaaaaaaaa", true)]
    [InlineData("  ehk_aaaaaaaaaaaaaaaaaaaaaaaa  ", true)]
    [InlineData("ehk_kurz", false)]
    [InlineData("abc_aaaaaaaaaaaaaaaaaaaaaaaa", false)]
    [InlineData("ehk_aaaa aaaaaaaaaaaaaaaaaaaa", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Key_format_is_checked(string? key, bool valid) => Assert.Equal(valid, LocationHubSync.CheckKeyFormat(key) == null);

    [Fact]
    public async Task Default_key_applies_only_to_the_default_hub_and_only_without_an_assigned_key()
    {
        var other = await AddHubAsync();
        var main = new LocationHub { Id = Guid.NewGuid(), Name = "larp-locations.eu", BaseUrl = "https://larp-locations.eu" };
        db.LocationHubs.Add(main);
        await db.SaveChangesAsync();
        var sync = Sync("https://larp-locations.eu/", "ehk_entwicklung_standard_0000000000");

        Assert.Equal("default", sync.KeySource(main));
        Assert.Equal("ehk_entwicklung_standard_0000000000", sync.ApiKeyOf(main));
        Assert.Equal("ehk_entw…", sync.KeyHint(main));
        Assert.Null(sync.KeySource(other));

        hub.Approved = true;
        await sync.SetApiKeyAsync(main, Key, default);
        Assert.Equal("assigned", sync.KeySource(main));
        Assert.Equal(Key, sync.ApiKeyOf(main));
        Assert.Equal("Bearer " + Key, hub.LastAuth);   // sofort geprüft, mit dem hinterlegten Schlüssel
        Assert.Equal(LocationHubStatus.Active, main.Status);
        Assert.DoesNotContain(Key, main.ApiKeyProtected!);   // verschlüsselt gespeichert

        await sync.SetApiKeyAsync(main, null, default);
        Assert.Equal("default", sync.KeySource(main));
        Assert.Null(Sync().KeySource(main));   // ohne Standardschlüssel in der Konfiguration: keiner
    }

    [Fact]
    public async Task Pending_application_waits_then_delivers()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        var sync = Sync();
        await sync.SetApiKeyAsync(h, Key, default);
        Assert.Equal(LocationHubStatus.Pending, h.Status);
        Assert.Equal(0, hub.RecordPosts);

        hub.Approved = true;
        h.LastCheckAt = null;
        await db.SaveChangesAsync();
        await sync.ProcessAsync(default);
        Assert.Equal(LocationHubStatus.Active, h.Status);
        Assert.Equal(1, hub.RecordPosts);
        _ = l;
    }

    [Fact]
    public async Task New_key_forgets_the_old_state_and_delivers_everything_again()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        hub.Approved = true;
        var sync = Sync();
        await sync.SetApiKeyAsync(h, Key, default);
        await sync.ProcessAsync(default);
        Assert.Equal(1, hub.RecordPosts);
        Assert.False((await db.LocationHubLinks.SingleAsync()).Dirty);

        await sync.SetApiKeyAsync(h, "ehk_" + new string('b', 40), default);
        var link = await db.LocationHubLinks.SingleAsync();
        Assert.True(link.Dirty);
        Assert.Null(link.HubRecordId);
        await sync.ProcessAsync(default);
        Assert.Equal(2, hub.RecordPosts);
        Assert.Equal("Bearer ehk_" + new string('b', 40), hub.LastAuth);
        _ = l;
    }

    [Theory]
    [InlineData("https://larp-locations.eu", "https://larp-locations.eu", null)]
    [InlineData(" https://larp-locations.eu/ ", "https://larp-locations.eu", null)]
    [InlineData("https://larp-locations.eu/?key=ehk_abc", "https://larp-locations.eu", "ehk_abc")]
    [InlineData("https://hub.example:8443?apiKey=ehk_x%2By", "https://hub.example:8443", "ehk_x+y")]
    public void Hub_address_may_carry_the_key(string raw, string url, string? key)
    {
        var (u, k, error) = LocationHubSync.ParseAddress(raw, allowHttp: false);
        Assert.Null(error);
        Assert.Equal(url, u);
        Assert.Equal(key, k);
    }

    [Theory]
    [InlineData("http://larp-locations.eu")]
    [InlineData("https://larp-locations.eu/api")]
    [InlineData("https://larp-locations.eu/?foo=1")]
    [InlineData("https://user:pw@larp-locations.eu")]
    [InlineData("larp-locations.eu")]
    public void Bad_hub_addresses_are_rejected(string raw) => Assert.NotNull(LocationHubSync.ParseAddress(raw, allowHttp: false).Error);

    [Fact]
    public async Task Pulled_locations_are_never_pushed()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        l.PulledRecordId = Guid.NewGuid();
        await db.SaveChangesAsync();
        await Sync().MarkChangedAsync(l.Id);
        Assert.Empty(await db.LocationHubLinks.ToListAsync());
        hub.Approved = true;
        await Sync().SetApiKeyAsync(h, Key, default);   // neuer Schlüssel pusht alles neu – außer gezogenen
        Assert.Empty(await db.LocationHubLinks.ToListAsync());
    }

    [Fact]
    public async Task Change_sets_updated_at_even_without_hubs()
    {
        var l = await SeedLocationAsync();
        var before = l.UpdatedAt;
        await Sync().MarkChangedAsync(l.Id);
        Assert.True((await db.Locations.AsNoTracking().FirstAsync()).UpdatedAt > before);
    }

    [Fact]
    public async Task Changes_mark_only_hubs_with_automatic_delivery_and_respect_opt_out()
    {
        var l = await SeedLocationAsync();
        var auto = await AddHubAsync();
        var manual = await AddHubAsync(autoPush: false);
        await Sync().MarkChangedAsync(l.Id);
        var links = await db.LocationHubLinks.ToListAsync();
        Assert.Single(links);
        Assert.Equal(auto.Id, links[0].HubId);
        Assert.True(links[0].Dirty);

        l.HubPushDisabled = true;
        db.LocationHubLinks.RemoveRange(links);
        await db.SaveChangesAsync();
        await Sync().MarkChangedAsync(l.Id);
        Assert.Empty(await db.LocationHubLinks.ToListAsync());
        _ = manual;
    }

    [Fact]
    public async Task Assigned_key_delivers_with_files()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        var sync = Sync();
        hub.Approved = true;
        await sync.SetApiKeyAsync(h, Key, default);
        await sync.MarkChangedAsync(l.Id);

        // whoami 200, dann Dateien hochladen und liefern
        await sync.ProcessAsync(default);
        Assert.Equal(LocationHubStatus.Active, h.Status);
        Assert.Equal(1, hub.RecordPosts);
        Assert.Equal(2, hub.Uploads);
        var link = await db.LocationHubLinks.SingleAsync();
        Assert.False(link.Dirty);
        Assert.Equal(1, link.HubVersion);
        Assert.Equal("https://hub.example/api/exchange-hub/r/locations/" + hub.RecordId, link.HubUri);
        var sent = hub.LastRecord!;
        Assert.Equal(hub.FileIds[0], (string)sent["documents"]![0]!["fileId"]!);
        Assert.Equal("Bearer " + Key, hub.LastAuth);

        // Unverändert: nicht erneut liefern, Dateien schon bekannt
        await sync.MarkChangedAsync(l.Id);
        await sync.ProcessAsync(default);
        Assert.Equal(1, hub.RecordPosts);
    }

    [Fact]
    public async Task Unknown_key_marks_the_hub_rejected()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        var sync = Sync();
        hub.Approved = true;
        hub.RejectKeys = true;
        await sync.SetApiKeyAsync(h, Key, default);
        await sync.MarkChangedAsync(l.Id);
        await sync.ProcessAsync(default);
        Assert.Equal(LocationHubStatus.Rejected, h.Status);
        Assert.Equal(LocationHubSync.KeyRejectedError, h.LastError);
        Assert.True((await db.LocationHubLinks.SingleAsync()).Dirty);   // bleibt für später liegen
    }

    [Fact]
    public async Task Deleted_location_is_withdrawn_and_forgotten()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        hub.Approved = true;
        var sync = Sync();
        await sync.SetApiKeyAsync(h, Key, default);
        await sync.MarkChangedAsync(l.Id);
        await sync.ProcessAsync(default);
        Assert.Equal(1, hub.RecordPosts);

        db.Locations.Remove(l);
        await db.SaveChangesAsync();
        await sync.MarkWithdrawAsync(l.Id);
        await sync.ProcessAsync(default);
        Assert.Equal(l.Id.ToString(), hub.LastDeleted);
        Assert.Empty(await db.LocationHubLinks.ToListAsync());
        _ = h;
    }

    /// <summary>Antworten mit 404, die nicht heißen, dass der Hub die Location nicht (mehr) hat.</summary>
    public static TheoryData<string> UnclearNotFound => new()
    {
        "{\"error\":\"Hier läuft kein Exchange Hub\"}", "{\"error\":\"Datentyp locations gibt es nicht\"}", "{\"error\":404}",
        "{\"type\":\"https://tools.ietf.org/html/rfc9110#section-15.5.5\",\"title\":\"Not Found\",\"status\":404}",
        "[\"Nicht im Hub\"]", "<html><body>404 Not Found</body></html>", "",
    };

    private async Task<(Location Location, LocationHub Hub, LocationHubSync Sync)> PushedAsync()
    {
        var l = await SeedLocationAsync();
        var h = await AddHubAsync();
        hub.Approved = true;
        var sync = Sync();
        await sync.SetApiKeyAsync(h, Key, default);
        await sync.ProcessAsync(default);
        Assert.Equal(1, hub.RecordPosts);
        return (l, h, sync);
    }

    [Theory]
    [MemberData(nameof(UnclearNotFound))]
    public async Task Withdrawal_answered_with_404_is_retried_later(string body)
    {
        var (l, h, sync) = await PushedAsync();
        db.Locations.Remove(l);
        await db.SaveChangesAsync();
        await sync.MarkWithdrawAsync(l.Id);
        hub.NotFoundBody = body;
        await sync.ProcessAsync(default);

        var link = await db.LocationHubLinks.SingleAsync();
        Assert.True(link.Withdraw);
        Assert.Equal(1, link.Attempts);
        Assert.StartsWith("Zurückziehen: Hub antwortet 404: ", link.LastError);
        Assert.True(link.NextAttemptAt > DateTime.UtcNow.AddMinutes(1));

        // Keine Dauerschleife: bis zum nächsten Versuch fragt es den Hub nicht mehr, der Abstand wächst bis auf 6 Stunden
        var requests = hub.Requests;
        for (var i = 0; i < 5; i++) Assert.Equal(0, await sync.ProcessAsync(default));
        Assert.Equal(requests, hub.Requests);
        link.Attempts = 500;
        link.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        Assert.Equal(1, await sync.ProcessAsync(default));
        Assert.Equal(requests + 1, hub.Requests);
        Assert.InRange(link.NextAttemptAt!.Value, DateTime.UtcNow.AddHours(5.9), DateTime.UtcNow.AddHours(6.1));

        // Hub wieder da: jetzt zieht es zurück
        hub.NotFoundBody = null;
        link.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        await sync.ProcessAsync(default);
        Assert.Equal(l.Id.ToString(), hub.LastDeleted);
        Assert.Empty(await db.LocationHubLinks.ToListAsync());
        _ = h;
    }

    [Fact]
    public async Task Unknown_record_counts_as_withdrawn_and_resets_the_waiting_time()
    {
        var (l, _, sync) = await PushedAsync();
        hub.NotFoundBody = "";
        await sync.MarkWithdrawAsync(l.Id);
        await sync.ProcessAsync(default);
        var link = await db.LocationHubLinks.SingleAsync();
        Assert.NotNull(link.NextAttemptAt);

        hub.NotFoundBody = null;
        hub.DeleteOutcome = "unchanged";   // so antwortet der Hub bei einem unbekannten Datensatz
        link.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        await sync.ProcessAsync(default);
        Assert.False(link.Withdraw);
        Assert.Equal("deleted", link.HubStatus);
        Assert.Null(link.LastError);
        Assert.Null(link.NextAttemptAt);   // ein späterer Push wartet nicht
    }

    [Fact]
    public async Task Hub_with_open_withdrawals_can_be_removed()
    {
        var (l, h, sync) = await PushedAsync();
        hub.NotFoundBody = "";
        db.Locations.Remove(l);
        await db.SaveChangesAsync();
        await sync.MarkWithdrawAsync(l.Id);
        await sync.ProcessAsync(default);
        Assert.Single(await db.LocationHubLinks.ToListAsync());

        Assert.IsType<NoContentResult>(await Controller(sync).Delete(h.Id, default));
        Assert.Empty(await db.LocationHubs.ToListAsync());
        Assert.Empty(await db.LocationHubLinks.ToListAsync());
        Assert.Equal(0, await sync.ProcessAsync(default));
    }

    [Theory]
    [MemberData(nameof(UnclearNotFound))]
    public async Task Unclear_404_keeps_the_known_state_and_is_shown(string body)
    {
        var (l, h, sync) = await PushedAsync();
        var link = await db.LocationHubLinks.SingleAsync();
        var (hash, uri) = (link.PayloadHash, link.HubUri);
        hub.NotFoundBody = body;
        Assert.Null(await sync.RefreshLinkAsync(h, link, default));

        db.ChangeTracker.Clear();
        link = await db.LocationHubLinks.SingleAsync();
        Assert.Equal((hub.RecordId, 1, "active"), (link.HubRecordId, link.HubVersion, link.HubStatus));
        Assert.Equal((hash, uri), (link.PayloadHash, link.HubUri));
        Assert.NotNull(hash);
        Assert.Equal(("inHub", true), await StateAsync(sync, l.Id));

        hub.NotFoundBody = null;
        Assert.Equal(("inHub", false), await StateAsync(sync, l.Id));
    }

    [Fact]
    public async Task Clear_answer_not_in_hub_forgets_the_state()
    {
        var (l, h, sync) = await PushedAsync();
        hub.NotFoundBody = "{\"error\":\"Nicht im Hub\"}";
        Assert.Equal(("notInHub", false), await StateAsync(sync, l.Id));
        var link = await db.LocationHubLinks.SingleAsync();
        Assert.Null(link.HubRecordId);
        Assert.Null(link.PayloadHash);
        Assert.False(await sync.RefreshLinkAsync(h, link, default));
    }

    private LocationHubsController Controller(LocationHubSync sync) =>
        new(db, sync, null!, new LocationHubSignal(), new ConfigurationBuilder().Build());

    /// <summary>Stand der Location beim (einzigen) Hub, wie ihn die Seite zeigt.</summary>
    private async Task<(string State, bool Unclear)> StateAsync(LocationHubSync sync, Guid locationId)
    {
        var json = JsonSerializer.SerializeToNode(((OkObjectResult)await Controller(sync).State(locationId, default)).Value)!["hubs"]![0]!;
        return ((string)json["state"]!, (bool)json["unclear"]!);
    }

    [Fact]
    public async Task Default_hub_is_created_once()
    {
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid() });
        await db.SaveChangesAsync();
        var sync = Sync("https://larp-locations.eu/");
        await sync.EnsureDefaultHubAsync(default);
        var h = await db.LocationHubs.SingleAsync();
        Assert.Equal("https://larp-locations.eu", h.BaseUrl);
        db.LocationHubs.Remove(h);
        await db.SaveChangesAsync();
        await sync.EnsureDefaultHubAsync(default);
        Assert.Empty(await db.LocationHubs.ToListAsync());
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    /// <summary>Simulierter Exchange Hub (Ausschnitt der API, die die Instanz nutzt).</summary>
    private sealed class FakeHub : HttpMessageHandler
    {
        public bool Approved;
        public bool RejectKeys;
        public int RecordPosts, Uploads, Requests;
        public JsonObject? LastRecord;
        public string? LastAuth, LastDeleted, DeleteOutcome = "deleted";
        /// <summary>Gesetzt: Abfragen des eigenen Datensatzes und Zurückziehen antworten 404 mit diesem Inhalt.</summary>
        public string? NotFoundBody;
        public readonly Guid RecordId = Guid.NewGuid();
        public readonly List<string> FileIds = [];
        private readonly HashSet<string> knownHashes = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath.Replace("/api/exchange-hub/", "");
            LastAuth = request.Headers.Authorization?.ToString() ?? LastAuth;
            Requests++;
            if (request.Headers.Authorization == null) return Json(401, new JsonObject { ["error"] = "API-Schlüssel fehlt" });
            if (RejectKeys) return Json(401, new JsonObject { ["error"] = "ungültig" });
            if (!Approved) return Json(403, new JsonObject { ["error"] = "wartet", ["pending"] = true });
            if (path == "v1/whoami") return Json(200, new JsonObject { ["status"] = "active" });
            if (path.StartsWith("v1/files/by-hash/"))
                return knownHashes.Contains(path[17..]) ? Json(200, new JsonObject { ["fileId"] = FileIds[0] }) : Json(404, new JsonObject { ["error"] = "x" });
            if (path == "v1/files")
            {
                Uploads++;
                var bytes = await ((MultipartFormDataContent)request.Content!).First().ReadAsByteArrayAsync(ct);
                knownHashes.Add(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
                var id = Guid.NewGuid().ToString();
                FileIds.Add(id);
                return Json(200, new JsonObject { ["fileId"] = id });
            }
            if (path == "v1/datasets/locations/records" && request.Method == HttpMethod.Post)
            {
                RecordPosts++;
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                LastRecord = body["records"]![0]!["data"]!.AsObject();
                return Json(200, new JsonObject { ["results"] = new JsonArray(new JsonObject { ["outcome"] = "created", ["id"] = RecordId.ToString() }) });
            }
            if (NotFoundBody != null && path.StartsWith("v1/datasets/locations/records/"))
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(NotFoundBody) };
            if (path.StartsWith("v1/datasets/locations/records/own/"))
                return Json(200, new JsonObject { ["id"] = RecordId.ToString(), ["version"] = 1, ["status"] = "active",
                    ["uri"] = "https://hub.example/api/exchange-hub/r/locations/" + RecordId });
            if (path.StartsWith("v1/datasets/locations/records/") && request.Method == HttpMethod.Delete)
            {
                LastDeleted = path["v1/datasets/locations/records/".Length..];
                return Json(200, new JsonObject { ["outcome"] = DeleteOutcome });
            }
            return Json(404, new JsonObject { ["error"] = "unbekannt " + path });
        }

        private static HttpResponseMessage Json(int status, JsonObject body) =>
            new((HttpStatusCode)status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
