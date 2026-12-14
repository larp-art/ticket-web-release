using System.Text.Json.Nodes;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>Konfiguration → Events → Partner-Kalender: Ziele anlegen, Schlüssel hinterlegen, abgleichen. Nur Admins.</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/partner-calendars")]
public class PartnerCalendarsController(AppDbContext db, PartnerCalendarSync sync, PartnerCalendarSignal signal, IConfiguration config) : ControllerBase
{
    private bool AllowHttp => config.GetValue("PartnerCalendars:AllowPrivateNetworks", false);

    public record TargetRequest(string? Name, string? BaseUrl, string? ApiKey, bool? Enabled);
    public record KeyRequest(string? ApiKey);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var targets = await db.PartnerCalendars.AsNoTracking().OrderBy(t => t.CreatedAt).ToListAsync(ct);
        var items = await sync.BuildItemsAsync(ct);
        var siteUrl = await sync.SiteUrlAsync(ct);
        var titles = items.ToDictionary(i => i.ExternalId, i => i.Title);
        return Ok(new
        {
            siteDomain = Uri.TryCreate(siteUrl, UriKind.Absolute, out var site) ? site.Host : siteUrl,
            events = items.Count,
            targets = targets.Select(t => new
            {
                t.Id, t.Name, t.BaseUrl, t.Enabled, t.Status, t.LastError, t.LastPushAt, t.LastAttemptAt, t.NextAttemptAt, t.LastCount,
                keyHint = sync.KeyHint(t),
                itemErrors = ItemErrors(t, titles),
            }),
        });
    }

    private static IEnumerable<object> ItemErrors(PartnerCalendar t, Dictionary<string, string> titles)
    {
        if (string.IsNullOrEmpty(t.ItemErrorsJson)) return [];
        JsonArray? list;
        try { list = JsonNode.Parse(t.ItemErrorsJson) as JsonArray; } catch (System.Text.Json.JsonException) { return []; }
        return (list ?? []).OfType<JsonObject>().Select(o =>
        {
            var id = o["externalId"]?.GetValue<string>();
            return new { externalId = id, title = id != null && titles.TryGetValue(id, out var title) ? title : id, error = o["error"]?.GetValue<string>() };
        }).ToList();
    }

    [HttpPost]
    public async Task<IActionResult> Create(TargetRequest req, CancellationToken ct)
    {
        var (url, error) = PartnerCalendarSync.ParseAddress(req.BaseUrl, AllowHttp);
        if (error != null) return BadRequest(new { error });
        if (await db.PartnerCalendars.AnyAsync(t => t.BaseUrl == url, ct)) return Conflict(new { error = L.T("partnercalendar.target.exists") });
        var key = string.IsNullOrWhiteSpace(req.ApiKey) ? null : req.ApiKey.Trim();
        if (key != null && PartnerCalendarSync.CheckKeyFormat(key) is { } keyError) return BadRequest(new { error = keyError });
        var name = (req.Name ?? "").Trim();
        if (name.Length > 100) return BadRequest(new { error = L.T("partnercalendar.target.nameLength") });
        var target = new PartnerCalendar
        {
            Id = Guid.NewGuid(),
            Name = name.Length > 0 ? name : new Uri(url!).Host,
            BaseUrl = url!,
            Enabled = req.Enabled ?? true,
        };
        db.PartnerCalendars.Add(target);
        await db.SaveChangesAsync(ct);
        if (key != null)
        {
            await sync.SetApiKeyAsync(target, key, ct);
            await sync.SyncNowAsync(target, ct);
        }
        return Ok(new { target.Id, target.Status, target.LastError });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, TargetRequest req, CancellationToken ct)
    {
        var target = await db.PartnerCalendars.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (target == null) return NotFound();
        if (req.Name != null)
        {
            var name = req.Name.Trim();
            if (name.Length is 0 or > 100) return BadRequest(new { error = L.T("partnercalendar.target.nameLength") });
            target.Name = name;
        }
        if (req.Enabled is { } enabled && enabled != target.Enabled)
        {
            target.Enabled = enabled;
            target.NextAttemptAt = null;
        }
        await db.SaveChangesAsync(ct);
        signal.Wake();
        return Ok(new { target.Status, target.LastError });
    }

    /// <summary>Ziel entfernen. Vorher einmal eine leere Liste senden, damit der Partner die Termine entfernt (wenn erreichbar).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var target = await db.PartnerCalendars.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (target == null) return NotFound();
        if (target.Enabled && target.LastPushAt != null && sync.ApiKeyOf(target) != null)
        {
            target.Enabled = false;
            await sync.SyncAsync(target, [], force: true, ct);
        }
        db.PartnerCalendars.Remove(target);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/api-key")]
    public async Task<IActionResult> SetKey(Guid id, KeyRequest req, CancellationToken ct)
    {
        var target = await db.PartnerCalendars.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (target == null) return NotFound();
        if (PartnerCalendarSync.CheckKeyFormat(req.ApiKey) is { } error) return BadRequest(new { error });
        await sync.SetApiKeyAsync(target, req.ApiKey, ct);
        await sync.SyncNowAsync(target, ct);
        return Ok(new { target.Status, target.LastError });
    }

    [HttpDelete("{id:guid}/api-key")]
    public async Task<IActionResult> RemoveKey(Guid id, CancellationToken ct)
    {
        var target = await db.PartnerCalendars.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (target == null) return NotFound();
        await sync.SetApiKeyAsync(target, null, ct);
        return NoContent();
    }

    /// <summary>Sofort abgleichen, auch ohne Änderung.</summary>
    [HttpPost("{id:guid}/sync")]
    public async Task<IActionResult> SyncNow(Guid id, CancellationToken ct)
    {
        var target = await db.PartnerCalendars.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (target == null) return NotFound();
        if (sync.ApiKeyOf(target) == null) return BadRequest(new { error = L.T("partnercalendar.key.missing") });
        await sync.SyncNowAsync(target, ct);
        return Ok(new { target.Status, target.LastError, target.LastCount });
    }
}
