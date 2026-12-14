using LarpArt.Api.Plugins;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Generische Auskunft darüber, welche Plugin-Addons aktuell geladen sind (siehe
/// docs/addon-plugins.md) — der Kern kennt hier bewusst keine einzelnen Addons namentlich,
/// nur die von PluginLoader gelieferte Liste. Das Frontend nutzt AdminWidgetPath, um pro
/// Addon optional eine eigene Oberfläche per Iframe einzubinden (siehe AddonWidgetPage.tsx).
/// </summary>
[ApiController]
[Route("api/admin/plugins")]
[Authorize(Roles = "Admin")]
public class PluginsController(IReadOnlyList<LoadedPlugin> plugins) : ControllerBase
{
    [HttpGet]
    public IActionResult GetAll() => Ok(plugins.Select(p => new
    {
        key = p.Module.Key,
        displayName = p.Module.DisplayName,
        adminWidgetPath = p.Module.AdminWidgetPath,
    }));

    // Bewusst NICHT unter api/admin/plugins und ohne [Authorize] — die öffentliche Seite
    // braucht diese Info z.B., um einen Addon-spezifischen Block (wie den Shop-Block, siehe
    // BlockEditor/BlockRenderer) nur anzuzeigen, wenn das jeweilige Addon tatsächlich geladen
    // ist. Liefert bewusst nur die Keys (kein DisplayName/AdminWidgetPath) — minimale
    // Angriffsfläche für einen unauthentifizierten Endpunkt.
    [AllowAnonymous]
    [HttpGet("~/api/plugins")]
    public IActionResult GetAllPublic() => Ok(plugins.Select(p => p.Module.Key));
}
