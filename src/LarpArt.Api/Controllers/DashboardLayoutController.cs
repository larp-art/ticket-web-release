using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Anordnung und Farben der Kacheln auf dem Dashboard (siehe DashboardLayouts). Lesen darf, wer das Dashboard sieht (Recht
/// „Dashboard sehen“, Admin immer), festlegen nur ein Admin — die Anordnung gilt für alle.
/// </summary>
[ApiController]
public class DashboardLayoutController(AppDbContext db) : ControllerBase
{
    [HttpGet("api/dashboard/layout")]
    [Authorize(Policy = "Dashboard")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var json = await db.SiteSettings.AsNoTracking().Select(s => s.DashboardLayoutJson).FirstOrDefaultAsync(ct);
        return Ok(DashboardLayouts.Read(json));
    }

    /// <summary>Ganze Anordnung speichern; ein leeres Objekt setzt alles auf die Vorgabe zurück.</summary>
    [HttpPut("api/admin/dashboard/layout")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(100_000)]
    public async Task<IActionResult> Save([FromBody] DashboardLayout? layout, CancellationToken ct)
    {
        var (clean, error) = DashboardLayouts.Validate(layout);
        if (clean == null) return BadRequest(new { error });
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }
        settings.DashboardLayoutJson = DashboardLayouts.Write(clean);
        await db.SaveChangesAsync(ct);
        return Ok(clean);
    }
}
