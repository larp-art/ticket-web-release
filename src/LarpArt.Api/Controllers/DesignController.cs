using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

// Settings -> Design: Schriftarten, Farbschema und Schriftgrößen für das öffentliche Theme.
// Wird als ein JSON-Blob in SiteSettings.DesignSettingsJson gespeichert (gleiches Muster wie
// SocialLinksJson/PaymentRequestTemplateJson) statt einzelner Spalten, weil das Frontend die
// Werte ohnehin nur als Ganzes lädt/speichert und nie einzeln abfragt.
//
// Wichtig: die Farb-Slots entsprechen 1:1 den CSS-Variablen aus frontend/src/index.css
// (--color-bg, --color-red, ...). "Primär-/Sekundärfarbe" im Admin-UI sind bewusst nur
// UI-Label — die zugrundeliegenden Variablen heißen weiterhin --color-red/--color-gold, weil
// dutzende Tailwind-Klassen (bg-red, text-red, ...) im ganzen Frontend bereits darauf
// aufbauen; ein Umbenennen der CSS-Variablen selbst wäre ein sehr viel größerer Refactor.
[ApiController]
[Route("api/design")]
public class DesignController(AppDbContext db, IConfiguration config, IWebHostEnvironment env) : ControllerBase
{
    // Eigene hochgeladene Schriftarten landen NICHT in der Mediathek (deren Liste zeigt nur
    // Dateien direkt im Uploads-Wurzelverzeichnis, nicht rekursiv) — eigenes Unterverzeichnis,
    // vom bestehenden /uploads-StaticFiles-Mapping in Program.cs automatisch mitbedient.
    static readonly HashSet<string> AllowedFontExtensions = [".woff2", ".woff", ".ttf", ".otf"];

    string FontsDir => Path.Combine(
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads"), "fonts");

    [Authorize(Roles = "Admin")]
    [HttpPost("fonts")]
    [RequestSizeLimit(5_000_000)]
    public async Task<IActionResult> UploadFont(IFormFile file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
            return BadRequest(L.T("admin.settings.noFile"));

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedFontExtensions.Contains(ext))
            return BadRequest(L.T("admin.settings.fileTypeNotAllowedList", ("extension", ext), ("allowed", string.Join(", ", AllowedFontExtensions))));

        Directory.CreateDirectory(FontsDir);
        var fileName = $"{Guid.NewGuid()}{ext}";
        var path = Path.Combine(FontsDir, fileName);

        await using (var stream = System.IO.File.Create(path))
            await file.CopyToAsync(stream, ct);

        return Ok(new { fileName, url = $"/uploads/fonts/{fileName}" });
    }

    // Nur zum Aufräumen beim Entfernen eines Custom-Fonts aus dem Design-Modul (siehe
    // DesignAdminPage.tsx) — kein direkter Bezug zu Mediathek-Löschrechten, daher eigener
    // Endpunkt statt MediaController mitzubenutzen.
    [Authorize(Roles = "Admin")]
    [HttpDelete("fonts/{fileName}")]
    public IActionResult DeleteFont(string fileName)
    {
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            return BadRequest();

        var path = Path.Combine(FontsDir, fileName);
        if (!System.IO.File.Exists(path)) return NotFound();

        System.IO.File.Delete(path);
        return NoContent();
    }

