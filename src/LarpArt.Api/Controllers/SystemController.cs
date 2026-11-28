using LarpArt.Api.Plugins;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Controllers;

/// <summary>
/// System neu starten (Einstellungen → Lizenz, Einstellungen → Addons): beendet die API sauber, Docker startet den Container per
/// <c>restart: unless-stopped</c> neu (alle Compose-Dateien). Nötig, damit ein neuer Lizenzschlüssel auch für das Laden der
/// Addons gilt und wartende Addon-Pakete eingesetzt werden. Die Antwort geht vor dem Beenden raus; die Seite wartet, bis
/// /api/licensing/status wieder antwortet.
/// </summary>
[ApiController]
[Route("api/admin/system")]
[Authorize(Roles = "Admin")]
public class SystemController(SystemRestarter restarter) : ControllerBase
{
    [HttpPost("restart")]
    public IActionResult Restart()
    {
        restarter.Schedule($"im Admin-Bereich ausgelöst von {User.Identity?.Name}");
        return Accepted(new { restarting = true });
    }
}
