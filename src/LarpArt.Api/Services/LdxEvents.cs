using System.Globalization;
using System.Text.Json.Nodes;
using LarpArt.Application;
using LarpArt.Domain.Entities;

namespace LarpArt.Api.Services;

/// <summary>
/// Abbildung eines Events auf das gemeinsame Event-Modell LDX (Abstimmung vom 17.11.2026 mit Almanach und Larpbook).
/// Die einzige Stelle, an der LDX-Namen vorkommen: Das Datenmodell der Instanz bleibt davon unabhängig, erst die Ausgabe bildet ab.
///
/// Stand der Namen: Der Text von LDX 0.1 lag beim Schreiben nicht vor. Belegt durch die Abstimmungsseite (Stand 14.12.2026)
/// sind <c>summary</c>, <c>playStart</c>, <c>playEnd</c>, <c>correctionUrl</c>, <c>invitationOnly</c>, <c>address.text</c>,
/// <c>Location.locationType</c> und IDs als https-Adresse. Aus dem Almanach-Stand vom 02.11.2026 stammen <c>status</c>,
/// <c>title</c>, <c>description</c>, <c>url</c>, <c>registrationUrl</c>, <c>minAge</c>, <c>orgaName</c>, <c>orgaWebsite</c>,
/// <c>lat</c>, <c>lng</c>. Eigene Annahmen sind unten markiert. Liegt der Text vor, wird nur diese Klasse angepasst (und die
/// Tabelle in docs/partner-calendar.md).
///
/// <c>startPrecision</c> wird nicht geliefert: Das Feld steht in LDX für „nur Monat bekannt“ und wurde in der Abstimmung
/// weggelassen. Ob ein Termin eine Uhrzeit hat, zeigt die Form von <c>playStart</c> (Datum oder Datum mit Uhrzeit).
/// Am Event heißt <c>format</c> in LDX die Art der Veranstaltung; die Formatkennung unten steht nur am Dokument.
///
/// Geliefert wird nur, was die Instanz hat. Es fehlen u.a. <c>updatedAt</c> (Events haben keinen Änderungszeitpunkt), Art der
/// Veranstaltung, Genres, Sicherheit, Barrierefreiheit und Bild. Plätze und Preis hängt <see cref="AddOffer"/> an.
/// </summary>
public static partial class LdxEvents
{
    /// <summary>Kennung des Formats im Dokument (Annahme): Daran erkennt ein Empfänger, was ankommt.</summary>
    public const string Format = "ldx";
    public const string Version = "0.1";
    public const string Generator = "larp-art-web";

    public const string StatusPublished = "published";
    /// <summary>Zustand der Plätze einer Ticketart, ohne Zahlen (Feld aus der Abstimmung, Werte: Annahme wie im Almanach-Stand).</summary>
    public const string CapacityOpen = "open", CapacityWaitlist = "waitlist", CapacityFull = "full";
    public const string Currency = "EUR";
    /// <summary>Beschreibung als Text, gekürzt wie im bisherigen Partner-Kalender (eine Freigabe für den vollen Text gibt es nicht).</summary>
    public const int DescriptionMax = 600;

    // Start-/EndDate enthalten die im Admin eingegebene Ortszeit, nur als UTC etikettiert (siehe IcsCalendarWriter)
    private static readonly TimeZoneInfo Berlin = FindBerlin();