    // Bewusst ohne [Authorize]: die öffentliche Seite selbst braucht diese Werte, um das
    // Theme zu rendern (siehe frontend/src/design/useDesignSettings.ts). Farben/Schriftarten
    // sind nicht sensibel.
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(settings?.DesignSettingsJson))
            return Ok(new DesignSettings());

        try
        {
            var parsed = JsonSerializer.Deserialize<DesignSettings>(settings.DesignSettingsJson);
            return Ok(parsed ?? new DesignSettings());
        }
        catch (JsonException)
        {
            // Korrupte Daten — sicherheitshalber Defaults ausliefern statt 500.
            return Ok(new DesignSettings());
        }
    }

    private const int NavbarLogoMinPx = 20;
    private const int NavbarLogoMaxPx = 160;

    [Authorize(Roles = "Admin")]
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] DesignSettings request, CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }

        if (request.NavbarLogoHeightPx is int h)
            request = request with { NavbarLogoHeightPx = Math.Clamp(h, NavbarLogoMinPx, NavbarLogoMaxPx) };
        if (request.NavbarLayout is not ("standard" or "stage"))
            request = request with { NavbarLayout = null };
        request = request with { NavOrder = CleanNavOrder(request.NavOrder) };
        if (request.NavFontSizePx is int f)
            request = request with { NavFontSizePx = Math.Clamp(f, NavFontMinPx, NavFontMaxPx) };
        settings.DesignSettingsJson = JsonSerializer.Serialize(request);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    public const int NavFontMinPx = 10, NavFontMaxPx = 28;

    private static readonly System.Text.RegularExpressions.Regex NavKey =
        new(@"^[a-z]{1,20}(:[A-Za-z0-9._-]{1,100}){0,2}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Reihenfolge des Hauptmenüs: nur Schlüssel der Form „page:&lt;id&gt;“, „addon:&lt;addon&gt;:&lt;id&gt;“, „admin“, „orga“,
    /// „account“, „logout“, „lang“ und „logo“ (Stelle des Logos bei „Bühne“), ohne Doppelte, höchstens 100; leer = Standardreihenfolge (null).</summary>
    internal static List<string>? CleanNavOrder(List<string>? order)
    {
        var clean = (order ?? []).Where(k => k != null && NavKey.IsMatch(k)).Distinct(StringComparer.Ordinal).Take(100).ToList();
        return clean.Count == 0 ? null : clean;
    }
}

// Alle Felder nullable: null = eingebauten Code-Default aus index.css verwenden. Hex-Werte
// werden bewusst nicht serverseitig validiert (nur clientseitig per <input type="color">
// bzw. Regex) — ein ungültiger Wert führt höchstens zu falscher CSS, kein Sicherheitsrisiko.
public record DesignSettings(
    string? FontHeading = null,
    string? FontBody = null,
    // null = eingebaute Standardliste aus fonts.ts verwenden; einmal im Design-Modul geändert
    // (auch auf eine leere Liste) wird die komplette Liste hier gespeichert statt nur der
    // Abweichung — einfacher als Default+Delta zu tracken, bei überschaubarer Listengröße.
    List<CustomFont>? HeadingFonts = null,
    List<CustomFont>? BodyFonts = null,
    string? ColorBg = null,
    string? ColorSurface = null,
    string? ColorSurface2 = null,
    string? ColorBorder = null,
    string? ColorContent = null,
    string? ColorHeading = null,
    string? ColorMuted = null,
    string? ColorNavBg = null,
    string? ColorNavText = null,
    string? ColorNavBorder = null,
    string? ColorNavAccent = null,
    string? ColorPrimary = null,
    string? ColorSecondary = null,
    int? BaseFontSizePx = null,
    int? HeadingH1SizePx = null,
    int? HeadingH2SizePx = null,
    int? HeadingH3SizePx = null,
    int? HeadingH4SizePx = null,
    // Höhe des Logos in der Titelleiste in px (null = wie bisher höchstens 36 px); die Leiste wächst mit.
    int? NavbarLogoHeightPx = null,
    // Titelleiste: "stage" = Bühnen-Design (Logo groß und mittig, schrumpft beim Scrollen nach links), null/"standard" = Logo links
    string? NavbarLayout = null,
    // Reihenfolge des Hauptmenüs (Design → Titelleiste): Schlüssel der Einträge, siehe frontend/src/utils/navOrder.ts. Seiten behalten
    // untereinander ihre Reihenfolge aus der Seitenverwaltung, die Liste legt fest, wo Seiten und wo die übrigen Einträge stehen.
    List<string>? NavOrder = null,
    // Schriftgröße der Menüeinträge in der Titelleiste in px (10–28), null = 14 px (wie bisher)
    int? NavFontSizePx = null
);

// UploadedFileName gesetzt = eigene hochgeladene Datei (in uploads/fonts/, siehe
// DesignController.UploadFont) statt eines Google-Font-Namens — Weights ist dafür bedeutungslos
// (die Datei liefert genau einen Schnitt, siehe fontFaceCssFor in fonts.ts).
public record CustomFont(string Family, List<int>? Weights = null, string? UploadedFileName = null);
