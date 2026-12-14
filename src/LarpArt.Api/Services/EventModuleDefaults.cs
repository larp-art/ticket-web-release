using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// Woher die Schalter der abschaltbaren Bereiche (EventModules) einer Veranstaltung kommen:
//  - neue Veranstaltung: Vorlage der Instanz (SiteSettings.EventModuleDefaultsJson, Konfiguration → Events)
//  - bestehende Veranstaltung beim ersten Start mit den Schaltern: aus ihren Daten (an, wenn sie dort etwas eingetragen hat)
public static class EventModuleDefaults
{
    // Schlüssel, die es erst mit den abschaltbaren Bereichen gibt. Fehlt einer, wurde die Veranstaltung noch nicht abgeleitet.
    static readonly string[] NewKeys =
    [
        EventModules.TargetAudience, EventModules.MinAge, EventModules.PaymentRecipients, EventModules.PaymentDeadline,
        EventModules.Discounts, EventModules.Cancellation, EventModules.Accommodation, EventModules.Notices,
    ];

    // Vorlage der Instanz mit allen Schaltern (Fehlendes nach EventModules-Standard)
    public static Dictionary<string, bool> Template(SiteSettings? settings)
    {
        var stored = EventModules.Parse(settings?.EventModuleDefaultsJson);
        return EventModules.Areas.ToDictionary(k => k, k => stored.TryGetValue(k, out var on) ? on : EventModules.IsEnabled(null, k));
    }

    public static string SerializeTemplate(IReadOnlyDictionary<string, bool>? values) =>
        EventModules.Serialize(EventModules.Areas.ToDictionary(k => k,
            k => values != null && values.TryGetValue(k, out var on) ? on : EventModules.IsEnabled(null, k)));

    // Neue Veranstaltung: Schalter aus der Vorlage; Spätzahlerzuschlag ist ein Feld der Veranstaltung
    public static void Apply(Event ev, SiteSettings? settings)
    {
        var template = Template(settings);
        ev.LateFeeEnabled = template[EventModules.LateFees];
        template.Remove(EventModules.LateFees);
        ev.ModuleConfigJson = EventModules.Serialize(template);
    }

    public static bool NeedsDerivation(string? moduleConfigJson)
    {
        var values = EventModules.Parse(moduleConfigJson);
        return NewKeys.Any(k => !values.ContainsKey(k));
    }

    // Schalter aus den Daten einer Veranstaltung. Bewusst ausgeschaltete Bereiche bleiben aus; ein gespeichertes "an" der
    // älteren Schalter sagt nichts (der Editor speicherte sie immer mit), deshalb zählen dort auch die Daten.
    // Check-In bleibt an, solange er nicht abgeschaltet war — er hängt am Einlass, nicht an eingetragenen Daten.
    // Charaktertypen: Eine leere Auswahl bot bisher alle Typen der Instanz an, also an, sobald die Instanz welche hat.
    // Zielkonto je Ticketart und Warteliste bleiben, wie sie sind.
    public static Dictionary<string, bool> Derive(Event ev, bool instanceHasCharacterTypes)
    {
        var stored = EventModules.Parse(ev.ModuleConfigJson);
        static bool Text(params string?[] values) => values.Any(v => !string.IsNullOrWhiteSpace(v));
        var fromData = new Dictionary<string, bool>
        {
            [EventModules.TargetAudience] = Text(ev.TargetAudience, ev.TargetAudienceEn),
            [EventModules.MinAge] = ev.MinAge > 0,
            [EventModules.PaymentRecipients] = ev.PaymentRecipientId != null || stored.GetValueOrDefault(EventModules.PerCategoryPaymentRecipients),
            [EventModules.PaymentDeadline] = ev.PaymentDeadlineDays != null || ev.PaymentDeadlineDate != null || ev.PaymentDeadlineMode != PaymentDeadlineModes.Days,
            [EventModules.Discounts] = ev.DiscountOptions.Count > 0,
            [EventModules.Cancellation] = !string.IsNullOrWhiteSpace(ev.CancellationPolicyJson),
            [EventModules.VatPercent] = ev.VatPercent is > 0,
            [EventModules.CheckIn] = true,
            [EventModules.CashSurcharge] = ev.ParticipantCategories.Any(c => c.HasOnSitePaymentSurcharge),
            [EventModules.Accommodation] = Text(ev.Accommodation, ev.AccommodationEn),
            [EventModules.AdditionalBookings] = ev.AdditionalBookings.Count > 0,
            [EventModules.CharacterTypes] = instanceHasCharacterTypes || HasList(ev.CharacterTypesJson),
            [EventModules.CateringTavern] = Text(ev.Catering, ev.CateringEn, ev.Tavern, ev.TavernEn),
            [EventModules.Notices] = Text(ev.Note, ev.NoteEn, ev.RegistrationInfo, ev.RegistrationInfoEn),
            [EventModules.AdditionalContent] = ev.Contents.Count > 0,
        };
        var result = new Dictionary<string, bool>(stored);
        foreach (var (key, on) in fromData)
            result[key] = on && !(stored.TryGetValue(key, out var was) && !was);
        return result;
    }

    static bool HasList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { return System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) is { Count: > 0 }; }
        catch (System.Text.Json.JsonException) { return false; }
    }

    // Beim Start: Veranstaltungen ohne die neuen Schlüssel aus ihren Daten ableiten (einmalig je Veranstaltung)
    public static async Task<int> BackfillAsync(AppDbContext db, CancellationToken ct = default)
    {
        var candidates = await db.Events.Select(e => new { e.Id, e.ModuleConfigJson }).ToListAsync(ct);
        var ids = candidates.Where(e => NeedsDerivation(e.ModuleConfigJson)).Select(e => e.Id).ToList();
        if (ids.Count == 0) return 0;

        var instanceHasCharacterTypes = await db.CharacterTypeOptions.AnyAsync(ct);
        var events = await db.Events.Where(e => ids.Contains(e.Id))
            .Include(e => e.DiscountOptions).Include(e => e.ParticipantCategories).Include(e => e.AdditionalBookings).Include(e => e.Contents)
            .ToListAsync(ct);
        foreach (var ev in events)
            ev.ModuleConfigJson = EventModules.Serialize(Derive(ev, instanceHasCharacterTypes));
        await db.SaveChangesAsync(ct);
        return events.Count;
    }
}
