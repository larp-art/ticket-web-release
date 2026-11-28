using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace LarpArt.Infrastructure.Services;

public class FeatureFlagService(AppDbContext db) : IFeatureFlagService
{
    /// <summary>Orga-Bereich (/orga, inkl. Finanzen und Rollen) — standardmäßig aus, künftig ein Lizenzprodukt. Wird im Server
    /// durchgesetzt (RequireFeatureAttribute an den Orga-Controllern, PermissionService), nicht nur in der Oberfläche.</summary>
    public const string OrgaAreaKey = "OrgaArea";

    // Katalog aller abschaltbaren Features ("Addons" im Admin-UI — im Code bewusst anders
    // benannt, da "Addon" bereits für buchbare Zusatzleistungen bei der Anmeldung vergeben
    // ist, siehe RegistrationAddon/EventAdditionalBooking). Alle hier gelisteten Features sind
    // nativ einprogrammiert, der Großteil standardmäßig aktiv (DefaultEnabled: true) — einzelne
    // Addons können aber auch standardmäßig aus sein. DisabledFeatureFlagsJson speichert trotz
    // des Namens (aus Zeiten, als jeder Flag default-aktiv war) explizite Abweichungen vom
    // jeweiligen Default in beide Richtungen, siehe GetAllStatesAsync. Ohne Eintrag hier kennt
    // das System das Feature nicht, unabhängig davon, ob Code dafür existiert.
    public static readonly IReadOnlyList<FeatureFlagDefinition> Registry = [
        new("TicketTypePermissionMatrix", "Tickettyp-Berechtigungsmatrix",
            "Rollen-basierte Berechtigungen pro Teilnehmerkategorie (Sehen, Bestätigen, Bewerbungen " +
            "verwalten, Bezahlt markieren, Stornieren) über den „Berechtigungen\"-Button je Kategorie " +
            "in der Event-Detailansicht. Deaktivieren blendet nur den Button aus — bereits vergebene " +
            "Berechtigungen bleiben unverändert wirksam."),
        new("ParticipantCategorySpecificInfo", "Spezifische Ticketinfos",
            "Zusatzfrage pro Teilnehmerkategorie (z.B. Zeltmaße, Zimmerwunsch) im Anmeldeformular. " +
            "Deaktivieren blendet nur das Eingabefeld in der Kategorie-Verwaltung aus — bereits " +
            "hinterlegte Zusatzfragen werden im Anmeldeformular weiterhin gestellt."),
        new("LanguageSwitcherFrontend", "Sprachumschalter (Öffentliche Seite)",
            "DE/EN-Flaggen-Umschalter in der öffentlichen Navbar. Standardmäßig aus — die Seite " +
            "bleibt technisch zweisprachig, zeigt aber durchgehend die zuletzt gewählte bzw. vom " +
            "Browser vorgegebene Sprache, bis das Addon aktiviert wird.",
            DefaultEnabled: false),
        new("LanguageSwitcherBackend", "Sprachumschalter (Admin-Bereich)",
            "DE/EN-Flaggen-Umschalter in der Admin-Navbar. Standardmäßig aus, unabhängig vom " +
            "Umschalter auf der öffentlichen Seite.",
            DefaultEnabled: false),
        new(OrgaAreaKey, "Orga-Bereich",
            "Interner Arbeitsbereich für das Orga-Team (Menüpunkt „Orga“ im Admin-Bereich): Themenbereiche mit Dokumenten, Links, Dateien und " +
            "Flowcharts, Finanzen (Budget, Buchungen mit Beleg, Einnahmen aus Anmeldungen) und Rollen-Ansicht. Zugang " +
            "zusätzlich über die Rechte „Orga-Bereich“ und „Orga-Finanzen“ in der Rollen-Matrix. Standardmäßig aus — " +
            "Deaktivieren sperrt den Bereich für alle, die Daten bleiben erhalten.",
            DefaultEnabled: false),
    ];

    public async Task<bool> IsEnabledAsync(string key, CancellationToken ct = default)
    {
        var states = await GetAllStatesAsync(ct);
        return states.GetValueOrDefault(key, Registry.FirstOrDefault(f => f.Key == key)?.DefaultEnabled ?? true);
    }

    public async Task<Dictionary<string, bool>> GetAllStatesAsync(CancellationToken ct = default)
    {
        var result = Registry.ToDictionary(f => f.Key, f => f.DefaultEnabled);

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings?.DisabledFeatureFlagsJson == null) return result;

        try
        {
            // Aktuelles Format: explizite Abweichungen vom Default, key -> gewünschter Zustand.
            var overrides = JsonSerializer.Deserialize<Dictionary<string, bool>>(settings.DisabledFeatureFlagsJson) ?? [];
            foreach (var (key, enabled) in overrides)
                if (result.ContainsKey(key)) result[key] = enabled;
        }
        catch (JsonException)
        {
            try
            {
                // Altformat aus der Zeit, als jeder Flag default-aktiv war: Array der
                // deaktivierten Keys. Alle damaligen Flags hatten DefaultEnabled: true,
                // daher bleibt "Key steht drin" == "aus" eine korrekte Interpretation.
                var disabled = JsonSerializer.Deserialize<HashSet<string>>(settings.DisabledFeatureFlagsJson) ?? [];
                foreach (var key in disabled)
                    if (result.ContainsKey(key)) result[key] = false;
            }
            catch
            {
                // Korrupte Daten — sicherheitshalber bei den Defaults bleiben.
            }
        }

        return result;
    }
}
