using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Sprachen und Texte der Instanz. Öffentlich: welche Sprachen es gibt, die angepassten Texte der Oberfläche und die
/// Übersetzungen selbst gepflegter Inhalte. Für Admins (Einstellungen → Sprachen &amp; Texte): Texte anpassen, Sprachen
/// anlegen, Sprachdateien aus- und einlesen.
/// </summary>
[ApiController]
[Route("api/texts")]
public class TextsController(AppDbContext db) : ControllerBase
{
    public const int MaxContentSourcesPerRequest = 400;

    // ── Öffentlich ──

    [HttpGet("languages")]
    public IActionResult GetLanguages() => Ok(LanguagesDto());

    static object LanguagesDto() => new
    {
        @default = Languages.Default,
        languages = Languages.Active.Select(l => new { code = l.Code, name = l.Name, builtIn = l.BuiltIn, fallbacks = l.Fallbacks }),
    };

    /// <summary>Angepasste Texte der Oberfläche in einer Sprache, Schlüssel → Text. Die Oberfläche legt sie über ihre mitgelieferten.</summary>
    [HttpGet("ui/{language}")]
    public async Task<IActionResult> GetUiTexts(string language, CancellationToken ct)
    {
        if (!Languages.IsActive(language)) return Ok(new Dictionary<string, string>());
        var texts = await db.TextOverrides.AsNoTracking()
            .Where(o => o.Area == TextOverride.AreaUi && o.Language == language)
            .ToDictionaryAsync(o => o.Key, o => o.Value, ct);
        return Ok(texts);
    }

    /// <summary>
    /// Übersetzungen selbst gepflegter Inhalte: Die Oberfläche schickt die Texte, die sie gerade zeigt, und bekommt die
    /// vorhandenen Übersetzungen. Bewusst kein Abruf der ganzen Liste: So erfährt niemand Texte, die er nicht schon kennt
    /// (z. B. Ticketarten einer geheimen Veranstaltung).
    /// </summary>
    [HttpPost("content/{language}")]
    public IActionResult TranslateContent(string language, [FromBody] ContentLookupRequest request)
    {
        var result = new Dictionary<string, string>();
        if (!Languages.IsActive(language) || request.Sources == null) return Ok(result);
        foreach (var source in request.Sources.Take(MaxContentSourcesPerRequest))
        {
            if (string.IsNullOrWhiteSpace(source) || result.ContainsKey(source)) continue;
            var translated = TextCatalog.Content(language, source);
            if (!ReferenceEquals(translated, source) && translated != source) result[source] = translated;
        }
        return Ok(result);
    }

    public record ContentLookupRequest(List<string>? Sources);

    // ── Einstellungen → Sprachen & Texte ──

    [Authorize(Roles = "Admin")]
    [HttpGet("admin/languages")]
    public async Task<IActionResult> GetLanguageSettings(CancellationToken ct)
    {
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var stored = LanguageSettings.Parse(settings?.LanguagesJson);
        var disabled = (stored.Disabled ?? []).ToHashSet();
        var all = Languages.BuiltIn.Select(l => new { code = l.Code, name = l.Name, builtIn = true, enabled = !disabled.Contains(l.Code) || l.Code == Languages.Default })
            .Concat((stored.Extra ?? []).Select(e => new { code = e.Code, name = e.Name, builtIn = false, enabled = !disabled.Contains(e.Code) || e.Code == Languages.Default }));
        return Ok(new { @default = Languages.Default, languages = all });
    }

    public record LanguageEntry(string Code, string? Name, bool Enabled);
    public record LanguageSettingsRequest(string Default, List<LanguageEntry> Languages);

