using System.Text.Json.Nodes;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using Xunit;

namespace LarpArt.Tests;

// Abbildung eines Events auf LDX (LdxEvents): nur was die Instanz hat, Namen an einer Stelle.
public class LdxEventsTests
{
    private const string Site = "https://sidequest.example";

    private static Event Wolfsjagd() => new()
    {
        Id = Guid.Parse("7d0c2a1e-1111-4222-8333-444455556666"),
        Title = " Wolfsjagd ", Slug = "wolfsjagd", Subtitle = "Kapitel II", SubtitleEn = "Chapter II",
        Description = "<p>Drei Tage <strong>im Wald</strong>.</p>",
        StartDate = new DateTime(2027, 5, 14), EndDate = new DateTime(2027, 5, 16),
        IsPublished = true, IsInvitationOnly = true, MinAge = 16,
    };

    [Fact]
    public void Event_with_whole_days()
    {
        var e = Wolfsjagd();
        var ldx = LdxEvents.ToEvent(e, Site + "/", "Sidequest e.V.");

        Assert.Equal($"{Site}/e/{e.Id}", ldx["id"]!.GetValue<string>());
        Assert.Equal("published", ldx["status"]!.GetValue<string>());
        Assert.Equal("Wolfsjagd", ldx["title"]!.GetValue<string>());
        Assert.Equal("Kapitel II", ldx["summary"]!["de"]!.GetValue<string>());
        Assert.Equal("Chapter II", ldx["summary"]!["en"]!.GetValue<string>());
        Assert.Equal("Drei Tage im Wald.", ldx["description"]!["de"]!.GetValue<string>());
        Assert.Null(ldx["description"]!["en"]);
        Assert.Equal("2027-05-14", ldx["playStart"]!.GetValue<string>());
        Assert.Equal("2027-05-16", ldx["playEnd"]!.GetValue<string>());
        Assert.Null(ldx["startPrecision"]);   // steht in LDX für „nur Monat bekannt“, in der Abstimmung weggelassen
        Assert.Equal($"{Site}/events/wolfsjagd", ldx["url"]!.GetValue<string>());
        Assert.Equal($"{Site}/events/wolfsjagd", ldx["registrationUrl"]!.GetValue<string>());
        Assert.Equal($"{Site}/admin/events/{e.Id}", ldx["correctionUrl"]!.GetValue<string>());
        Assert.True(ldx["invitationOnly"]!.GetValue<bool>());
        Assert.Equal(16, ldx["minAge"]!.GetValue<int>());
        Assert.Equal("Sidequest e.V.", ldx["orgaName"]!.GetValue<string>());
        Assert.Equal(Site, ldx["orgaWebsite"]!.GetValue<string>());
        // Was die Instanz nicht hat, bleibt weg
        Assert.Null(ldx["location"]);
        Assert.Null(ldx["updatedAt"]);
        Assert.Null(ldx["ext"]);
    }

    [Fact]
    public void Event_with_time_has_local_time_with_offset()
    {
        var e = Wolfsjagd();
        e.HasTime = true;
        e.StartDate = new DateTime(2027, 5, 14, 16, 0, 0);    // Sommerzeit
        e.EndDate = new DateTime(2027, 12, 5, 14, 30, 0);     // Winterzeit
        var ldx = LdxEvents.ToEvent(e, Site, null);

        Assert.Equal("2027-05-14T16:00:00+02:00", ldx["playStart"]!.GetValue<string>());
        Assert.Equal("2027-12-05T14:30:00+01:00", ldx["playEnd"]!.GetValue<string>());
        Assert.Null(ldx["startPrecision"]);
    }

    [Fact]
    public void Missing_values_are_left_out()
    {
        var e = new Event
        {
            Id = Guid.NewGuid(), Title = "", Slug = "ohne-alles", StartDate = new DateTime(2027, 5, 14), EndDate = new DateTime(2027, 5, 13),
            ModuleConfigJson = """{"minAge":false}""",
        };
        var ldx = LdxEvents.ToEvent(e, Site, "  ");

        Assert.Equal("ohne-alles", ldx["title"]!.GetValue<string>());
        Assert.Null(ldx["summary"]);
        Assert.Null(ldx["description"]);
        Assert.Equal("2027-05-14", ldx["playEnd"]!.GetValue<string>());   // Ende vor Beginn: eintägig
        Assert.False(ldx["invitationOnly"]!.GetValue<bool>());
        Assert.Null(ldx["minAge"]);                                        // Bereich Mindestalter abgeschaltet
        Assert.Equal("sidequest.example", ldx["orgaName"]!.GetValue<string>());
    }

