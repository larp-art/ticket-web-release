using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

// Rechtliches an einem Ort: welche CMS-Seite Impressum, Datenschutzerklärung und (optional) Teilnahmebedingungen ist, eine
// Meldestelle für Sicherheitslücken und für Admins ein Status je Seite plus die eingeschalteten Funktionen (für die
// Datenschutz-Bausteine im Frontend). Die Seiten selbst bleiben normale CMS-Seiten; hier werden sie nur zugeordnet.
[ApiController]
[Route("api/settings/legal")]
public class LegalController(AppDbContext db) : ControllerBase
{
    public const string ImprintSlug = "impressum";
    public const string PrivacySlug = "datenschutz";
    public const int MaxSecurityContactLength = 300;
    // Weniger sichtbarer Text gilt als Platzhalter (eine echte Datenschutzerklärung ist deutlich länger)
    public const int MinTextLength = 200;

    // Öffentlich: Footer, Cookie-Banner, /impressum, /datenschutz und /rechtliches. Nur veröffentlichte Seiten.
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var pages = await db.Pages.AsNoTracking().Where(p => p.IsPublished)
            .Select(p => new LegalPageRef(p.Id, p.Slug, p.Title, p.TitleEn)).ToListAsync(ct);
        return Ok(new LegalPublic(
            Resolve(pages, settings?.ImprintPageId, ImprintSlug),
            Resolve(pages, settings?.PrivacyPageId, PrivacySlug),
            Resolve(pages, settings?.TermsPageId, null),
            settings?.SecurityContact));
    }

    // Zugeordnete Seite, sonst (ohne Zuordnung oder wenn sie fehlt/unveröffentlicht ist) die Seite mit dem üblichen Slug
    public static LegalPageRef? Resolve(IReadOnlyCollection<LegalPageRef> pages, Guid? assignedId, string? fallbackSlug) =>
        (assignedId is { } id ? pages.FirstOrDefault(p => p.Id == id) : null)
        ?? (fallbackSlug == null ? null : pages.FirstOrDefault(p => p.Slug == fallbackSlug));

    [Authorize(Roles = "Admin")]
    [HttpGet("admin")]
    public async Task<IActionResult> GetAdmin(CancellationToken ct)
    {
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var pages = await db.Pages.AsNoTracking().OrderBy(p => p.Title).ToListAsync(ct);

        LegalEntryStatus Entry(Guid? assignedId, string? fallbackSlug)
        {
            var page = (assignedId is { } id ? pages.FirstOrDefault(p => p.Id == id) : null)
                ?? (fallbackSlug == null ? null : pages.FirstOrDefault(p => p.Slug == fallbackSlug));
            return new LegalEntryStatus(page?.Id, page?.Slug, page?.Title, assignedId != null && page?.Id == assignedId, StatusOf(page));
        }

        var features = new LegalFeatures(
            Tickets: await db.Events.AnyAsync(ct),
            BankTransfer: await db.PaymentRecipients.AnyAsync(ct),
            PayPal: await db.PayPalRecipients.AnyAsync(ct) || await db.Events.AnyAsync(e => e.AllowPayPal, ct),
            Analytics: !string.IsNullOrWhiteSpace(settings?.GoogleAnalyticsId),
            Blacklist: await db.BlacklistEntries.AnyAsync(ct),
            CheckIn: await db.CheckInDevices.AnyAsync(ct),
            LocationHub: await db.LocationHubs.AnyAsync(h => h.Enabled, ct),
            HealthData: settings?.HealthConsentEnabled ?? false);

        return Ok(new
        {
            settings?.ImprintPageId,
            settings?.PrivacyPageId,
            settings?.TermsPageId,
            settings?.SecurityContact,
            // Einwilligung für Gesundheitsdaten im Anmeldeformular und ihr Wortlaut in der Sprache der Oberfläche (siehe HealthConsent)
            HealthConsentEnabled = settings?.HealthConsentEnabled ?? false,
            HealthConsentText = HealthConsent.Text(),
            Imprint = Entry(settings?.ImprintPageId, ImprintSlug),
            Privacy = Entry(settings?.PrivacyPageId, PrivacySlug),
            Terms = Entry(settings?.TermsPageId, null),
            Pages = pages.Select(p => new { p.Id, p.Slug, p.Title, p.IsPublished }),
            Features = features,
        });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] LegalSettingsRequest request, CancellationToken ct)
    {
        foreach (var id in new[] { request.ImprintPageId, request.PrivacyPageId, request.TermsPageId })
            if (id is { } pageId && !await db.Pages.AnyAsync(p => p.Id == pageId, ct))
                return BadRequest(new { error = L.T("admin.legal.pageGone") });

        if (SecurityContactProblem(request.SecurityContact) is { } problem)
            return BadRequest(new { error = problem });

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }
        settings.ImprintPageId = request.ImprintPageId;
        settings.PrivacyPageId = request.PrivacyPageId;
        settings.TermsPageId = request.TermsPageId;
        settings.SecurityContact = string.IsNullOrWhiteSpace(request.SecurityContact) ? null : request.SecurityContact.Trim();
        // Fehlt die Angabe (ältere Oberfläche), bleibt die Einstellung, wie sie ist
        if (request.HealthConsentEnabled is { } healthConsent) settings.HealthConsentEnabled = healthConsent;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // E-Mail-Adresse oder https-Adresse, nicht zu lang; leer = keine Meldestelle
    public static string? SecurityContactProblem(string? contact)
    {
        if (string.IsNullOrWhiteSpace(contact)) return null;
        var value = contact.Trim();
        if (value.Length > MaxSecurityContactLength) return L.T("admin.legal.securityContactTooLong", ("max", MaxSecurityContactLength));
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") return null;
        if (!value.Contains(' ') && MailAddress.TryCreate(value, out var mail) && mail.Address == value && value.Contains('.')) return null;
        return L.T("admin.legal.securityContactInvalid");
    }

    // missing: keine Seite; unpublished: Seite nicht veröffentlicht; placeholder: (fast) leer oder mit Platzhaltern wie
    // "[Kontakt der Orga]" aus den Textbausteinen; ok sonst
    public static string StatusOf(Page? page)
    {
        if (page == null) return LegalStatus.Missing;
        if (!page.IsPublished) return LegalStatus.Unpublished;
        var text = VisibleText(page.Content);
        if (text.Length < MinTextLength || PlaceholderPattern.IsMatch(text)) return LegalStatus.Placeholder;
        return LegalStatus.Ok;
    }

    static readonly Regex PlaceholderPattern = new(@"\[[\p{L}][^\]\n]{1,60}\]|Lorem ipsum|Platzhalter", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    // Technische Felder der Inhaltsblöcke, die keinen sichtbaren Text enthalten
    static readonly HashSet<string> NonTextKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "type", "id", "width", "align", "size", "url", "src", "href", "style", "variant", "shadow", "aspect", "ratio",
        "color", "background", "icon", "slug", "target", "layout", "position", "clickAction", "linkUrl", "imageUrl",
    };

    // Sichtbarer Text einer Seite: Inhaltsblöcke (JSON) ohne technische Felder, HTML ohne Tags
    public static string VisibleText(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return string.Empty;
        var parts = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(content);
            Collect(doc.RootElement, null, parts);
        }
        catch (JsonException)
        {
            parts.Add(content);
        }
        return Spaces.Replace(Tags.Replace(string.Join(' ', parts), " "), " ").Trim();
    }

    static void Collect(JsonElement e, string? key, List<string> parts)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) Collect(p.Value, p.Name, parts);
                break;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray()) Collect(item, key, parts);
                break;
            case JsonValueKind.String when key == null || !NonTextKeys.Contains(key):
                parts.Add(e.GetString() ?? "");
                break;
        }
    }
}

public static class LegalStatus
{
    public const string Missing = "missing";
    public const string Unpublished = "unpublished";
    public const string Placeholder = "placeholder";
    public const string Ok = "ok";
}

public record LegalPageRef(Guid Id, string Slug, string Title, string? TitleEn);
public record LegalPublic(LegalPageRef? Imprint, LegalPageRef? Privacy, LegalPageRef? Terms, string? SecurityContact);
public record LegalEntryStatus(Guid? PageId, string? Slug, string? Title, bool Assigned, string Status);
public record LegalFeatures(bool Tickets, bool BankTransfer, bool PayPal, bool Analytics, bool Blacklist, bool CheckIn, bool LocationHub, bool HealthData);
public record LegalSettingsRequest(Guid? ImprintPageId, Guid? PrivacyPageId, Guid? TermsPageId, string? SecurityContact, bool? HealthConsentEnabled = null);
