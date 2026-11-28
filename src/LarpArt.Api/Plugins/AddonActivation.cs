using LarpArt.PluginContracts.Licensing;
using LarpArt.PluginContracts.Packages;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Stand beim Start: nach welcher Freischaltung geladen wurde und was geladen ist. <paramref name="Entitlements"/> null = alles
/// geladen (kein Schlüssel oder Lizenzserver beim Start nicht erreichbar, siehe Program.cs und PluginLoader).
/// </summary>
public sealed record AddonBootState(IReadOnlySet<string>? Entitlements, IReadOnlySet<string> LoadedKeys)
{
    public static AddonBootState Create(IReadOnlySet<string>? entitlements, IEnumerable<string> loadedKeys) =>
        new(entitlements, loadedKeys.ToHashSet(StringComparer.OrdinalIgnoreCase));
}

/// <summary>Was ein Neustart an der Freischaltung installierter Addons ändern würde.</summary>
public sealed record AddonActivationChanges(IReadOnlyList<string> Activate, IReadOnlyList<string> Deactivate)
{
    public static readonly AddonActivationChanges None = new([], []);
    public bool Any => Activate.Count > 0 || Deactivate.Count > 0;
}

/// <summary>
/// Eine Regel für „Neustart nötig“ (Knopf unter Einstellungen → Addons, nächtlicher Neustart, Hinweise): Hat sich die Freischaltung
/// eines installierten Addons seit dem Start geändert? Verglichen wird mit dem Lizenzstand beim Start, nicht mit „geladen“, damit ein
/// Addon, das aus anderen Gründen nicht lädt (Fehler im Addon), keinen Neustart nach dem anderen auslöst.
/// </summary>
public static class AddonActivation
{
    /// <param name="installed">Installierte Addons (plugins/).</param>
    /// <param name="boot">Stand beim Start.</param>
    /// <param name="now">Was ein Start jetzt laden würde, null = alles (kein Schlüssel).</param>
    /// <param name="requireSignature">Addons:RequireSignature: von Hand installierte Addons lädt auch ein Neustart nicht.</param>
    public static AddonActivationChanges Compare(IEnumerable<InstalledAddon> installed, AddonBootState boot,
        IReadOnlySet<string>? now, bool requireSignature)
    {
        var activate = new List<string>();
        var deactivate = new List<string>();
        foreach (var a in installed)
        {
            if (requireSignature && !a.FromPackage) continue;
            var allowedAtBoot = Allows(boot.Entitlements, a.Key);
            var allowedNow = Allows(now, a.Key);
            if (allowedNow && !allowedAtBoot) activate.Add(a.Key);
            else if (!allowedNow && boot.LoadedKeys.Contains(a.Key)) deactivate.Add(a.Key);
        }
        return activate.Count == 0 && deactivate.Count == 0 ? AddonActivationChanges.None : new(activate, deactivate);
    }

    /// <summary>Wie PluginLoader: null = alles laden.</summary>
    private static bool Allows(IReadOnlySet<string>? entitlements, string key) =>
        entitlements == null || LicenseEntitlements.Allows(entitlements, key);
}