    [Fact]
    public void Location_with_free_text_address_types_and_coordinates()
    {
        var e = Wolfsjagd();
        e.Location = new Location
        {
            Id = Guid.Parse("9d0c2a1e-1111-4222-8333-444455556666"), Name = "Burg Beispiel", Address = "Burgweg 1\n12345 Beispielstadt",
            Types = LocationType.Burg | LocationType.Zeltplatz, Latitude = 51.5, Longitude = 9.9,
        };
        var location = LdxEvents.ToEvent(e, Site, null)["location"]!.AsObject();

        Assert.Equal($"{Site}/l/{e.Location.Id}", location["id"]!.GetValue<string>());
        Assert.Equal("Burg Beispiel", location["name"]!.GetValue<string>());
        Assert.Equal("Burgweg 1\n12345 Beispielstadt", location["address"]!["text"]!.GetValue<string>());
        Assert.Equal(["castle", "campsite"], location["locationType"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.Equal(51.5, location["lat"]!.GetValue<double>());
        Assert.Equal(9.9, location["lng"]!.GetValue<double>());
    }

    [Fact]
    public void Location_without_address_and_coordinates_has_only_id_and_name()
    {
        var e = Wolfsjagd();
        e.Location = new Location { Id = Guid.NewGuid(), Name = "Wiese" };
        var location = LdxEvents.ToEvent(e, Site, null)["location"]!.AsObject();
        Assert.Equal(["id", "name"], location.Select(p => p.Key));
    }

    [Fact]
    public void Long_description_is_cut()
    {
        var e = Wolfsjagd();
        e.Description = string.Join(' ', Enumerable.Repeat("Wort", 400));
        var text = LdxEvents.ToEvent(e, Site, null)["description"]!["de"]!.GetValue<string>();
        Assert.True(text.Length <= LdxEvents.DescriptionMax);
        Assert.EndsWith("…", text);
    }

    // ── Plätze und Preis ─────────────────────────────────────────────────────

    private static readonly DateOnly Today = new(2027, 3, 1);

    private static (Event Event, EventParticipantCategory Player, EventParticipantCategory Npc) WithCategories()
    {
        var e = Wolfsjagd();
        var player = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = e.Id, Name = " Spieler ", Count = 2, Price = 120m, SortOrder = 1 };
        var npc = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = e.Id, Name = "NSC", Count = null, Price = 45m, SortOrder = 2 };
        e.ParticipantCategories = [npc, player];
        return (e, player, npc);
    }

    private static JsonObject Offer(Event e, Dictionary<Guid, int> occupied)
    {
        var json = new JsonObject();
        LdxEvents.AddOffer(json, e, occupied, Today);
        return json;
    }

    private static string[] States(JsonObject json) =>
        json["capacity"]!.AsArray().Select(c => $"{c!["name"]!.GetValue<string>()}={c["state"]!.GetValue<string>()}").ToArray();

    [Fact]
    public void Capacity_names_the_state_of_each_category_without_numbers()
    {
        var (e, player, _) = WithCategories();
        var json = Offer(e, new() { [player.Id] = 1 });

        Assert.Equal(["Spieler=open", "NSC=open"], States(json));   // in der Reihenfolge der Ticketarten, ohne Grenze = offen
        foreach (var c in json["capacity"]!.AsArray()) Assert.Equal(["name", "state"], c!.AsObject().Select(p => p.Key));
        Assert.Equal(45m, json["lowestPrice"]!["amount"]!.GetValue<decimal>());
        Assert.Equal("EUR", json["lowestPrice"]!["currency"]!.GetValue<string>());
    }

    [Fact]
    public void State_only_changes_at_the_limit()
    {
        var (e, player, _) = WithCategories();
        var one = Offer(e, new() { [player.Id] = 1 }).ToJsonString();
        Assert.Equal(one, Offer(e, new()).ToJsonString());                       // eine Buchung mehr oder weniger: derselbe Inhalt
        Assert.NotEqual(one, Offer(e, new() { [player.Id] = 2 }).ToJsonString()); // letzter Platz vergeben
    }

