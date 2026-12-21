using System.Reflection;
using LarpArt.Api.Plugins;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace LarpArt.Api.Telemetry;

/// <summary>
/// Zählt die Nutzung je Addon: jede API-Anfrage, die bei einem Controller aus der DLL eines Addons landet, zählt als ein Aufruf
/// von "addon:&lt;Key&gt;". Die Addons müssen dafür nichts tun. Gezählt wird nur die Anzahl, nicht wer, nicht welche Route.
/// </summary>
public sealed class TelemetryAddonUsageMiddleware(RequestDelegate next, TelemetryRecorder recorder, IReadOnlyList<LoadedPlugin> plugins)
{
    private readonly Dictionary<Assembly, string> _keyByAssembly = plugins
        .GroupBy(p => p.Assembly)
        .ToDictionary(g => g.Key, g => TelemetryKeys.Addon(g.First().Module.Key));

    public Task InvokeAsync(HttpContext context)
    {
        if (_keyByAssembly.Count > 0
            && context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
            && _keyByAssembly.TryGetValue(action.ControllerTypeInfo.Assembly, out var key))
            recorder.Count(key);
        return next(context);
    }
}
