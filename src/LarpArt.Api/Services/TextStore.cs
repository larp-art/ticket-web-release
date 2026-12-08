using System.Text.Json;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>Eigene und abgeschaltete Sprachen der Instanz (SiteSettings.LanguagesJson).</summary>
public sealed record LanguageSettings(List<LanguageSettings.ExtraLanguage>? Extra, List<string>? Disabled)
{
    public sealed record ExtraLanguage(string Code, string Name);

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static LanguageSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(null, null);
        try { return JsonSerializer.Deserialize<LanguageSettings>(json, Json) ?? new(null, null); }
        catch (JsonException) { return new(null, null); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>
/// Bringt Sprachen, angepasste Texte und Inhaltsübersetzungen aus der Datenbank in den Speicher (Languages, TextCatalog),
/// damit L.T ohne Datenbankzugriff auskommt. Läuft beim Start und nach jeder Änderung in den Einstellungen.
/// </summary>
public static class TextStore
{
    public static async Task ReloadAsync(AppDbContext db, CancellationToken ct = default)
    {
        var settings = await db.SiteSettings.AsNoTracking()
            .Select(s => new { s.DefaultLanguage, s.LanguagesJson }).FirstOrDefaultAsync(ct);
        var languages = LanguageSettings.Parse(settings?.LanguagesJson);
        Languages.Configure(settings?.DefaultLanguage,
            (languages.Extra ?? []).Select(e => (e.Code, e.Name)), languages.Disabled ?? []);

        var overrides = await db.TextOverrides.AsNoTracking()
            .Where(o => o.Area == TextOverride.AreaServer)
            .Select(o => new { o.Language, o.Key, o.Value }).ToListAsync(ct);
        TextCatalog.SetOverrides(overrides.Select(o => (o.Language, o.Key, o.Value)));

        var content = await db.ContentTranslations.AsNoTracking()
            .Select(c => new { c.Language, c.Source, c.Value }).ToListAsync(ct);
        TextCatalog.SetContent(content.Select(c => (c.Language, c.Source, c.Value)));
    }
}

/// <summary>
/// Sprache der Anfrage für L.T: Kopfzeile X-Language (setzt die Oberfläche auf die gewählte Sprache), sonst ?lang= (für
/// Links, die der Browser direkt öffnet: Kalender, Feed, Downloads). Bewusst nicht Accept-Language: Die Oberfläche richtet
/// sich auch nicht nach der Browsersprache, und Server und Oberfläche sollen dieselbe Sprache sprechen.
/// </summary>
public sealed class RequestLanguageMiddleware(RequestDelegate next)
{
    public const string Header = "X-Language", Query = "lang";

    public async Task InvokeAsync(HttpContext context)
    {
        var requested = context.Request.Headers[Header].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(requested)) requested = context.Request.Query[Query].FirstOrDefault();
        using (L.Use(requested))
        {
            context.Response.Headers.ContentLanguage = L.Language;
            await next(context);
        }
    }
}
