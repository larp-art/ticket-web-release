using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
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
    // Namen und Beschreibungen stehen in den Textdateien (features.*) und werden beim Lesen in der laufenden Sprache geholt.
    public static IReadOnlyList<FeatureFlagDefinition> Registry => [
        new("TicketTypePermissionMatrix", L.T("features.ticketTypePermissionMatrix.name"), L.T("features.ticketTypePermissionMatrix.description")),
        new("ParticipantCategorySpecificInfo", L.T("features.participantCategorySpecificInfo.name"), L.T("features.participantCategorySpecificInfo.description")),
        new("LanguageSwitcherFrontend", L.T("features.languageSwitcherFrontend.name"), L.T("features.languageSwitcherFrontend.description"),
            DefaultEnabled: false),
        new("LanguageSwitcherBackend", L.T("features.languageSwitcherBackend.name"), L.T("features.languageSwitcherBackend.description"),
            DefaultEnabled: false),
        new(OrgaAreaKey, L.T("features.orgaArea.name"), L.T("features.orgaArea.description"),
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
