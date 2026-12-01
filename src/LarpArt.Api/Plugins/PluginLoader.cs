using System.Reflection;
using LarpArt.PluginContracts;

namespace LarpArt.Api.Plugins;

/// <param name="Manifest">Andockpunkte aus plugins/&lt;Key&gt;/addon.json bzw. die Standard-Anzeige (AddonDocks.Legacy), siehe AddonManifest.cs.</param>
public record LoadedPlugin(IPluginModule Module, Assembly Assembly, AddonManifest? Manifest = null)
{
    public AddonManifest Dock => Manifest ?? AddonDocks.Legacy(Module.Key, Module.DisplayName, Module.AdminWidgetPath);
}

/// <summary>
/// Scannt das Plugins-Verzeichnis (Konfiguration "Plugins:Path", Standard
/// "&lt;ContentRoot&gt;/plugins") und lädt jedes gefundene Addon zur Laufzeit. Erwartete Struktur
/// pro Addon:
///
///   plugins/&lt;Key&gt;/&lt;Key&gt;.Plugin.dll   (+ eigene Abhängigkeiten daneben)
///
/// Addons liegen NICHT in diesem Repo — sie werden in einem separaten (privaten) Projekt gegen
/// LarpArt.PluginContracts gebaut und im Deployment per Docker-Volume in diesen Ordner gelegt.
/// Fehlt der Ordner oder eine einzelne DLL, läuft der Host unverändert als reine
/// Open-Source-Basisversion weiter — ein fehlendes/kaputtes Addon darf den Kern nie zum Absturz
/// bringen, daher der try/catch pro Addon statt einem globalen.
/// </summary>
/// <param name="requireSignature">Gesetzt (Addons:RequireSignature): nur Addons laden, deren Ordner ein gültig signiertes Paket ist
/// (LarpArt.PluginContracts.Packages). Von Hand abgelegte DLLs werden dann übersprungen.</param>
public class PluginLoader(string pluginsRootPath, ILogger<PluginLoader> logger,
    LarpArt.PluginContracts.Packages.AddonPackageVerifier? requireSignature = null)
{
    /// entitledAddonKeys: freigeschaltete Addons laut Lizenz-Check beim Start (Program.cs); null = alle laden (kein Schlüssel
    /// oder Lizenzserver beim Start nicht erreichbar). "*" = alle (Probephase), siehe LicenseEntitlements.
    public IReadOnlyList<LoadedPlugin> LoadPlugins(IReadOnlySet<string>? entitledAddonKeys = null)
    {
        var loaded = new List<LoadedPlugin>();

        if (!Directory.Exists(pluginsRootPath))
        {
            logger.LogInformation("Kein Plugins-Verzeichnis unter {Path} — keine Addons geladen.", pluginsRootPath);
            return loaded;
        }

        foreach (var pluginDir in Directory.GetDirectories(pluginsRootPath))
        {
            var pluginKey = Path.GetFileName(pluginDir);
            // .bereit, .vorher, .sicherung … gehören der automatischen Installation, sind keine Addons
            if (!LarpArt.PluginContracts.Packages.AddonPackages.IsAddonFolder(pluginKey)) continue;
            var dllPath = Path.Combine(pluginDir, $"{pluginKey}.Plugin.dll");
            if (!File.Exists(dllPath))
            {
                logger.LogWarning(
                    "Verzeichnis {Dir} enthält keine {Expected} — Addon wird übersprungen.",
                    pluginDir, $"{pluginKey}.Plugin.dll");
                continue;
            }

            if (requireSignature != null)
            {
                try
                {
                    requireSignature.Verify(pluginDir, "web");
                }
                catch (Exception ex)
                {
                    logger.LogWarning("Addon {Dir} ist kein gültig signiertes Paket ({Code}) — wird nicht geladen (Addons:RequireSignature).",
                        pluginDir, ex is LarpArt.PluginContracts.Packages.AddonPackageException p ? p.Code : ex.GetType().Name);
                    continue;
                }
            }

            try
            {
                var context = new PluginAssemblyLoadContext(dllPath);
                var assembly = context.LoadFromAssemblyPath(dllPath);

                var moduleType = assembly.GetTypes()
                    .FirstOrDefault(t => typeof(IPluginModule).IsAssignableFrom(t) && !t.IsAbstract);
                if (moduleType == null)
                {
                    logger.LogWarning(
                        "{Dll} enthält keine Implementierung von IPluginModule — Addon wird übersprungen.",
                        dllPath);
                    continue;
                }

                var module = (IPluginModule)Activator.CreateInstance(moduleType)!;
                if (module.Key != pluginKey)
                    logger.LogWarning(
                        "Ordnername '{Dir}' und Module.Key '{Key}' stimmen nicht überein — wird " +
                        "trotzdem geladen, Feature-Flag-/Lizenzprüfung nutzt aber Module.Key.",
                        pluginKey, module.Key);

                if (entitledAddonKeys != null && !LarpArt.PluginContracts.Licensing.LicenseEntitlements.Allows(entitledAddonKeys, module.Key))
                {
                    logger.LogWarning(
                        "Addon {Key} liegt unter {Dir}, ist aber laut Lizenz nicht freigeschaltet — wird nicht geladen.",
                        module.Key, pluginDir);
                    continue;
                }

                loaded.Add(new LoadedPlugin(module, assembly, ReadManifest(pluginDir, module.Key)));
                logger.LogInformation("Addon geladen: {Key} ({DisplayName})", module.Key, module.DisplayName);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Addon aus {Dir} konnte nicht geladen werden — wird übersprungen.", pluginDir);
            }
        }

        return loaded;
    }

    // addon.json neben der DLL (optional): Menüeinträge und Dashboard-Kacheln des Addons. Fehler darin legen nie das Addon lahm.
    AddonManifest? ReadManifest(string pluginDir, string moduleKey)
    {
        var path = Path.Combine(pluginDir, AddonDocks.FileName);
        if (!File.Exists(path)) return null;
        try
        {
            var warnings = new List<string>();
            var manifest = AddonDocks.Parse(File.ReadAllText(path), moduleKey, warnings);
            foreach (var w in warnings) logger.LogWarning("Addon {Key}: {Warning}", moduleKey, w);
            return manifest;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Addon {Key}: {File} konnte nicht gelesen werden — Standard-Anzeige.", moduleKey, AddonDocks.FileName);
            return null;
        }
    }
}
