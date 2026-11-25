using System.Reflection;
using System.Runtime.Loader;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Ein eigener Load-Context pro Addon-DLL — das Standardmuster für .NET-Plugins (siehe
/// Microsoft-Doku "Create a .NET Core application with plugins"). Der AssemblyDependencyResolver
/// sorgt dafür, dass NuGet-Abhängigkeiten, die ein Addon mitbringt und die der Host nicht kennt
/// (z.B. eine PDF-Bibliothek für den Infomail-Designer), neben der Plugin-DLL gefunden werden,
/// ohne den Host-Prozess oder andere Addons zu beeinflussen.
///
/// Wichtig für Addon-Projekte: LarpArt.PluginContracts darf im Addon-Build NICHT mit ins
/// Output-Verzeichnis kopiert werden (ExcludeAssets="runtime" auf der Package-/ProjectReference).
/// Sonst würde der Resolver eine zweite Kopie der Contracts-Assembly finden und laden — dann wäre
/// "IPluginModule" im Addon ein ANDERER Typ als "IPluginModule" im Host, und die
/// IsAssignableFrom-Prüfung im PluginLoader würde fehlschlagen. Fehlt die Kopie, liefert Load()
/// unten null zurück und die Runtime fällt automatisch auf den bereits geladenen Host-Typ zurück.
/// </summary>
public class PluginAssemblyLoadContext(string pluginMainDllPath) : AssemblyLoadContext(isCollectible: false)
{
    private readonly AssemblyDependencyResolver _resolver = new(pluginMainDllPath);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path != null ? LoadFromAssemblyPath(path) : null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path != null ? LoadUnmanagedDllFromPath(path) : nint.Zero;
    }
}