    [Authorize(Roles = "Admin")]
    [HttpPut("admin/languages")]
    public async Task<IActionResult> SaveLanguageSettings([FromBody] LanguageSettingsRequest request, CancellationToken ct)
    {
        var entries = (request.Languages ?? []).Select(l => l with { Code = (l.Code ?? "").Trim().ToLowerInvariant() }).ToList();
        if (entries.FirstOrDefault(l => !Languages.IsValidCode(l.Code)) is { } invalid)
            return BadRequest(new { error = L.T("texts.invalidLanguageCode", ("code", invalid.Code)) });
        if (entries.GroupBy(l => l.Code).Any(g => g.Count() > 1))
            return BadRequest(new { error = L.T("texts.duplicateLanguage") });

        var builtIn = Languages.BuiltIn.Select(l => l.Code).ToHashSet();
        var def = (request.Default ?? "").Trim().ToLowerInvariant();
        if (!builtIn.Contains(def) && entries.All(l => l.Code != def))
            return BadRequest(new { error = L.T("texts.unknownDefaultLanguage") });

        var extra = entries.Where(l => !builtIn.Contains(l.Code))
            .Select(l => new LanguageSettings.ExtraLanguage(l.Code, string.IsNullOrWhiteSpace(l.Name) ? l.Code : l.Name.Trim())).ToList();
        if (extra.FirstOrDefault(e => e.Name.Length > 60) is not null)
            return BadRequest(new { error = L.T("texts.languageNameTooLong") });
        var disabled = entries.Where(l => !l.Enabled && l.Code != def).Select(l => l.Code).ToList();

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null) db.SiteSettings.Add(settings = new SiteSettings());
        settings.DefaultLanguage = def;
        settings.LanguagesJson = new LanguageSettings(extra, disabled).ToJson();
        await db.SaveChangesAsync(ct);
        await TextStore.ReloadAsync(db, ct);
        return Ok(LanguagesDto());
    }

    /// <summary>Alle mitgelieferten Texte des Servers je mitgelieferter Sprache, dazu sämtliche Anpassungen (Oberfläche und Server).</summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("admin/catalog")]
    public async Task<IActionResult> GetCatalog(CancellationToken ct)
    {
        var builtIn = Languages.BuiltIn.ToDictionary(l => l.Code, l => TextCatalog.BuiltIn(l.Code));
        var overrides = await db.TextOverrides.AsNoTracking()
            .OrderBy(o => o.Key)
            .Select(o => new { area = o.Area, language = o.Language, key = o.Key, value = o.Value, updatedAt = o.UpdatedAt })
            .ToListAsync(ct);
        return Ok(new { server = builtIn, overrides });
    }

    public record TextChange(string Area, string Language, string Key, string? Value);

    /// <summary>Einen Text anpassen. Leerer Wert = Anpassung entfernen, es gilt wieder der mitgelieferte Text.</summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("admin/texts")]
    public async Task<IActionResult> SaveTexts([FromBody] List<TextChange> changes, CancellationToken ct)
    {
        if (changes == null || changes.Count == 0) return NoContent();
        foreach (var change in changes)
            if (Validate(change) is { } error) return BadRequest(new { error });

        foreach (var group in changes.GroupBy(c => (c.Area, c.Language)))
        {
            var keys = group.Select(c => c.Key).Distinct().ToList();
            var existing = await db.TextOverrides
                .Where(o => o.Area == group.Key.Area && o.Language == group.Key.Language && keys.Contains(o.Key))
                .ToDictionaryAsync(o => o.Key, ct);
            // Mehrfach genannter Schlüssel: der letzte Eintrag gilt
            foreach (var change in group.GroupBy(c => c.Key).Select(g => g.Last()))
            {
                existing.TryGetValue(change.Key, out var row);
                if (string.IsNullOrEmpty(change.Value))
                {
                    if (row != null) db.TextOverrides.Remove(row);
                    continue;
                }
                if (row == null)
                    db.TextOverrides.Add(row = new TextOverride { Area = change.Area, Language = change.Language, Key = change.Key });
                row.Value = change.Value;
                row.UpdatedAt = DateTime.UtcNow;
            }
        }
        await db.SaveChangesAsync(ct);
        await TextStore.ReloadAsync(db, ct);
        return NoContent();
    }

    static string? Validate(TextChange change)
    {
        if (!TextOverride.IsValidArea(change.Area)) return L.T("texts.invalidArea");
        if (!Languages.IsActive(change.Language) && !IsConfigured(change.Language)) return L.T("texts.unknownLanguage", ("code", change.Language));
        if (string.IsNullOrWhiteSpace(change.Key) || change.Key.Length > TextOverride.MaxKeyLength) return L.T("texts.invalidKey");
        if (change.Area == TextOverride.AreaServer && !TextCatalog.BuiltIn(Languages.German).ContainsKey(change.Key))
            return L.T("texts.unknownKey", ("key", change.Key));
        if (change.Value is { Length: > TextOverride.MaxValueLength }) return L.T("texts.valueTooLong", ("key", change.Key));
        return null;
    }

    // Abgeschaltete Sprachen dürfen weiter gepflegt werden (erst übersetzen, dann einschalten)
    static bool IsConfigured(string? code) => Languages.BuiltIn.Any(l => l.Code == code);

    /// <summary>Alle Anpassungen einer Sprache in einem Bereich entfernen.</summary>
    [Authorize(Roles = "Admin")]
    [HttpDelete("admin/texts/{area}/{language}")]
    public async Task<IActionResult> ResetTexts(string area, string language, CancellationToken ct)
    {
        if (!TextOverride.IsValidArea(area)) return BadRequest(new { error = L.T("texts.invalidArea") });
        db.TextOverrides.RemoveRange(await db.TextOverrides.Where(o => o.Area == area && o.Language == language).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        await TextStore.ReloadAsync(db, ct);
        return NoContent();
    }

    // ── Selbst gepflegte Inhalte ──

    /// <summary>Alle übersetzbaren Inhalte der Instanz mit Fundstelle, dazu die vorhandenen Übersetzungen (auch verwaiste).</summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("admin/content")]
    public async Task<IActionResult> GetContent(CancellationToken ct)
    {
        var sources = await ContentSources.CollectAsync(db, ct);
        var translations = await db.ContentTranslations.AsNoTracking()
            .Select(c => new { language = c.Language, source = c.Source, value = c.Value, updatedAt = c.UpdatedAt })
            .ToListAsync(ct);
        return Ok(new
        {
            sources = sources.Select(s => new { source = s.Source, origins = s.Origins, html = s.Html }),
            translations,
        });
    }

    /// <summary>
    /// Alle vorhandenen Übersetzungen, für die Übersetzung direkt am Feld (Veranstaltung bearbeiten, Einstellungen). Wie das
    /// Speichern für alle, die Veranstaltungen bearbeiten dürfen: Sie pflegen die Texte, also auch deren Übersetzung.
    /// </summary>
    [Authorize(Policy = "EditEvents")]
    [HttpGet("admin/content/translations")]
    public async Task<IActionResult> GetContentTranslations(CancellationToken ct) =>
        Ok(await db.ContentTranslations.AsNoTracking()
            .Select(c => new { language = c.Language, source = c.Source, value = c.Value }).ToListAsync(ct));

    public record ContentChange(string Language, string Source, string? Value);

    /// <summary>Übersetzung eines Inhalts speichern. Leerer Wert = Übersetzung entfernen.</summary>
    [Authorize(Policy = "EditEvents")]
    [HttpPut("admin/content")]
    public async Task<IActionResult> SaveContent([FromBody] List<ContentChange> changes, CancellationToken ct)
    {
        if (changes == null || changes.Count == 0) return NoContent();
        foreach (var change in changes)
        {
            if (!Languages.IsActive(change.Language) && !IsConfigured(change.Language))
                return BadRequest(new { error = L.T("texts.unknownLanguage", ("code", change.Language)) });
            if (string.IsNullOrWhiteSpace(change.Source) || change.Source.Length > ContentTranslation.MaxLength
                || change.Value is { Length: > ContentTranslation.MaxLength })
                return BadRequest(new { error = L.T("texts.contentTooLong") });
        }

        foreach (var change in changes.GroupBy(c => (c.Language, Hash: ContentTranslation.HashOf(c.Source))).Select(g => g.Last()))
        {
            var hash = ContentTranslation.HashOf(change.Source);
            var row = await db.ContentTranslations.FirstOrDefaultAsync(c => c.Language == change.Language && c.SourceHash == hash, ct);
            if (string.IsNullOrWhiteSpace(change.Value))
            {
                if (row != null) db.ContentTranslations.Remove(row);
                continue;
            }
            if (row == null)
                db.ContentTranslations.Add(row = new ContentTranslation { Language = change.Language, SourceHash = hash });
            row.Source = TextCatalog.ContentKey(change.Source);
            row.Value = change.Value;
            row.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        await TextStore.ReloadAsync(db, ct);
        return NoContent();
    }
}
