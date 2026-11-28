using System.Text.Json.Nodes;
using LarpArt.Api.Telemetry;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Einstellungen → Telemetrie: Zustand und Log aller Pakete, die an larp-art.eu gehen bzw. gingen, jeweils mit vollem Inhalt.
/// Nur Admins.
/// </summary>
[ApiController]
[Route("api/admin/telemetry")]
[Authorize(Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class TelemetryController(AppDbContext db, TelemetryService telemetry) : ControllerBase
{
    public const int PageSize = 50;

    [HttpGet]
    public async Task<IActionResult> GetStatus(CancellationToken ct)
    {
        var pending = db.TelemetryPackages.Where(p => p.Status == TelemetryPackageStatus.Pending);
        var lastSent = await db.TelemetryPackages.Where(p => p.Status == TelemetryPackageStatus.Sent)
            .OrderByDescending(p => p.PeriodEndUtc).Select(p => new { p.PeriodStartUtc, p.PeriodEndUtc, p.SentAt }).FirstOrDefaultAsync(ct);
        var lastError = await pending.Where(p => p.LastError != null).OrderByDescending(p => p.LastAttemptAt ?? p.CreatedAt)
            .Select(p => new { p.LastError, p.LastAttemptAt }).FirstOrDefaultAsync(ct);
        return Ok(new
        {
            target = telemetry.TargetUrl,
            version = TelemetryService.AppVersion,
            hasToken = await TelemetryService.SignedTokenAsync(db, ct) != null,
            pendingCount = await pending.CountAsync(ct),
            oldestPendingHour = await pending.MinAsync(p => (DateTime?)p.HourStartUtc, ct),
            lastSentStart = lastSent?.PeriodStartUtc,
            lastSentEnd = lastSent?.PeriodEndUtc,
            lastSentAt = lastSent?.SentAt,
            lastError = lastError?.LastError,
            lastErrorAt = lastError?.LastAttemptAt,
            retentionDays = (int)TelemetryService.Retention.TotalDays,
            backlogDays = (int)TelemetryService.MaxBacklog.TotalDays,
        });
    }

    [HttpGet("packages")]
    public async Task<IActionResult> GetPackages([FromQuery] int page = 1, [FromQuery] string? status = null, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        var query = db.TelemetryPackages.AsNoTracking();
        if (!string.IsNullOrEmpty(status)) query = query.Where(p => p.Status == status);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(p => p.PeriodStartUtc).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        return Ok(new
        {
            total,
            page,
            pageSize = PageSize,
            items = rows.Select(p => new
            {
                p.Id,
                p.HourStartUtc,
                p.PeriodStartUtc,
                p.PeriodEndUtc,
                p.CreatedAt,
                p.Status,
                p.Attempts,
                p.LastAttemptAt,
                p.SentAt,
                p.LastError,
                summary = Summary(p.PayloadJson),
            }),
        });
    }

    [HttpGet("packages/{id:long}")]
    public async Task<IActionResult> GetPackage(long id, CancellationToken ct)
    {
        var p = await db.TelemetryPackages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p == null) return NotFound();
        return Ok(new { p.Id, p.HourStartUtc, p.PeriodStartUtc, p.PeriodEndUtc, p.Status, p.SentAt, p.LastError, payload = JsonNode.Parse(p.PayloadJson) });
    }

    /// <summary>„Jetzt senden“: den laufenden Abschnitt bis jetzt packen und senden (das nächste Paket beginnt hier), dazu
    /// alles Wartende (z. B. nachdem ein Ausfall behoben ist).</summary>
    [HttpPost("run")]
    public async Task<IActionResult> RunNow(CancellationToken ct)
    {
        await telemetry.RunAsync(ct, cutNow: true);
        return await GetStatus(ct);
    }

    /// <summary>Kurzfassung für die Liste: Summe der Fachzähler und der Addon-Aufrufe.</summary>
    public static object Summary(string payloadJson)
    {
        try
        {
            var node = JsonNode.Parse(payloadJson);
            long Sum(string name) => node?[name] is JsonObject o ? o.Sum(kv => kv.Value?.GetValue<long>() ?? 0) : 0;
            return new { events = Sum("counters"), addonCalls = Sum("addonUsage") };
        }
        catch (Exception)
        {
            return new { events = 0L, addonCalls = 0L };
        }
    }
}
