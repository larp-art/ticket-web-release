using System.Text.Json;
using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Sammelt die selbst gepflegten Inhalte der Instanz, die übersetzt werden können (Einstellungen → Sprachen &amp; Texte →
/// Eigene Inhalte). Origins: wo der Text steht, als Schlüssel für die Oberfläche ("ticketType.name", Texte unter
/// admin.texts.origins) plus Zusatz (z. B. die Veranstaltung). Html: Text mit Formatierung.
/// Ein neues übersetzbares Feld: hier eintragen und dort, wo es angezeigt oder verschickt wird, durch tc() (Oberfläche) bzw.
/// L.Content() (Server) schicken.
/// </summary>
public static class ContentSources
{
    public sealed record Origin(string Kind, string? Context);
    public sealed record Entry(string Source, List<Origin> Origins, bool Html);

    // In JSON-Feldern gelten diese Eigenschaften als Text für Menschen
    static readonly HashSet<string> TextProperties = new(StringComparer.OrdinalIgnoreCase)
        { "label", "name", "title", "description", "text", "placeholder", "hint", "info", "heading", "content", "caption", "alt" };

    static readonly HashSet<string> BuiltInRoles =
        ["Admin", "Editor", "Registrar", "Observer", "EventManager", "Kassenwart", "CheckIn", "CheckInKeyUser", "Ticketverwaltung", "Spielleiter", "Orga"];

    public static async Task<List<Entry>> CollectAsync(AppDbContext db, CancellationToken ct)
    {
        var found = new Dictionary<string, Entry>(StringComparer.Ordinal);

        void Add(string? text, string kind, string? context = null, bool html = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var key = TextCatalog.ContentKey(text);
            if (!found.TryGetValue(key, out var entry)) found[key] = entry = new Entry(key, [], html || LooksLikeHtml(key));
            if (entry.Origins.Count < 5 && !entry.Origins.Any(o => o.Kind == kind && o.Context == context))
                entry.Origins.Add(new Origin(kind, context));
        }

        void AddJson(string? json, string kind, string? context)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                using var doc = JsonDocument.Parse(json);
                Walk(doc.RootElement, null);
            }
            catch (JsonException) { /* kein JSON: nichts zu übersetzen */ }

            void Walk(JsonElement element, string? property)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                        // Block „Addon-Widget“ einer Seite: Seine Parameter sind Einstellungen des Widgets, keine Texte der Seite
                        var widget = element.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                            && type.GetString() == "addon-widget";
                        foreach (var p in element.EnumerateObject())
                            if (!(widget && p.NameEquals("params"))) Walk(p.Value, p.Name);
                        break;
                    case JsonValueKind.Array:
                        // Liste aus reinen Texten (Auswahlmöglichkeiten, Charaktertypen): jeder Eintrag ist ein Text
                        foreach (var item in element.EnumerateArray())
                            Walk(item, item.ValueKind == JsonValueKind.String ? "label" : null);
                        break;
                    case JsonValueKind.String when property != null && TextProperties.Contains(property):
                        Add(element.GetString(), kind, context);
                        break;
                }
            }
        }

        var events = await db.Events.AsNoTracking().Select(e => new
        {
            e.Id, e.Title, e.Subtitle, e.Description, e.LocationNotes, e.TargetAudience, e.Accommodation, e.Catering,
            e.Tavern, e.Note, e.RegistrationInfo, e.PriceStagesJson, e.CharacterTypesJson, e.PageSectionsJson, e.FormSectionsJson,
        }).ToListAsync(ct);
        var eventTitle = events.ToDictionary(e => e.Id, e => e.Title);
        string? TitleOf(Guid id) => eventTitle.GetValueOrDefault(id);

        foreach (var e in events)
        {
            Add(e.Title, "event.title", e.Title);
            Add(e.Subtitle, "event.subtitle", e.Title);
            Add(e.Description, "event.description", e.Title, html: true);
            Add(e.LocationNotes, "event.locationNotes", e.Title, html: true);
            Add(e.TargetAudience, "event.targetAudience", e.Title, html: true);
            Add(e.Accommodation, "event.accommodation", e.Title, html: true);
            Add(e.Catering, "event.catering", e.Title, html: true);
            Add(e.Tavern, "event.tavern", e.Title, html: true);
            Add(e.Note, "event.note", e.Title, html: true);
            Add(e.RegistrationInfo, "event.registrationInfo", e.Title, html: true);
            AddJson(e.PriceStagesJson, "event.priceStage", e.Title);
            AddJson(e.CharacterTypesJson, "event.characterType", e.Title);
            AddJson(e.PageSectionsJson, "event.pageSection", e.Title);
            AddJson(e.FormSectionsJson, "event.formSection", e.Title);
        }

        foreach (var c in await db.EventContents.AsNoTracking().Select(c => new { c.EventId, c.Title, c.Body }).ToListAsync(ct))
        {
            Add(c.Title, "eventContent.title", TitleOf(c.EventId));
            Add(c.Body, "eventContent.body", TitleOf(c.EventId), html: true);
        }
        foreach (var t in await db.TicketTypes.AsNoTracking().Select(t => new { t.EventId, t.Name, t.Description }).ToListAsync(ct))
        {
            Add(t.Name, "ticketType.name", TitleOf(t.EventId));
            Add(t.Description, "ticketType.description", TitleOf(t.EventId));
        }
        foreach (var c in await db.EventParticipantCategories.AsNoTracking().Select(c => new { c.EventId, c.Name, c.InfoPrompt }).ToListAsync(ct))
        {
            Add(c.Name, "category.name", TitleOf(c.EventId));
            Add(c.InfoPrompt, "category.infoPrompt", TitleOf(c.EventId));
        }
        foreach (var b in await db.EventAdditionalBookings.AsNoTracking().Select(b => new { b.EventId, b.Name, b.Description, b.CancellationTerms }).ToListAsync(ct))
        {
            Add(b.Name, "addon.name", TitleOf(b.EventId));
            Add(b.Description, "addon.description", TitleOf(b.EventId));
            Add(b.CancellationTerms, "addon.cancellationTerms", TitleOf(b.EventId));
        }
        foreach (var d in await db.EventDiscountOptions.AsNoTracking().Select(d => new { d.EventId, d.Label }).ToListAsync(ct))
            Add(d.Label, "discount.label", TitleOf(d.EventId));
        foreach (var f in await db.RegistrationFields.AsNoTracking().Select(f => new { f.EventId, f.Label, f.Placeholder, f.OptionsJson }).ToListAsync(ct))
        {
            Add(f.Label, "field.label", TitleOf(f.EventId));
            Add(f.Placeholder, "field.placeholder", TitleOf(f.EventId));
            AddJson(f.OptionsJson, "field.option", TitleOf(f.EventId));
        }
        foreach (var name in await db.CharacterTypeOptions.AsNoTracking().Select(c => c.Name).ToListAsync(ct))
            Add(name, "characterType.name");
        foreach (var p in await db.Pages.AsNoTracking().Select(p => new { p.Title, p.Content }).ToListAsync(ct))
        {
            Add(p.Title, "page.title");
            // Seiteninhalt: die Texte der einzelnen Blöcke; ältere Seiten bestehen aus einem einzigen HTML-Text
            if (p.Content?.TrimStart().StartsWith('[') == true) AddJson(p.Content, "page.content", p.Title);
            else Add(p.Content, "page.content", p.Title, html: true);
        }
        foreach (var d in await db.DownloadFiles.AsNoTracking().Select(d => new { d.Title, d.Description, d.Category }).ToListAsync(ct))
        {
            Add(d.Title, "download.title");
            Add(d.Description, "download.description", d.Title);
            Add(d.Category, "download.category");
        }
        foreach (var g in await db.Galleries.AsNoTracking().Select(g => new { g.Title, g.Description }).ToListAsync(ct))
        {
            Add(g.Title, "gallery.title");
            Add(g.Description, "gallery.description", g.Title);
        }
        foreach (var name in await db.InfomailTemplates.AsNoTracking().Select(t => t.Name).ToListAsync(ct))
            Add(name, "infomail.template");
        foreach (var name in await db.InfomailCategories.AsNoTracking().Select(c => c.Name).ToListAsync(ct))
            Add(name, "infomail.category");
        foreach (var i in await db.InfomailItems.AsNoTracking().Select(i => new { i.Label, i.Description, i.DefaultContent }).ToListAsync(ct))
        {
            Add(i.Label, "infomail.itemLabel");
            Add(i.Description, "infomail.itemDescription", i.Label);
            Add(i.DefaultContent, "infomail.itemContent", i.Label, html: true);
        }

        // Eigene Rollen (die mitgelieferten haben feste Bezeichnungen in der Oberfläche: admin.roleNames)
        foreach (var name in await db.Roles.AsNoTracking().Select(r => r.Name).ToListAsync(ct))
            if (name != null && !BuiltInRoles.Contains(name)) Add(name, "role.name");
        foreach (var description in await db.RoleConfigs.AsNoTracking().Select(r => r.Description).ToListAsync(ct))
            Add(description, "role.description");

        var settings = await db.SiteSettings.AsNoTracking()
            .Select(s => new { s.PaymentRequestTemplateJson, s.InvoiceSettingsJson }).FirstOrDefaultAsync(ct);
        if (settings != null)
        {
            if (Parse<PaymentRequestTextTemplate>(settings.PaymentRequestTemplateJson) is { } payment)
            {
                Add(payment.Subject, "paymentRequest.subject");
                Add(payment.IntroText, "paymentRequest.intro");
                Add(payment.Verwendungszweck, "paymentRequest.reference");
                Add(payment.FooterText, "paymentRequest.footer");
            }
            if (!string.IsNullOrWhiteSpace(settings.InvoiceSettingsJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(settings.InvoiceSettingsJson);
                    foreach (var p in doc.RootElement.EnumerateObject())
                    {
                        if (p.Value.ValueKind != JsonValueKind.String) continue;
                        var name = p.Name.ToLowerInvariant();
                        if (name == "taxnote") Add(p.Value.GetString(), "invoice.taxNote");
                        else if (name == "footertext") Add(p.Value.GetString(), "invoice.footer");
                    }
                }
                catch (JsonException) { /* unlesbar: nichts zu übersetzen */ }
            }
        }

        return found.Values.OrderBy(e => e.Origins[0].Kind, StringComparer.Ordinal)
            .ThenBy(e => e.Source, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static bool LooksLikeHtml(string text) => text.Contains("</", StringComparison.Ordinal) || text.Contains("<br", StringComparison.OrdinalIgnoreCase);

    static T? Parse<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return null; }
    }
}
