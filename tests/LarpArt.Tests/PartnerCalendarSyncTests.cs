using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

// Partner-Kalender (Hexer-Charta): Auswahl der Events, Form der Termine, Senden nur bei Änderung, Ablehnung, Abschalten.
public class PartnerCalendarSyncTests : IDisposable
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly EphemeralDataProtectionProvider protection = new();
    private readonly FakePartner partner = new();
    private const string Key = "hck_abcdefghijklmnopqrstuvwxyz012345";

    public void Dispose() => db.Dispose();

    private PartnerCalendarSync Sync(bool? ldx = null) => new(db, new Factory(partner), protection,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:SiteUrl"] = "https://sidequest.example",
            ["PartnerCalendars:Ldx"] = ldx?.ToString(),
        }).Build(), NullLogger<PartnerCalendarSync>.Instance);

    private async Task<Event> AddEventAsync(string title, int inDays, bool partner = true, bool published = true, bool secret = false,
        bool charta = false, string? description = null)
    {
        var start = DateTime.UtcNow.Date.AddDays(inDays);
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = title, Slug = title.ToLowerInvariant().Replace(' ', '-'), Subtitle = "Kapitel II",
            Description = description ?? "<p>Drei Tage <strong>im Wald</strong>.</p>",
            StartDate = start, EndDate = start.AddDays(2), IsPublished = published, IsSecret = secret,
            InPartnerCalendars = partner, PartnerCalendarCharta = charta,
        };
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        return ev;
    }

    private async Task<PartnerCalendar> AddTargetAsync(bool withKey = true)
    {
        var t = new PartnerCalendar { Id = Guid.NewGuid(), Name = "Hexer-Charta", BaseUrl = "https://charta.example" };
        db.PartnerCalendars.Add(t);
        await db.SaveChangesAsync();
        if (withKey) await Sync().SetApiKeyAsync(t, Key, default);
        return t;
    }

    [Fact]
    public async Task Only_published_public_flagged_and_recent_events_are_sent()
    {
        var ok = await AddEventAsync("Wolfsjagd", 30, charta: true);
        await AddEventAsync("Ohne Haken", 30, partner: false);
        await AddEventAsync("Entwurf", 30, published: false);
        await AddEventAsync("Geheim", 30, secret: true);
        await AddEventAsync("Lange vorbei", -200);

        var items = await Sync().BuildItemsAsync(default);

        var item = Assert.Single(items);
        Assert.Equal(ok.Id.ToString(), item.ExternalId);
        Assert.Equal("Wolfsjagd", item.Title);
        Assert.Equal("Kapitel II", item.Subtitle);
        Assert.Equal("Drei Tage im Wald.", item.ShortDescription);
        Assert.Equal("https://sidequest.example/events/wolfsjagd", item.RegistrationUrl);
        Assert.Equal(ok.StartDate.ToString("yyyy-MM-dd"), item.StartDate);
        Assert.Equal(ok.EndDate.ToString("yyyy-MM-dd"), item.EndDate);
        Assert.True(item.IsCharta);
    }

    [Fact]
    public void Long_descriptions_are_cut_to_the_partner_limit()
    {
        var ev = new Event { Id = Guid.NewGuid(), Title = new string('T', 200), Slug = "x", Description = string.Join(' ', Enumerable.Repeat("Wort", 400)),
            StartDate = new DateTime(2027, 5, 14), EndDate = new DateTime(2027, 5, 13) };
        var item = PartnerCalendarSync.ToItem(ev, "https://s.example");
        Assert.True(item.ShortDescription!.Length <= PartnerCalendarSync.DescriptionMax);
        Assert.True(item.Title.Length <= PartnerCalendarSync.TitleMax);
        Assert.Equal("2027-05-14", item.EndDate);   // Ende vor Beginn: eintägig
    }

    [Fact]
    public async Task Sends_full_list_with_key_and_only_again_after_a_change()
    {
        var ev = await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();

        Assert.Equal(1, await Sync().ProcessAsync(default));
        Assert.Equal(1, partner.Posts);
        Assert.Equal(Key, partner.LastKey);
        Assert.Equal("/api/hexer-charta/calendar/push", partner.LastPath);
        Assert.True(partner.LastBody!["replaceAll"]!.GetValue<bool>());
        var sent = Assert.Single(partner.LastBody["events"]!.AsArray());
        Assert.Equal(ev.Id.ToString(), sent!["externalId"]!.GetValue<string>());
        Assert.Equal(PartnerCalendarStatus.Active, target.Status);
        Assert.Equal(1, target.LastCount);

        // Unverändert: nichts senden
        Assert.Equal(0, await Sync().ProcessAsync(default));
        Assert.Equal(1, partner.Posts);

        // Haken weg: leere Liste, der Partner entfernt den Termin
        ev.InPartnerCalendars = false;
        await db.SaveChangesAsync();
        Assert.Equal(1, await Sync().ProcessAsync(default));
        Assert.Empty(partner.LastBody!["events"]!.AsArray());
    }

    // ── LDX neben den bisherigen Feldern ─────────────────────────────────────

    [Fact]
    public async Task Push_carries_the_ldx_document_next_to_the_previous_fields()
    {
        var location = new Location { Id = Guid.NewGuid(), Name = "Burg Beispiel", Address = "Burgweg 1, 12345 Beispielstadt", Latitude = 51.5, Longitude = 9.9 };
        db.Locations.Add(location);
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), SiteName = "Sidequest e.V." });
        var ev = await AddEventAsync("Wolfsjagd", 30, charta: true);
        ev.LocationId = location.Id;
        await db.SaveChangesAsync();
        await AddTargetAsync();

        await Sync().ProcessAsync(default);

        var body = partner.LastBody!;
        Assert.Equal(["replaceAll", "events", "ldx"], body.Select(p => p.Key));
        var ldx = body["ldx"]!.AsObject();
        Assert.Equal("ldx", ldx["format"]!.GetValue<string>());
        Assert.Equal("0.1", ldx["version"]!.GetValue<string>());
        var e = Assert.Single(ldx["events"]!.AsArray())!;
        Assert.Equal($"https://sidequest.example/e/{ev.Id}", e["id"]!.GetValue<string>());
        Assert.Equal("Wolfsjagd", e["title"]!.GetValue<string>());
        Assert.Equal("Kapitel II", e["summary"]!["de"]!.GetValue<string>());
        Assert.Equal("Drei Tage im Wald.", e["description"]!["de"]!.GetValue<string>());
        Assert.Equal(ev.StartDate.ToString("yyyy-MM-dd"), e["playStart"]!.GetValue<string>());
        Assert.Equal("https://sidequest.example/events/wolfsjagd", e["url"]!.GetValue<string>());
        Assert.Equal("Sidequest e.V.", e["orgaName"]!.GetValue<string>());
        Assert.Equal("Burg Beispiel", e["location"]!["name"]!.GetValue<string>());
        Assert.Equal("Burgweg 1, 12345 Beispielstadt", e["location"]!["address"]!["text"]!.GetValue<string>());
        Assert.Equal(51.5, e["location"]!["lat"]!.GetValue<double>());
        // Angaben nur für die Hexer-Charta: Kennung wie in den bisherigen Feldern und das Merkmal Charta-Termin
        Assert.Equal(ev.Id.ToString(), e["ext"]!["hexerCharta"]!["externalId"]!.GetValue<string>());
        Assert.True(e["ext"]!["hexerCharta"]!["isCharta"]!.GetValue<bool>());
        // Die bisherigen Felder stehen unverändert daneben
        var old = Assert.Single(body["events"]!.AsArray())!.AsObject();
        Assert.Equal(["externalId", "title", "subtitle", "shortDescription", "registrationUrl", "startDate", "endDate", "isCharta"], old.Select(p => p.Key));
    }

    [Fact]
    public async Task Ldx_part_names_places_and_price_counted_like_the_event_page()
    {
        var ev = await AddEventAsync("Wolfsjagd", 30);
        var player = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Count = 2, Price = 120m, SortOrder = 1 };
        var npc = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "NSC", Count = 1, Price = 45m, SortOrder = 2 };
        db.EventParticipantCategories.AddRange(player, npc);
        Registration Reg(Guid category, string status, bool deleted = false) => new()
        {
            Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = category, Status = status, IsDeleted = deleted,
            FirstName = "A", LastName = "B", Email = "a@example.org",
        };
        // Spieler: eine zählt, storniert/Warteliste/gelöscht zählen nicht. NSC: der eine Platz ist vergeben.
        db.Registrations.AddRange(Reg(player.Id, "Confirmed"), Reg(player.Id, "Cancelled"), Reg(player.Id, "Waitlisted"),
            Reg(player.Id, "Confirmed", deleted: true), Reg(npc.Id, "Pending"));
        await db.SaveChangesAsync();

        var ldx = Assert.Single(await Sync().BuildItemsAsync(default)).Ldx!;

        Assert.Equal(["Spieler=open", "NSC=full"],
            ldx["capacity"]!.AsArray().Select(c => $"{c!["name"]!.GetValue<string>()}={c["state"]!.GetValue<string>()}"));
        Assert.Equal(120m, ldx["lowestPrice"]!["amount"]!.GetValue<decimal>());
        // Die bisherigen Felder kennen beides nicht
        Assert.DoesNotContain("capacity", PartnerCalendarSync.Body([Assert.Single(await Sync().BuildItemsAsync(default))], withLdx: false));
    }

    [Fact]
    public async Task A_booking_below_the_limit_does_not_trigger_a_push()
    {
        var ev = await AddEventAsync("Wolfsjagd", 30);
        var player = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Count = 2, Price = 120m };
        db.EventParticipantCategories.Add(player);
        await db.SaveChangesAsync();
        await AddTargetAsync();
        Registration Reg() => new()
        {
            Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = player.Id, Status = "Confirmed",
            FirstName = "A", LastName = "B", Email = "a@example.org",
        };

        Assert.Equal(1, await Sync().ProcessAsync(default));
        db.Registrations.Add(Reg());
        await db.SaveChangesAsync();
        Assert.Equal(0, await Sync().ProcessAsync(default));   // noch ein Platz frei: derselbe Inhalt
        db.Registrations.Add(Reg());
        await db.SaveChangesAsync();
        Assert.Equal(1, await Sync().ProcessAsync(default));   // letzter Platz vergeben: Zustand wechselt
        Assert.Equal("full", partner.LastBody!["ldx"]!["events"]![0]!["capacity"]![0]!["state"]!.GetValue<string>());
    }

    // Termin und Aufruf, wie die Hexer-Charta 1.2.0 bis 1.4.2 sie liest (Controllers/ChartaCalendarController.cs dort)
    private record ChartaPushItem(string? ExternalId, string? Title, string? Subtitle, string? ShortDescription, string? RegistrationUrl,
        string? StartDate, string? EndDate, bool IsCharta);
    private record ChartaPushRequest(List<ChartaPushItem>? Events, bool ReplaceAll = false);

    [Fact]
    public async Task Older_charta_reads_the_push_as_before_and_skips_the_ldx_part()
    {
        var ev = await AddEventAsync("Wolfsjagd", 30, charta: true);
        var items = await Sync().BuildItemsAsync(default);
        var body = PartnerCalendarSync.Body(items);
        Assert.Contains("\"ldx\":", body);

        // Modellbindung von ASP.NET Core: Web-Vorgaben, unbekannte Felder werden überlesen
        var read = JsonSerializer.Deserialize<ChartaPushRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.True(read.ReplaceAll);
        var item = Assert.Single(read.Events!);
        Assert.Equal(new ChartaPushItem(ev.Id.ToString(), "Wolfsjagd", "Kapitel II", "Drei Tage im Wald.",
            "https://sidequest.example/events/wolfsjagd", ev.StartDate.ToString("yyyy-MM-dd"), ev.EndDate.ToString("yyyy-MM-dd"), true), item);
        // Derselbe Aufruf ohne LDX-Teil ist für sie gleichbedeutend
        var without = JsonSerializer.Deserialize<ChartaPushRequest>(PartnerCalendarSync.Body(items, withLdx: false), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(read.Events, without.Events);
    }

    [Fact]
    public async Task Previous_fields_are_byte_identical_with_and_without_ldx()
    {
        await AddEventAsync("Wolfsjagd", 30);
        await AddEventAsync("Nebelnacht", 60, charta: true, description: "<p>Ä &amp; Ö</p>");
        var items = await Sync().BuildItemsAsync(default);

        var with = PartnerCalendarSync.Body(items);
        var without = PartnerCalendarSync.Body(items, withLdx: false);

        Assert.DoesNotContain("\"ldx\"", without);
        Assert.StartsWith(without[..^1] + ",\"ldx\":{", with);
    }

    [Fact]
    public async Task Ldx_part_can_be_switched_off()
    {
        await AddEventAsync("Wolfsjagd", 30);
        await AddTargetAsync();

        await Sync(ldx: false).ProcessAsync(default);

        Assert.Equal(["replaceAll", "events"], partner.LastBody!.Select(p => p.Key));
        Assert.Single(partner.LastBody!["events"]!.AsArray());
    }

    [Fact]
    public void Too_large_push_goes_out_without_the_ldx_part()
    {
        var items = Enumerable.Range(0, PartnerCalendarSync.MaxItems).Select(i => PartnerCalendarSync.ToItem(new Event
        {
            Id = Guid.NewGuid(), Title = new string('T', 150), Slug = $"event-{i}", Subtitle = new string('U', 150),
            Description = string.Join(' ', Enumerable.Repeat("Beschreibung", 60)), DescriptionEn = string.Join(' ', Enumerable.Repeat("description", 60)),
            StartDate = new DateTime(2027, 5, 14), EndDate = new DateTime(2027, 5, 16),
        }, "https://sidequest.example")).ToList();

        var (body, hasLdx) = PartnerCalendarSync.BuildBody(items, withLdx: true);

        Assert.False(hasLdx);
        Assert.Equal(PartnerCalendarSync.Body(items, withLdx: false), body);
        Assert.True(Encoding.UTF8.GetByteCount(body) <= PartnerCalendarSync.MaxBodyBytes);
        // Dieselben Termine in üblicher Zahl passen mit LDX
        Assert.True(PartnerCalendarSync.BuildBody(items.Take(100).ToList(), withLdx: true).HasLdx);
    }

    [Fact]
    public async Task Disabled_target_gets_an_empty_ldx_document_too()
    {
        await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();
        await Sync().ProcessAsync(default);

        target.Enabled = false;
        await db.SaveChangesAsync();
        await Sync().ProcessAsync(default);

        Assert.Empty(partner.LastBody!["events"]!.AsArray());
        Assert.Equal("ldx", partner.LastBody["ldx"]!["format"]!.GetValue<string>());
        Assert.Empty(partner.LastBody["ldx"]!["events"]!.AsArray());
    }

    [Fact]
    public async Task Change_of_the_location_is_sent()
    {
        var location = new Location { Id = Guid.NewGuid(), Name = "Burg Beispiel" };
        db.Locations.Add(location);
        var ev = await AddEventAsync("Wolfsjagd", 30);
        ev.LocationId = location.Id;
        await db.SaveChangesAsync();
        await AddTargetAsync();
        Assert.Equal(1, await Sync().ProcessAsync(default));
        Assert.Equal(0, await Sync().ProcessAsync(default));

        location.Address = "Burgweg 1";
        await db.SaveChangesAsync();

        Assert.Equal(1, await Sync().ProcessAsync(default));
        Assert.Equal("Burgweg 1", partner.LastBody!["ldx"]!["events"]![0]!["location"]!["address"]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unchanged_list_is_sent_again_after_an_hour()
    {
        await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();
        await Sync().ProcessAsync(default);
        target.LastPushAt = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();

        Assert.Equal(1, await Sync().ProcessAsync(default));
        Assert.Equal(2, partner.Posts);
    }

    [Fact]
    public async Task Without_key_nothing_is_sent()
    {
        await AddEventAsync("Wolfsjagd", 30);
        await AddTargetAsync(withKey: false);
        Assert.Equal(0, await Sync().ProcessAsync(default));
        Assert.Equal(0, partner.Posts);
    }

    [Fact]
    public async Task Rejected_key_is_reported_and_retried_later()
    {
        await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();
        partner.Reject = true;

        await Sync().ProcessAsync(default);
        Assert.Equal(PartnerCalendarStatus.Rejected, target.Status);
        Assert.Equal("Schlüssel fehlt, ist falsch oder die Domain ist abgeschaltet.", target.LastError);
        Assert.NotNull(target.NextAttemptAt);

        // Vor dem nächsten Versuch nichts senden, „Jetzt abgleichen“ sendet trotzdem
        Assert.Equal(0, await Sync().ProcessAsync(default));
        partner.Reject = false;
        await Sync().SyncNowAsync(target, default);
        Assert.Equal(PartnerCalendarStatus.Active, target.Status);
        Assert.Null(target.LastError);
        Assert.Null(target.NextAttemptAt);
    }

    [Fact]
    public async Task Item_errors_of_the_partner_are_kept()
    {
        var ev = await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();
        partner.ItemError = (ev.Id.ToString(), "Der Link zur Anmeldung muss auf sidequest.example liegen.");

        await Sync().ProcessAsync(default);

        Assert.Equal(PartnerCalendarStatus.Active, target.Status);
        Assert.Contains("muss auf sidequest.example liegen", target.ItemErrorsJson);
    }

    [Fact]
    public async Task Disabled_target_gets_an_empty_list_once()
    {
        await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();
        await Sync().ProcessAsync(default);

        target.Enabled = false;
        await db.SaveChangesAsync();
        Assert.Equal(1, await Sync().ProcessAsync(default));
        Assert.Empty(partner.LastBody!["events"]!.AsArray());
        Assert.Equal(0, await Sync().ProcessAsync(default));
        Assert.Equal(2, partner.Posts);
    }

    [Fact]
    public async Task Disabled_target_that_never_sent_stays_quiet()
    {
        await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();
        target.Enabled = false;
        await db.SaveChangesAsync();
        Assert.Equal(0, await Sync().ProcessAsync(default));
        Assert.Equal(0, partner.Posts);
    }

    [Fact]
    public async Task Unreachable_partner_is_an_error_with_backoff()
    {
        await AddEventAsync("Wolfsjagd", 30);
        var target = await AddTargetAsync();
        partner.Throw = true;

        await Sync().ProcessAsync(default);

        Assert.Equal(PartnerCalendarStatus.Error, target.Status);
        Assert.Equal(1, target.Attempts);
        Assert.True(target.NextAttemptAt > DateTime.UtcNow);
    }

    [Fact]
    public async Task Key_is_stored_encrypted()
    {
        var target = await AddTargetAsync();
        Assert.DoesNotContain(Key, target.ApiKeyProtected);
        Assert.Equal(Key, Sync().ApiKeyOf(target));
        Assert.Equal("hck_abcd…", Sync().KeyHint(target));
    }

    [Theory]
    [InlineData("https://hexer-charta.de", "https://hexer-charta.de", null)]
    [InlineData("https://hexer-charta.de/", "https://hexer-charta.de", null)]
    [InlineData("http://hexer-charta.de", null, "https")]
    [InlineData("https://hexer-charta.de/kalender", null, "ohne Pfad")]
    [InlineData("hexer-charta.de", null, "ohne Pfad")]
    public void Address_must_be_https_without_path(string raw, string? url, string? errorPart)
    {
        var (parsed, error) = PartnerCalendarSync.ParseAddress(raw, allowHttp: false);
        Assert.Equal(url, parsed);
        if (errorPart == null) Assert.Null(error);
        else Assert.Contains(errorPart, error);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("kurz", false)]
    [InlineData("hck_mit leerzeichen 1234567890", false)]
    [InlineData(Key, true)]
    public void Key_format(string? key, bool ok) => Assert.Equal(ok, PartnerCalendarSync.CheckKeyFormat(key) == null);

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    /// <summary>Simulierter Kalender der Hexer-Charta (Push-Endpunkt).</summary>
    private sealed class FakePartner : HttpMessageHandler
    {
        public int Posts;
        public bool Reject, Throw;
        public string? LastKey, LastPath;
        public JsonObject? LastBody;
        public (string Id, string Error)? ItemError;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Throw) throw new HttpRequestException("weg");
            Posts++;
            LastPath = request.RequestUri!.AbsolutePath;
            LastKey = request.Headers.TryGetValues("X-Charta-Key", out var keys) ? keys.First() : null;
            LastBody = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct)) as JsonObject;
            if (Reject) return Json(401, new JsonObject { ["error"] = "Schlüssel fehlt, ist falsch oder die Domain ist abgeschaltet." });
            var errors = new JsonArray();
            if (ItemError is { } e) errors.Add(new JsonObject { ["externalId"] = e.Id, ["error"] = e.Error });
            return Json(200, new JsonObject { ["created"] = LastBody!["events"]!.AsArray().Count, ["updated"] = 0, ["removed"] = 0, ["errors"] = errors });
        }

        private static HttpResponseMessage Json(int status, JsonNode body) =>
            new((HttpStatusCode)status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
