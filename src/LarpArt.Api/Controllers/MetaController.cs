using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Kopf der index.html für Linkvorschauen (Titel, Beschreibung, Bild als Open-Graph-Tags), siehe <see cref="PageMetaHtml"/>.
/// Der nginx des Frontend-Containers ruft das bei jedem Laden der Oberfläche als SSI-Unteranfrage auf und reicht die
/// aufgerufene Adresse im Header X-Original-URI weiter (frontend/nginx.conf). Ohne [Authorize] und nur mit dem, was ohnehin
/// öffentlich ist: veröffentlichte Seiten, Veranstaltungen und Galerien. Alles andere (Entwürfe, Adminseiten, unbekannte
/// Adressen) bekommt nur den Namen der Webseite — die Vorschau verrät also nicht, ob es eine Seite gibt.
/// </summary>
[ApiController]
[Route("api/meta")]
public class MetaController(AppDbContext db, IR2StorageService r2, IConfiguration config, SiteIdentity? siteIdentity = null) : ControllerBase
{
    public const string DefaultSiteName = "Larp Art";
    const int MaxPathLength = 512;

    /// <param name="path">Adresse der Seite; ohne Angabe aus dem Header X-Original-URI (nginx).</param>
    [HttpGet("head")]
    public async Task<ContentResult> Head([FromQuery] string? path, CancellationToken ct)
    {
        path ??= Request.Headers["X-Original-URI"].ToString();
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        // Name wie in den Bestätigungsmails (SiteIdentity; Larp-Art-Light nimmt ersatzweise den Namen der Orga)
        var siteName = await (siteIdentity ?? new SiteIdentity(db)).NameAsync(ct) ?? DefaultSiteName;
        var meta = await ResolveAsync(path, settings, siteName, ct);
        Response.Headers.CacheControl = "no-store";
        return Content(PageMetaHtml.Render(meta), "text/html; charset=utf-8");
    }

    async Task<PageMeta> ResolveAsync(string? rawPath, SiteSettings? settings, string siteName, CancellationToken ct)
    {
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var english = settings?.DefaultLanguage == Languages.English;
        var segments = Segments(rawPath);
        var url = siteUrl + (segments.Count == 0 ? "/" : "/" + string.Join('/', segments.Select(Uri.EscapeDataString)));
        PageMeta Site(string? title = null, string? description = null, string? image = null) =>
            new(siteName, title, description, PageMetaHtml.Absolute(image, siteUrl), url);

        // Einbettung (/embed/events/…) zeigt dieselben Inhalte wie die normale Seite
        if (segments.Count > 1 && segments[0] == "embed") segments = segments.Skip(1).ToList();

        switch (segments)
        {
            case []:
            {
                var home = await db.Pages.AsNoTracking().FirstOrDefaultAsync(p => p.PageClass == PageClass.Home && p.IsPublished, ct);
                return home == null ? Site()
                    : Site(null, PageMetaHtml.TextFromBlocks(Pick(english, home.ContentEn, home.Content)),
                        home.HeroImageUrl ?? PageMetaHtml.FirstImageFromBlocks(home.Content));
            }
            case ["events"]:
                return Site(english ? "Events" : "Veranstaltungen");
            case ["events", var slug, ..]:
            {
                var ev = await db.Events.AsNoTracking().Where(e => e.Slug == slug && e.IsPublished)
                    .Select(e => new { e.Title, e.TitleEn, e.Subtitle, e.SubtitleEn, e.Description, e.DescriptionEn, e.HeroImageUrl })
                    .FirstOrDefaultAsync(ct);
                if (ev == null) return Site();
                var description = PageMetaHtml.TextFromHtml(Pick(english, ev.SubtitleEn, ev.Subtitle))
                    ?? PageMetaHtml.TextFromHtml(Pick(english, ev.DescriptionEn, ev.Description));
                return Site(Pick(english, ev.TitleEn, ev.Title), description, ev.HeroImageUrl);
            }
            case ["galerien"]:
                return Site(english ? "Galleries" : "Galerien");
            case ["galerien", var slug]:
            {
                var g = await db.Galleries.AsNoTracking().Where(x => x.Slug == slug && x.IsPublished)
                    .Select(x => new { x.Title, x.Description, x.CoverImageKey, Hidden = x.PasswordHash != null || x.PrivateImages })
                    .FirstOrDefaultAsync(ct);
                if (g == null) return Site();
                // Galerie mit Passwort oder geschützten Bildern: kein Vorschaubild (es wäre öffentlich bzw. ein Link, der abläuft)
                return Site(g.Title, PageMetaHtml.TextFromHtml(g.Description),
                    g.CoverImageKey != null && !g.Hidden ? r2.GetPublicUrl(g.CoverImageKey) : null);
            }
            case ["downloads"]:
                return Site("Downloads");
            case [var slug]:
            {
                var page = await db.Pages.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug && p.IsPublished, ct);
                if (page == null) return Site();
                return Site(Pick(english, page.TitleEn, page.Title),
                    PageMetaHtml.TextFromBlocks(Pick(english, page.ContentEn, page.Content)),
                    page.HeroImageUrl ?? PageMetaHtml.FirstImageFromBlocks(page.Content));
            }
            default:
                return Site();
        }
    }

    static string? Pick(bool english, string? en, string? de) => english && !string.IsNullOrWhiteSpace(en) ? en : de;

    /// <summary>Pfadteile der aufgerufenen Adresse ohne Abfrage und Anker, entschlüsselt; leer bei kaputter oder zu langer Angabe.</summary>
    public static List<string> Segments(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.Length > MaxPathLength) return [];
        var path = rawPath.Split('?', '#')[0];
        try { path = Uri.UnescapeDataString(path); }
        catch (UriFormatException) { return []; }
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }
}
