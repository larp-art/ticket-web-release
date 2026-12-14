using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LarpArt.Api.Authorization;
using LarpArt.Api.Plugins;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

// Check-In-App (API v2) — läuft neben der alten Check-In-API (CheckInController), bis die
// Offline-App abgelöst ist. Ablauf aus Sicht der App:
//   1. Login wie auf der Webseite (POST /api/auth/login) → normales JWT
//   2. Gerät für eine Veranstaltung einrichten (POST …/devices) → Geräte-Id + Geheimnis
//   3. Sitzung je Person auf dem Gerät (POST …/sessions) → Rechte; deckt Offline-Arbeit 7 Tage ab
//   4. Snapshot laden, danach nur Änderungen (Cursor); Aktionen als Operationen hochladen
// Alle Endpunkte außer 2 verlangen den Header "X-CheckIn-Device: {id}.{geheimnis}".
[ApiController]
[Route("api/checkin/v2")]
[Authorize]
public class CheckInV2Controller(
    AppDbContext db,
    CheckInSyncService sync,
    UserManager<ApplicationUser> userManager,
    IConfiguration config) : ControllerBase
{
    public const string DeviceHeader = "X-CheckIn-Device";
    private const int MaxOperationsPerBatch = 500;
    // Cursor älter als das: App muss den Snapshot neu laden (Änderungsprotokoll wird nach 10 Tagen aufgeräumt)
    private static readonly TimeSpan CursorMaxAge = TimeSpan.FromDays(8);
    private static readonly TimeSpan ChangeRetention = TimeSpan.FromDays(10);

    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // Versionsvertrag für die App (ohne Anmeldung): Vertragsnummer und kleinste angenommene App-Version, siehe CheckInApiContract
    [AllowAnonymous]
    [HttpGet("contract")]
    public IActionResult GetContract() => Ok(new
    {
        version = CheckInApiContract.Version,
        minAppVersion = CheckInApiContract.MinAppVersion,
        serverVersion = CheckInApiContract.ServerVersion,
    });

    // Nur aktuelle, veröffentlichte Veranstaltungen, in denen die Person mindestens eine Ticketart einchecken darf.
    // Debug-Haken der App (all): Admins sehen zum Testen auch Entwürfe und vergangene Veranstaltungen.
    [HttpGet("events")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp", Route = EventRoute.Any)]
    public async Task<IActionResult> GetEvents([FromQuery] bool all, CancellationToken ct)
    {
        if (all && !MayUseAllEvents()) return AllEventsDenied();
        var events = await SelectableEvents(all).OrderBy(e => e.StartDate).ToListAsync(ct);
        var result = new List<object>();
        foreach (var e in events)
            if (EventModules.On(e, EventModules.CheckIn) && await HasCheckInRightAsync(e, ct)) result.Add(new { e.Id, e.Slug, e.Title, e.StartDate, e.EndDate });
        return Ok(result);
    }

    private IQueryable<Event> CurrentEvents()
    {
        var since = DateTime.UtcNow.AddDays(-30);
        return db.Events.Include(e => e.ParticipantCategories).Where(e => e.IsPublished && e.EndDate >= since);
    }

    private IQueryable<Event> SelectableEvents(bool all) =>
        all ? db.Events.Include(e => e.ParticipantCategories) : CurrentEvents();

    // Nur mit dem normalen Login eines Admins, nicht mit dem Check-In-Token eines Geräts
    private bool MayUseAllEvents() => User.IsInRole("Admin") && CheckInSecurity.DeviceOf(User) == null;

    private ObjectResult AllEventsDenied() =>
        StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("checkin.access.adminRequired"), code = "admin_required" });

    private async Task<bool> HasCheckInRightAsync(Event ev, CancellationToken ct) =>
        (await sync.GetRightsAsync(User, ev, ct)).Any(r => r.CheckIn);

    // Gerät einrichten und Personen anmelden geht nur mit dem normalen Login (Passwort), nicht mit einem Check-In-Token
    private IActionResult? RequirePasswordLogin() => CheckInSecurity.DeviceOf(User) == null ? null
        : StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("checkin.access.passwordLoginRequired"), code = "password_login_required" });

    [HttpPost("events/{slug}/devices")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    public async Task<IActionResult> RegisterDevice(string slug, [FromBody] RegisterDeviceRequest request, CancellationToken ct)
    {
        if (RequirePasswordLogin() is { } denied) return denied;
        if (request.AllEvents && !MayUseAllEvents()) return AllEventsDenied();
        var ev = await SelectableEvents(request.AllEvents).FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        if (!await HasCheckInRightAsync(ev, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("checkin.access.noEventRights"), code = "no_event_rights" });
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100) return BadRequest(new { error = L.T("checkin.device.nameRequired") });

        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var device = new CheckInDevice { EventId = ev.Id, Name = name, SecretHash = Hash(secret), CreatedByUserId = CurrentUserId };
        db.CheckInDevices.Add(device);
        await db.SaveChangesAsync(ct);
        return Ok(new { DeviceId = device.Id, DeviceSecret = secret, EventId = ev.Id, ev.Slug, ev.Title });
    }

    // Anmeldung der aktuellen Person auf dem Gerät. Die App merkt sich die Rechte für den Offline-Betrieb
    // und erlaubt den Wechsel per PIN, solange die Sitzung läuft.
    // Antwort: Check-In-Token (statt des Web-Logins, das die App verwirft) und Sitzungsschlüssel zum Signieren der Aktionen.
    [HttpPost("events/{slug}/sessions")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    public async Task<IActionResult> StartSession(string slug, CancellationToken ct)
    {
        if (RequirePasswordLogin() is { } denied) return denied;
        var (ev, device, error) = await LoadDeviceAsync(slug, requireDeviceToken: false, ct);
        if (error != null) return error;
        var principal = await sync.LoadPrincipalAsync(CurrentUserId);
        var rights = await sync.GetRightsAsync(principal!, ev!, ct);
        if (!rights.Any(r => r.CheckIn))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("checkin.access.noEventRights"), code = "no_event_rights" });

        var session = new CheckInDeviceSession
        {
            DeviceId = device!.Id,
            UserId = CurrentUserId,
            ExpiresAt = DateTime.UtcNow + CheckInSyncService.SessionLifetime,
            SigningKey = CheckInSecurity.NewSigningKey(),
        };
        db.CheckInDeviceSessions.Add(session);
        await db.SaveChangesAsync(ct);

        var user = await userManager.FindByIdAsync(CurrentUserId.ToString());
        var roles = await userManager.GetRolesAsync(user!);
        return Ok(new
        {
            SessionId = session.Id,
            session.ExpiresAt,
            Token = CheckInSecurity.IssueToken(user!, roles, device.Id, session.ExpiresAt, config),
            session.SigningKey,
            User = new { user!.Id, user.Email, Name = $"{user.FirstName} {user.LastName}".Trim() },
            CanResolveConflicts = await sync.CanResolveConflictsAsync(principal!, ev!.Id, ct),
            CanManageDevice = await sync.CanManageDeviceAsync(principal!, ev.Id, ct),
            Categories = rights,
        });
    }

    [HttpGet("events/{slug}/snapshot")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    public async Task<IActionResult> GetSnapshot(string slug, CancellationToken ct)
    {
        var (ev, _, error) = await LoadDeviceAsync(slug, requireDeviceToken: true, ct);
        if (error != null) return error;

        // Cursor VOR dem Lesen bestimmen: alles, was dabei noch nicht sichtbar ist, liegt zeitlich danach
        var cursor = await CurrentCursorAsync(ct);
        var regs = await db.Registrations.AsNoTracking()
            .Where(r => r.EventId == ev!.Id && !r.IsDeleted)
            .OrderBy(r => r.TicketNumber)
            .ToListAsync(ct);
        return Ok(new
        {
            Cursor = cursor,
            ServerTime = DateTime.UtcNow,
            Event = CheckInSyncService.ToEventMeta(ev!, await sync.OccupiedAsync(ev!.Id, ct)),
            Registrations = await sync.ToDtosAsync(ev!, regs, ct),
        });
    }

    [HttpGet("events/{slug}/changes")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    public async Task<IActionResult> GetChanges(string slug, [FromQuery] string cursor, CancellationToken ct)
    {
        var (ev, _, error) = await LoadDeviceAsync(slug, requireDeviceToken: true, ct);
        if (error != null) return error;
        if (!TryParseCursor(cursor, out var sinceTx, out var issuedAt) || DateTime.UtcNow - issuedAt > CursorMaxAge)
            return StatusCode(StatusCodes.Status410Gone, new { error = L.T("checkin.sync.snapshotRequired"), code = "snapshot_required" });

        if (Random.Shared.Next(50) == 0)
            await db.CheckInChanges.Where(c => c.ChangedAt < DateTime.UtcNow - ChangeRetention).ExecuteDeleteAsync(ct);

        var newCursor = await CurrentCursorAsync(ct);
        var ids = await db.CheckInChanges
            .Where(c => c.EventId == ev!.Id && c.TxId >= sinceTx)
            .Select(c => c.RegistrationId)
            .Distinct()
            .ToListAsync(ct);
        var regs = await db.Registrations.AsNoTracking().Where(r => ids.Contains(r.Id) && r.EventId == ev!.Id).ToListAsync(ct);
        var dtos = await sync.ToDtosAsync(ev!, regs, ct);
        // Endgültig gelöschte oder in eine andere Veranstaltung verschobene Anmeldungen
        var gone = ids.Except(regs.Select(r => r.Id)).ToList();

        return Ok(new
        {
            Cursor = newCursor,
            ServerTime = DateTime.UtcNow,
            Event = CheckInSyncService.ToEventMeta(ev!, await sync.OccupiedAsync(ev!.Id, ct)),
            Registrations = dtos,
            Removed = gone,
        });
    }

    // Wegweiser für die App: Karten der Spielerverteilung und Platz je Anmeldung (Services/CheckInWayfinding). Nur wenn an der
    // Veranstaltung eingeschaltet (sonst 404 wayfinding_off). Mit If-None-Match: 304, solange sich nichts geändert hat.
    [HttpGet("events/{slug}/wayfinding")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    public async Task<IActionResult> GetWayfinding(string slug, CancellationToken ct)
    {
        var (ev, _, error) = await LoadDeviceAsync(slug, requireDeviceToken: true, ct);
        if (error != null) return error;
        if (!ev!.CheckInMapApp) return NotFound(new { error = L.T("checkin.wayfinding.off"), code = "wayfinding_off" });

        var body = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(await CheckInWayfinding.LoadAsync(db, ev.Id, ct,
            HttpContext.RequestServices.GetRequiredService<DetailPlanOverlays>(), slug), CheckInWayfinding.Json);
        var etag = CheckInWayfinding.ETagOf(body);
        Response.Headers.ETag = etag;
        Response.Headers.CacheControl = "no-cache";
        if (Request.Headers.IfNoneMatch.ToString() == etag) return StatusCode(StatusCodes.Status304NotModified);
        return File(body, "application/json");
    }

    [HttpPost("events/{slug}/operations")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    public async Task<IActionResult> PostOperations(string slug, [FromBody] OperationBatchRequest request, CancellationToken ct)
    {
        var (ev, device, error) = await LoadDeviceAsync(slug, requireDeviceToken: true, ct);
        if (error != null) return error;
        if (request.Operations == null || request.Operations.Count == 0) return Ok(new { Results = Array.Empty<object>() });
        if (request.Operations.Count > MaxOperationsPerBatch)
            return BadRequest(new { error = L.T("checkin.sync.tooManyOperations", ("max", MaxOperationsPerBatch)) });

        // Reihenfolge der App beibehalten — spätere Aktionen bauen auf früheren auf
        var results = new List<OperationResultDto>();
        foreach (var op in request.Operations)
            results.Add(await sync.ApplyAsync(ev!, device!, op, CurrentUserId, ct));
        return Ok(new { Results = results });
    }

    [HttpGet("events/{slug}/conflicts")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    [EventAccess(EventRights.Admin, GlobalPolicy = "CheckInConflicts")]
    public async Task<IActionResult> GetConflicts(string slug, [FromQuery] string? status, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        var query = db.CheckInConflicts.AsNoTracking().Where(c => c.EventId == ev.Id);
        if (!string.IsNullOrEmpty(status)) query = query.Where(c => c.Status == status);

        var list = await (
            from c in query
            join o in db.CheckInOperations on c.OperationId equals o.Id
            join d in db.CheckInDevices on o.DeviceId equals d.Id
            join r in db.Registrations on c.RegistrationId equals r.Id into regs
            from r in regs.DefaultIfEmpty()
            orderby c.CreatedAt
            select new
            {
                c.Id, c.Code, c.Message, c.Status, c.CreatedAt, c.ServerStateJson, c.ResolvedAt, c.ResolutionNote,
                Operation = new { o.Id, o.Type, o.PayloadJson, o.ClientTime, o.UserId, Device = d.Name },
                Registration = r == null ? null : new { r.Id, r.TicketNumber, r.FirstName, r.LastName, r.Status, r.CheckedIn },
            }).ToListAsync(ct);

        var users = await UserNamesAsync(list.Select(c => c.Operation.UserId), ct);
        return Ok(list.Select(c => new { c.Id, c.Code, c.Message, c.Status, c.CreatedAt, c.ServerStateJson, c.ResolvedAt, c.ResolutionNote,
            c.Operation, UserName = users.GetValueOrDefault(c.Operation.UserId), c.Registration }));
    }

    [HttpPost("events/{slug}/conflicts/{id:guid}/resolve")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    [EventAccess(EventRights.Admin, GlobalPolicy = "CheckInConflicts")]
    public async Task<IActionResult> ResolveConflict(string slug, Guid id, [FromBody] ResolveConflictRequest request, CancellationToken ct)
    {
        var ev = await db.Events.Include(e => e.ParticipantCategories).Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        var conflict = await db.CheckInConflicts.FirstOrDefaultAsync(c => c.Id == id && c.EventId == ev.Id, ct);
        if (conflict == null) return NotFound();
        if (conflict.Status != "Open") return Conflict(new { error = L.T("checkin.conflict.alreadyResolved") });
        if (request.Action is not ("apply" or "discard")) return BadRequest(new { error = L.T("checkin.conflict.invalidAction") });

        var problem = await sync.ResolveAsync(ev, conflict, request.Action == "apply", CurrentUserId, request.Note, ct);
        if (problem != null) return UnprocessableEntity(new { error = problem });
        return NoContent();
    }

    [HttpGet("events/{slug}/devices")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    [EventAccess(EventRights.Admin, GlobalPolicy = "CheckInConflicts")]
    public async Task<IActionResult> GetDevices(string slug, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        var devices = await db.CheckInDevices.AsNoTracking().Where(d => d.EventId == ev.Id).OrderBy(d => d.CreatedAt).ToListAsync(ct);
        var deviceIds = devices.Select(d => d.Id).ToList();
        var sessions = await db.CheckInDeviceSessions.AsNoTracking().Where(s => deviceIds.Contains(s.DeviceId)).ToListAsync(ct);
        var opStats = await db.CheckInOperations.AsNoTracking().Where(o => deviceIds.Contains(o.DeviceId))
            .GroupBy(o => new { o.DeviceId, o.Result })
            .Select(g => new { g.Key.DeviceId, g.Key.Result, Count = g.Count() })
            .ToListAsync(ct);
        var names = await UserNamesAsync(devices.Select(d => d.CreatedByUserId).Concat(sessions.Select(s => s.UserId)), ct);

        return Ok(devices.Select(d => new
        {
            d.Id, d.Name, d.CreatedAt, d.LastSeenAt, d.RevokedAt,
            CreatedBy = names.GetValueOrDefault(d.CreatedByUserId),
            // Wer auf dem Gerät angemeldet war, jeweils mit der letzten Sitzung
            Users = sessions.Where(s => s.DeviceId == d.Id).GroupBy(s => s.UserId)
                .Select(g => new { Name = names.GetValueOrDefault(g.Key), LastSessionAt = g.Max(s => s.IssuedAt) })
                .OrderByDescending(u => u.LastSessionAt).ToList(),
            Operations = opStats.Where(s => s.DeviceId == d.Id).Sum(s => s.Count),
            Conflicts = opStats.Where(s => s.DeviceId == d.Id && s.Result == "Conflict").Sum(s => s.Count),
            Rejected = opStats.Where(s => s.DeviceId == d.Id && s.Result == "Rejected").Sum(s => s.Count),
        }));
    }

    // Protokoll: wer hat auf welchem Gerät was getan (neueste zuerst). Vorgänge der Web-Ansicht haben kein Gerät
    // (CheckInOperation.WebDeviceId), Device ist dann null.
    [HttpGet("events/{slug}/operations")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    [EventAccess(EventRights.Admin, GlobalPolicy = "CheckInConflicts")]
    public async Task<IActionResult> GetOperations(string slug, [FromQuery] int limit = 200, CancellationToken ct = default)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        limit = Math.Clamp(limit, 1, 1000);
        var ops = await (
            from o in db.CheckInOperations.AsNoTracking().Where(o => o.EventId == ev.Id)
            join d in db.CheckInDevices on o.DeviceId equals d.Id into devs
            from d in devs.DefaultIfEmpty()
            join r in db.Registrations on o.RegistrationId equals r.Id into regs
            from r in regs.DefaultIfEmpty()
            orderby o.ReceivedAt descending
            select new
            {
                o.Id, o.Type, o.Result, o.Code, o.Message, o.Offline, o.ClientTime, o.ReceivedAt, o.UserId, o.UploadedByUserId, o.PayloadJson,
                Device = d == null ? null : d.Name,
                Registration = r == null ? null : new { r.Id, r.TicketNumber, r.FirstName, r.LastName },
            }).Take(limit).ToListAsync(ct);
        var names = await UserNamesAsync(ops.Select(o => o.UserId).Concat(ops.Where(o => o.UploadedByUserId != null).Select(o => o.UploadedByUserId!.Value)), ct);
        return Ok(ops.Select(o => new
        {
            o.Id, o.Type, o.Result, o.Code, o.Message, o.Offline, o.ClientTime, o.ReceivedAt, o.PayloadJson, o.Device, o.Registration,
            // Abgelehnte Aktionen (z.B. ohne gültige Signatur) nennen keinen Urheber — die Angabe stammt dann nur vom Gerät
            UserName = o.Result == "Rejected" && o.Code is "NoSession" or "BadSignature" ? null : names.GetValueOrDefault(o.UserId),
            UploadedBy = o.UploadedByUserId is { } up && up != o.UserId ? names.GetValueOrDefault(up) : null,
        }));
    }

    private async Task<Dictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.Where(u => list.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => $"{u.FirstName} {u.LastName}".Trim() is { Length: > 0 } n ? n : u.Email ?? "", ct);
    }

    // Gerät sperren (verloren, gestohlen): danach nimmt der Server von ihm nichts mehr an.
    // Dürfen: Check-In-Leitung (Konflikte lösen), Check-In-Key-User oder wer das Gerät eingerichtet hat.
    [HttpDelete("events/{slug}/devices/{id:guid}")]
    [EventAccess(EventRights.CheckIn, GlobalPolicy = "CheckInApp")]
    public async Task<IActionResult> RevokeDevice(string slug, Guid id, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        var device = await db.CheckInDevices.FirstOrDefaultAsync(d => d.Id == id && d.EventId == ev.Id, ct);
        if (device == null) return NotFound();
        if (device.CreatedByUserId != CurrentUserId && !await sync.CanResolveConflictsAsync(User, ev.Id, ct)
            && !await sync.CanManageDeviceAsync(User, ev.Id, ct))
            return Forbid();
        device.RevokedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Hilfen ───────────────────────────────────────────────────────────────

    // requireDeviceToken: Daten und Aktionen nur mit dem Check-In-Token genau dieses Geräts (nicht mit einem Web-Login)
    private async Task<(Event? Event, CheckInDevice? Device, IActionResult? Error)> LoadDeviceAsync(string slug, bool requireDeviceToken, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return (null, null, NotFound());

        var header = Request.Headers[DeviceHeader].ToString();
        var dot = header.IndexOf('.');
        if (dot <= 0 || !Guid.TryParse(header[..dot], out var deviceId))
            return (null, null, Unauthorized(new { error = L.T("checkin.device.notSignedIn"), code = "device_required" }));

        var device = await db.CheckInDevices.FirstOrDefaultAsync(d => d.Id == deviceId, ct);
        if (device == null || device.EventId != ev.Id
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(device.SecretHash), Encoding.ASCII.GetBytes(Hash(header[(dot + 1)..]))))
            return (null, null, Unauthorized(new { error = L.T("checkin.device.unknown"), code = "device_invalid" }));
        if (device.RevokedAt != null)
            return (null, null, Unauthorized(new { error = L.T("checkin.device.revoked"), code = "device_revoked" }));
        var tokenDevice = CheckInSecurity.DeviceOf(User);
        if (tokenDevice != null ? tokenDevice != device.Id : requireDeviceToken)
            return (null, null, Unauthorized(new { error = L.T("checkin.device.sessionRequired"), code = "session_required" }));

        if (device.LastSeenAt == null || DateTime.UtcNow - device.LastSeenAt > TimeSpan.FromMinutes(1))
        {
            device.LastSeenAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        return (ev, device, null);
    }

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    // Cursor = kleinste noch laufende Transaktionsnummer + Ausstellungszeit (siehe CheckInChange)
    private async Task<string> CurrentCursorAsync(CancellationToken ct)
    {
        var xmin = await db.Database
            .SqlQueryRaw<long>("SELECT pg_snapshot_xmin(pg_current_snapshot())::text::bigint AS \"Value\"")
            .SingleAsync(ct);
        return $"{xmin}.{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
    }

    private static bool TryParseCursor(string? cursor, out long txId, out DateTime issuedAt)
    {
        txId = 0;
        issuedAt = default;
        var parts = cursor?.Split('.');
        if (parts is not { Length: 2 } || !long.TryParse(parts[0], out txId) || !long.TryParse(parts[1], out var unix)) return false;
        issuedAt = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
        return true;
    }
}

public record RegisterDeviceRequest(string? Name, bool AllEvents = false);
public record OperationBatchRequest(List<OperationDto>? Operations);
public record ResolveConflictRequest(string Action, string? Note);