    [Fact]
    public void Full_category_is_full_or_waitlist_and_does_not_count_for_the_price()
    {
        var (e, player, npc) = WithCategories();
        npc.Count = 1;
        var occupied = new Dictionary<Guid, int> { [player.Id] = 1, [npc.Id] = 3 };

        var json = Offer(e, occupied);
        Assert.Equal(["Spieler=open", "NSC=full"], States(json));
        Assert.Equal(120m, json["lowestPrice"]!["amount"]!.GetValue<decimal>());   // die volle Ticketart zählt nicht mehr

        e.ModuleConfigJson = $"{{\"{EventModules.WaitlistWhenFullKey}\":true}}";
        json = Offer(e, occupied);
        Assert.Equal(["Spieler=open", "NSC=waitlist"], States(json));
        Assert.Equal(45m, json["lowestPrice"]!["amount"]!.GetValue<decimal>());    // auf die Warteliste kann man sich noch setzen
    }

    [Fact]
    public void Everything_full_has_no_price()
    {
        var (e, player, npc) = WithCategories();
        npc.Count = 1;
        var json = Offer(e, new() { [player.Id] = 2, [npc.Id] = 1 });
        Assert.Equal(["Spieler=full", "NSC=full"], States(json));
        Assert.Null(json["lowestPrice"]);
    }

    [Fact]
    public void Price_is_the_one_of_the_stage_running_today()
    {
        var (e, player, npc) = WithCategories();
        e.PaymentPolicy = PaymentPolicies.Stages;
        e.PriceStagesJson = LarpArt.Application.PriceStages.ToJson([
            new() { EndsOn = new DateOnly(2027, 2, 1), Prices = new() { [player.Id] = 90m, [npc.Id] = 30m } },
            new() { EndsOn = new DateOnly(2027, 4, 1), Prices = new() { [player.Id] = 100m, [npc.Id] = 40m } },
        ]);

        Assert.Equal(40m, Offer(e, new())["lowestPrice"]!["amount"]!.GetValue<decimal>());   // 1.3.: zweite Stufe
        var late = new JsonObject();
        LdxEvents.AddOffer(late, e, new Dictionary<Guid, int>(), new DateOnly(2027, 4, 2));
        Assert.Equal(45m, late["lowestPrice"]!["amount"]!.GetValue<decimal>());              // nach der letzten Stufe: Normalpreis
    }

    [Fact]
    public void Application_event_has_a_price_but_no_capacity()
    {
        var (e, player, _) = WithCategories();
        e.IsApplicationEvent = true;
        var json = Offer(e, new() { [player.Id] = 5 });
        Assert.Null(json["capacity"]);   // Bewerben geht weiter, auch wenn alle Plätze vergeben sind
        Assert.Equal(45m, json["lowestPrice"]!["amount"]!.GetValue<decimal>());
    }

    [Fact]
    public void Without_categories_or_prices_nothing_is_added()
    {
        Assert.Empty(Offer(Wolfsjagd(), new()));

        var (e, player, npc) = WithCategories();
        player.Price = null;
        npc.Price = null;
        var json = Offer(e, new());
        Assert.NotNull(json["capacity"]);
        Assert.Null(json["lowestPrice"]);
    }

    [Fact]
    public void Document_carries_format_and_version()
    {
        var doc = LdxEvents.Document([LdxEvents.ToEvent(Wolfsjagd(), Site, null)]);
        Assert.Equal("ldx", doc["format"]!.GetValue<string>());
        Assert.Equal("0.1", doc["version"]!.GetValue<string>());
        Assert.Single(doc["events"]!.AsArray());
    }

    [Fact]
    public void Tool_specific_values_go_under_ext()
    {
        var ldx = LdxEvents.ToEvent(Wolfsjagd(), Site, null);
        LdxEvents.SetExtension(ldx, "hexerCharta", new JsonObject { ["isCharta"] = true });
        LdxEvents.SetExtension(ldx, "anderes", new JsonObject { ["x"] = 1 });
        Assert.True(ldx["ext"]!["hexerCharta"]!["isCharta"]!.GetValue<bool>());
        Assert.Equal(1, ldx["ext"]!["anderes"]!["x"]!.GetValue<int>());
    }
}
