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
public class PluginLoader(string pluginsRootPath, ILogger<PluginLoader> logger)
{
    public IReadOnlyList<LoadedPlugin> LoadPlugins()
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
            var dllPath = Path.Combine(pluginDir, $"{pluginKey}.Plugin.dll");
            if (!File.Exists(dllPath))
            {
                logger.LogWarning(
                    "Verzeichnis {Dir} enthält keine {Expected} — Addon wird übersprungen.",
                    pluginDir, $"{pluginKey}.Plugin.dll");
                continue;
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