    private static TimeZoneInfo FindBerlin()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }

    /// <summary>Dauerhafte Kennung des Events: https-Adresse der Instanz mit der GUID (der Slug lässt sich im Editor ändern).</summary>
    public static string EventId(string siteUrl, Guid eventId) => $"{siteUrl.TrimEnd('/')}/e/{eventId}";

    /// <summary>Das Dokument um die Events: Formatkennung mit Version, dann die Liste.</summary>
    public static JsonObject Document(IEnumerable<JsonObject> events) => new()
    {
        ["format"] = Format,
        ["version"] = Version,
        ["generator"] = Generator,
        ["events"] = new JsonArray(events.Select(e => (JsonNode?)e).ToArray()),
    };

    /// <summary>Ein Event im LDX-Format. <paramref name="e"/> mit geladener Location, sonst fehlt der Ort.</summary>
    public static JsonObject ToEvent(Event e, string siteUrl, string? siteName)
    {
        siteUrl = siteUrl.TrimEnd('/');
        var eventUrl = $"{siteUrl}/events/{Uri.EscapeDataString(e.Slug)}";
        var start = e.StartDate;
        var end = e.EndDate < start ? start : e.EndDate;

        var json = new JsonObject
        {
            ["id"] = EventId(siteUrl, e.Id),
            ["status"] = StatusPublished,
            ["title"] = string.IsNullOrWhiteSpace(e.Title) ? e.Slug : e.Title.Trim(),
        };
        // Kurzbeschreibung = Untertitel, je Sprache nur die vorhandenen
        if (Localized(e.Subtitle?.Trim(), e.SubtitleEn?.Trim()) is { } summary) json["summary"] = summary;
        if (Localized(Excerpt(e.Description), Excerpt(e.DescriptionEn)) is { } description) json["description"] = description;
        json["playStart"] = FormatLocal(start, e.HasTime);
        json["playEnd"] = FormatLocal(end, e.HasTime);
        json["url"] = eventUrl;
        json["registrationUrl"] = eventUrl;
        json["correctionUrl"] = $"{siteUrl}/admin/events/{e.Id}";
        json["invitationOnly"] = e.IsInvitationOnly;
        if (EventModules.EffectiveMinAge(e) is > 0 and var minAge) json["minAge"] = minAge;
        json["orgaName"] = string.IsNullOrWhiteSpace(siteName) ? HostOf(siteUrl) : siteName.Trim();
        json["orgaWebsite"] = siteUrl;
        if (e.Location is { } location) json["location"] = ToLocation(location, siteUrl);
        return json;
    }

    /// <summary>
    /// Plätze je Ticketart (<c>capacity[].state</c>, nie Zahlen) und günstigster Preis (<c>lowestPrice</c>, Form aus dem
    /// Almanach-Stand). <paramref name="e"/> mit geladenen Ticketarten; <paramref name="occupied"/> = belegte Plätze je Ticketart
    /// (<see cref="ApplicationEvents.OccupiesPlace(bool)"/>). Beides steht auch öffentlich auf Eventseite und Anmeldeformular.
    ///
    /// Der Zustand wechselt nur an der Grenze (letzter Platz vergeben oder wieder frei), nicht bei jeder Buchung: Nur dann
    /// ändert sich der Inhalt und damit der Push. Der Preis ist der heute gültige (Preisstufen) der Ticketarten, die nicht
    /// voll sind; sind alle voll oder hat keine einen Preis, fehlt er.
    /// </summary>
    public static void AddOffer(JsonObject json, Event e, IReadOnlyDictionary<Guid, int> occupied, DateOnly today)
    {
        var categories = e.ParticipantCategories.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToList();
        if (categories.Count == 0) return;

        // Bewerbungsveranstaltung: Bewerben geht weiter, auch wenn alle Plätze vergeben sind — kein Zustand, der das träfe
        var waitlist = EventModules.WaitlistWhenFull(e.ModuleConfigJson);
        string StateOf(EventParticipantCategory c) =>
            e.IsApplicationEvent || c.Count is not int limit || occupied.GetValueOrDefault(c.Id) < limit ? CapacityOpen
            : waitlist ? CapacityWaitlist : CapacityFull;

        if (!e.IsApplicationEvent)
        {
            var capacity = new JsonArray();
            foreach (var c in categories)
            {
                var entry = new JsonObject();
                if (!string.IsNullOrWhiteSpace(c.Name)) entry["name"] = c.Name.Trim();
                entry["state"] = StateOf(c);
                capacity.Add(entry);
            }
            json["capacity"] = capacity;
        }

        var stages = PriceStages.For(e);
        var stage = PriceStages.StageOn(stages, today);
        var prices = categories.Where(c => StateOf(c) != CapacityFull)
            .Select(c => stages.Count == 0 ? c.Price : PriceStages.PriceIn(stage, c))
            .Where(p => p is >= 0).Select(p => p!.Value).ToList();
        if (prices.Count > 0)
            json["lowestPrice"] = new JsonObject { ["amount"] = decimal.Round(prices.Min(), 2), ["currency"] = Currency };
    }

    /// <summary>Ort des Events (Annahme: als eigenes Objekt am Event, mit der Adresse als Freitext und den Koordinaten).</summary>
    public static JsonObject ToLocation(Location l, string siteUrl)
    {
        var json = new JsonObject
        {
            ["id"] = LocationHubSync.LdxId(siteUrl, l.Id),
            ["name"] = l.Name.Trim(),
        };
        var types = LocationHubSync.LocationTypeKeys(l.Types);
        if (types.Count > 0) json["locationType"] = new JsonArray(types.Select(t => (JsonNode?)t).ToArray());
        if (!string.IsNullOrWhiteSpace(l.Address)) json["address"] = new JsonObject { ["text"] = l.Address.Trim() };
        if (LocationGeo.Of(l) is { } geo)
        {
            json["lat"] = geo.Lat;
            json["lng"] = geo.Lng;
        }
        return json;
    }

    /// <summary>
    /// Tooleigene Angaben außerhalb des Kerns (Annahme: unter <c>ext.&lt;werkzeug&gt;</c>, wie <c>ext.hub.areas</c> bei den Locations).
    /// </summary>
    public static void SetExtension(JsonObject ldxEvent, string tool, JsonObject values)
    {
        if (ldxEvent["ext"] is not JsonObject ext) ldxEvent["ext"] = ext = new JsonObject();
        ext[tool] = values;
    }

    /// <summary>Ganzer Tag als Datum, mit Uhrzeit als Ortszeit mit Abstand zu UTC (ISO 8601).</summary>
    public static string FormatLocal(DateTime local, bool hasTime)
    {
        if (!hasTime) return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, Berlin.GetUtcOffset(unspecified)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    /// <summary>Beschreibung (Rich-Text) als reiner Text, auf <paramref name="max"/> Zeichen gekürzt; null, wenn leer.</summary>
    public static string? Excerpt(string? html, int max = DescriptionMax)
    {
        // PlainText hängt beim Kürzen " …" an
        var text = SpaceBeforePunctuation().Replace(RssFeedWriter.PlainText(html, max - 2), "$1");
        return text.Length == 0 ? null : text;
    }

    // Aus "<strong>Wald</strong>." wird beim Entfernen der Tags "Wald ." – das Leerzeichen vor Satzzeichen fällt weg
    [System.Text.RegularExpressions.GeneratedRegex(@"\s+([.,;:!?])")]
    private static partial System.Text.RegularExpressions.Regex SpaceBeforePunctuation();

    private static JsonObject? Localized(string? de, string? en)
    {
        var result = new JsonObject();
        if (!string.IsNullOrEmpty(de)) result["de"] = de;
        if (!string.IsNullOrEmpty(en)) result["en"] = en;
        return result.Count > 0 ? result : null;
    }

    private static string HostOf(string siteUrl) => Uri.TryCreate(siteUrl, UriKind.Absolute, out var u) ? u.Host : siteUrl;
}
