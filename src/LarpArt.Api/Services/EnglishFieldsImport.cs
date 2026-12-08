using System.Text.Json.Nodes;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Übernimmt die früheren englischen Eingabefelder (TitleEn, DescriptionEn … an Veranstaltungen, Inhaltsblöcken und Seiten)
/// in die Inhaltsübersetzungen. Seitdem wird Englisch wie jede andere Sprache nur noch unter Einstellungen → Sprachen &amp;
/// Texte → Eigene Inhalte gepflegt. Läuft bei jedem Start und findet nach dem ersten Mal nichts mehr.
/// Ein englisches Feld wird nur geleert, wenn sein Text danach in den Übersetzungen steht. Es bleibt stehen (und wird weiter
/// angezeigt), wenn der deutsche Text fehlt, derselbe deutsche Text schon anders übersetzt ist oder eine englische Seite
/// anders aufgebaut ist als die deutsche.
/// </summary>
public static class EnglishFieldsImport
{
    // Texte in den Blöcken einer Seite (siehe frontend/src/types/blocks.ts)
    public static readonly string[] BlockTextProperties = ["heading", "content", "text", "title", "caption", "alt", "label"];
    static readonly string[] BlockLists = ["images", "links"];

    public sealed record Result(int Moved, int Kept);

    public static async Task<Result> RunAsync(AppDbContext db, CancellationToken ct = default)
    {
        var known = (await db.ContentTranslations.Where(c => c.Language == Languages.English).ToListAsync(ct))
            .ToDictionary(c => c.SourceHash, c => c.Value);
        int moved = 0, kept = 0;

        // true: Der englische Text steht (jetzt) in den Übersetzungen, das Feld kann geleert werden
        bool Take(string? german, string? english)
        {
            if (string.IsNullOrWhiteSpace(english)) return false;
            if (string.IsNullOrWhiteSpace(german) || german.Length > ContentTranslation.MaxLength || english.Length > ContentTranslation.MaxLength)
            {
                kept++;
                return false;
            }
            var hash = ContentTranslation.HashOf(german);
            if (known.TryGetValue(hash, out var existing))
            {
                if (existing == english) { moved++; return true; }
                kept++;
                return false;
            }
            db.ContentTranslations.Add(new ContentTranslation
            {
                Language = Languages.English, SourceHash = hash, Source = TextCatalog.ContentKey(german), Value = english, UpdatedAt = DateTime.UtcNow,
            });
            known[hash] = english;
            moved++;
            return true;
        }

        var events = await db.Events.Where(e => e.TitleEn != null || e.SubtitleEn != null || e.DescriptionEn != null
            || e.LocationNotesEn != null || e.TargetAudienceEn != null || e.AccommodationEn != null || e.CateringEn != null
            || e.TavernEn != null || e.NoteEn != null || e.RegistrationInfoEn != null).ToListAsync(ct);
        foreach (var e in events)
        {
            if (Take(e.Title, e.TitleEn)) e.TitleEn = null;
            if (Take(e.Subtitle, e.SubtitleEn)) e.SubtitleEn = null;
            if (Take(e.Description, e.DescriptionEn)) e.DescriptionEn = null;
            if (Take(e.LocationNotes, e.LocationNotesEn)) e.LocationNotesEn = null;
            if (Take(e.TargetAudience, e.TargetAudienceEn)) e.TargetAudienceEn = null;
            if (Take(e.Accommodation, e.AccommodationEn)) e.AccommodationEn = null;
            if (Take(e.Catering, e.CateringEn)) e.CateringEn = null;
            if (Take(e.Tavern, e.TavernEn)) e.TavernEn = null;
            if (Take(e.Note, e.NoteEn)) e.NoteEn = null;
            if (Take(e.RegistrationInfo, e.RegistrationInfoEn)) e.RegistrationInfoEn = null;
        }

        foreach (var c in await db.EventContents.Where(c => c.TitleEn != null || c.BodyEn != null).ToListAsync(ct))
        {
            if (Take(c.Title, c.TitleEn)) c.TitleEn = null;
            if (Take(c.Body, c.BodyEn)) c.BodyEn = null;
        }

        foreach (var p in await db.Pages.Where(p => p.TitleEn != null || p.ContentEn != null).ToListAsync(ct))
        {
            if (Take(p.Title, p.TitleEn)) p.TitleEn = null;
            if (string.IsNullOrWhiteSpace(p.ContentEn)) continue;
            // Seiteninhalt: Blöcke. Gleich aufgebaute Fassungen Text für Text übernehmen, sonst bleibt die englische Fassung.
            var pairs = PairBlocks(p.Content, p.ContentEn);
            if (pairs == null) { kept++; continue; }
            var all = true;
            foreach (var (german, english) in pairs)
                if (german != english && !Take(german, english)) all = false;
            if (all) p.ContentEn = null;
        }

        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return new Result(moved, kept);
    }

    /// <summary>Textpaare zweier gleich aufgebauter Blocklisten; null, wenn der Aufbau abweicht oder es keine Blocklisten sind.</summary>
    public static List<(string German, string English)>? PairBlocks(string? german, string? english)
    {
        if (ParseArray(german) is not { } de || ParseArray(english) is not { } en || de.Count != en.Count) return null;
        // Alles außer den Texten (Bilder, Verweise, Breiten …) muss gleich sein, sonst ginge beim Übernehmen etwas verloren
        if (Skeleton(de) != Skeleton(en)) return null;
        var pairs = new List<(string, string)>();
        for (var i = 0; i < de.Count; i++)
            if (!Pair(de[i], en[i], pairs, checkType: true)) return null;
        return pairs;
    }

    static bool Pair(JsonNode? german, JsonNode? english, List<(string, string)> pairs, bool checkType)
    {
        if (german is not JsonObject de || english is not JsonObject en) return false;
        if (checkType && Text(de, "type") != Text(en, "type")) return false;
        foreach (var property in BlockTextProperties)
        {
            var (g, e) = (Text(de, property), Text(en, property));
            if (string.IsNullOrWhiteSpace(e)) continue;
            if (string.IsNullOrWhiteSpace(g)) return false;
            pairs.Add((g, e));
        }
        foreach (var list in BlockLists)
        {
            var (g, e) = (de[list] as JsonArray, en[list] as JsonArray);
            if (e == null || e.Count == 0) continue;
            if (g == null || g.Count != e.Count) return false;
            for (var i = 0; i < g.Count; i++)
                if (!Pair(g[i], e[i], pairs, checkType: false)) return false;
        }
        return true;
    }

    static string Skeleton(JsonNode node)
    {
        var copy = node.DeepClone();
        Strip(copy);
        return copy.ToJsonString();

        static void Strip(JsonNode? n)
        {
            if (n is JsonArray array) foreach (var item in array) Strip(item);
            if (n is not JsonObject o) return;
            o.Remove("id");
            foreach (var property in BlockTextProperties) o.Remove(property);
            foreach (var child in o.ToList()) Strip(child.Value);
        }
    }

    static string? Text(JsonObject node, string property) =>
        node[property] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    static JsonArray? ParseArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json) as JsonArray; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
