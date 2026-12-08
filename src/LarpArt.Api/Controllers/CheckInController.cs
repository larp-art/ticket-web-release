using LarpArt.Api.Authorization;
using LarpArt.Application;
using System.Security.Claims;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/checkin")]
[Authorize]
[RegistrationInEvent]
public class CheckInController(AppDbContext db, IOfflineTokenService offlineTokenService, IConfiguration config,
    LarpArt.Application.IPermissionService permissions) : ControllerBase
{
    private const string CheckInRoles = "Admin,Registrar,CheckIn";

    private static readonly System.Text.Json.JsonSerializerOptions SnapshotJsonOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };

    [HttpGet("events")]
    [EventAccess(EventRights.CheckIn, GlobalRoles = CheckInRoles, Route = EventRoute.Any)]
    public async Task<IActionResult> GetEvents(CancellationToken ct)
    {
        var visible = await EventVisibility.IdsAsync(permissions, User, EventRights.CheckIn, CheckInRoles, ct);
        var events = await db.Events
            .Where(e => e.IsPublished && (visible == null || visible.Contains(e.Id)))
            .OrderByDescending(e => e.StartDate)
            .Select(e => new
            {
                e.ModuleConfigJson,
                e.Title,
                e.Slug,
                e.StartDate,
                e.EndDate,
                Counts = db.Registrations
                    .Where(r => r.EventId == e.Id && !r.IsDeleted)
                    .GroupBy(r => r.Status)
                    .Select(g => new { Status = g.Key, Count = g.Count() })
                    .ToList(),
            })
            .ToListAsync(ct);
        // Veranstaltungen mit abgeschaltetem Check-In erscheinen hier nicht
        return Ok(events.Where(e => EventModules.IsEnabled(e.ModuleConfigJson, EventModules.CheckIn))
            .Select(e => new { e.Title, e.Slug, e.StartDate, e.EndDate, e.Counts }));
    }

    [HttpGet("{slug}/participants")]
    [EventAccess(EventRights.CheckIn, GlobalRoles = CheckInRoles)]
    public async Task<IActionResult> GetParticipants(string slug, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var result = await GetParticipantDtosAsync(ev, ct);
        return Ok(result);
    }

    // Für das Schnellformular "Neue Anmeldung" in der Web-Check-In-Ansicht — dieselben
    // Kategorien wie im Offline-Snapshot (CategorySnapshotDto), nur ohne den Umweg über
    // das Snapshot-Datei-Format.
    [HttpGet("{slug}/categories")]
    [EventAccess(EventRights.CheckIn, GlobalRoles = CheckInRoles)]
    public async Task<IActionResult> GetCategories(string slug, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var categories = ev.ParticipantCategories
            .Select(c => new CategorySnapshotDto(c.Id, c.Name, c.Price))
            .ToList();
        return Ok(categories);
    }

    // Für die Web-Check-In-Ansicht: welche Zusatzrechte hat DIESER Nutzer für dieses Event.
    // Admin/Registrar sehen immer true, unabhängig vom Event — die beiden Schalter in der
    // Check-In-Konfiguration wirken bewusst nur auf reine CheckIn-Rollen-Accounts.
    [HttpGet("{slug}/config")]
    [EventAccess(EventRights.CheckIn, GlobalRoles = CheckInRoles)]
    public async Task<IActionResult> GetConfig(string slug, CancellationToken ct)
    {
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var isCheckInOnly = await IsCheckInOnlyAsync(ev, ct);
        return Ok(new
        {
            CheckInCanCreateTickets = !isCheckInOnly || ev.CheckInCanCreateTickets,
            CheckInCanEditTickets = !isCheckInOnly || ev.CheckInCanEditTickets,
        });
    }

    // Snapshot für die Offline-Check-In-App: Teilnehmerliste + signiertes Offline-Token in einem Rutsch.
    // Bewusst KEIN AuthenticationSchemes-Override — nur ein bereits online authentifizierter Nutzer
    // darf einen neuen Snapshot/Offline-Token ausstellen, sonst könnte ein Offline-Token sich selbst verlängern.
    [HttpGet("{slug}/snapshot")]
    [EventAccess(EventRights.CheckIn, GlobalRoles = CheckInRoles)]
    public async Task<IActionResult> GetSnapshot(string slug, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var exportedAt = DateTime.UtcNow;
        var participants = await GetParticipantDtosAsync(ev, ct);
        var categories = ev.ParticipantCategories
            .Select(c => new CategorySnapshotDto(c.Id, c.Name, c.Price))
            .ToList();

        // NICHT Request.Scheme/Request.Host verwenden: hinter Traefik/nginx terminiert TLS
        // vor Kestrel, ohne ForwardedHeaders-Middleware meldet Kestrel die interne (Docker-)
        // Verbindung als "http" statt "https" — die Offline-App würde dann beim Sync auf
        // http:// landen, per Redirect auf https:// umgeleitet und dabei POST zu GET
        // degradiert (405 Method Not Allowed). Derselbe SiteUrl-Mechanismus wie für
        // E-Mail-Links (BuildUrlsAsync) verwenden, der genau deshalb schon so gebaut ist.
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);

        // Gleiche Auflösung wie GetConfig: Admin/Registrar bekommen immer true, egal was im
        // Event steht — die Schalter wirken nur auf reine CheckIn-Rollen-Accounts.
        var isCheckInOnly = await IsCheckInOnlyAsync(ev, ct);

        var snapshot = new
        {
            Manifest = new
            {
                EventSlug = ev.Slug,
                EventTitle = ev.Title,
                ExportedAt = exportedAt,
                ExpiresAt = exportedAt.AddDays(7),
                ApiBaseUrl = siteUrl,
                CheckInCanCreateTickets = !isCheckInOnly || ev.CheckInCanCreateTickets,
                CheckInCanEditTickets = !isCheckInOnly || ev.CheckInCanEditTickets,
            },
            OfflineToken = offlineTokenService.IssueOfflineToken(User),
            Participants = participants,
            Categories = categories,
        };

        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(snapshot, SnapshotJsonOptions);
        return File(bytes, "application/json", $"{slug}-{exportedAt:yyyyMMdd}.checkin-snapshot.json");
    }

    // Nur Check-In-Personal, also weder eine verwaltende Rolle noch die Freigabe "Tickets" in dieser Veranstaltung
    private async Task<bool> IsCheckInOnlyAsync(Event ev, CancellationToken ct) =>
        !User.IsInRole("Admin") && !User.IsInRole("Registrar")
        && !(await permissions.EventRightsAsync(User, ev.Id, ct)).HasFlag(EventRights.Tickets);

    private async Task<List<ParticipantSnapshotDto>> GetParticipantDtosAsync(Event ev, CancellationToken ct)
    {
        // Bewusst kein Status-Filter mehr (früher nur Confirmed/Paid/PartialPayment) — die
        // Web-Check-In-Ansicht und die Offline-App sollen auf Wunsch auch nicht bestätigte
        // und stornierte Anmeldungen anzeigen können. Filterung nach Status passiert clientseitig
        // (Checkbox "Auch nicht bestätigte & stornierte anzeigen"); der Check-In-Button bleibt
        // ohnehin für alles außer "Paid" serverseitig gesperrt (siehe CheckIn-Aktion).
        var registrations = await db.Registrations
            .Where(r => r.EventId == ev.Id && !r.IsDeleted)
            .OrderBy(r => r.TicketNumber)
            .ToListAsync(ct);

        var categories = ev.ParticipantCategories.ToDictionary(c => c.Id, c => c);
        // Zugangscode (Schlüssel zu "Meine Buchung") nur mit dem Recht "Zugangscode sehen" — am Einlass wird er nicht gebraucht
        var showCryptCode = await CryptCodeAccess.CanSeeAsync(User, permissions, ev.Id, ct);
        // Nachgebuchte Zusatzbuchungen je Anmeldung — für den Endpreis wie in Ticketverwaltung und "Meine Buchung"
        var regIds = registrations.Select(r => r.Id).ToList();
        var selfService = (await db.RegistrationAddons
                .Where(ra => regIds.Contains(ra.RegistrationId) && ra.Status == "Booked")
                .Select(ra => new { ra.RegistrationId, ra.AdditionalBookingId })
                .ToListAsync(ct))
            .ToLookup(x => x.RegistrationId, x => x.AdditionalBookingId);

        return registrations.Select(r =>
        {
            var category = categories.GetValueOrDefault(r.ParticipantCategoryId);
            var priceItems = RegistrationPricing.BuildPriceItems(r, ev, selfService[r.Id]);
            return new ParticipantSnapshotDto(
                r.Id, r.TicketNumber, r.FirstName, r.LastName, r.Email,
                r.ParticipantCategoryId, category?.Name ?? "—",
                r.Status, showCryptCode ? r.CryptCode : "", r.CheckedIn, r.CheckedInAt,
                r.Address, r.BirthDate, r.ImportantInfo, r.AssignedRoom, r.AssignedGroup, r.PaidAmount,
                r.CharacterName,
                category?.HasOnSitePaymentSurcharge == true && EventModules.CashSurchargeOn(ev) ? category.OnSitePaymentSurchargeAmount : null,
                PriceStages.TicketPrice(r, ev, category, PriceStages.Today()).Price,
                ev.HasDeposit ? (category?.DepositAmount ?? ev.UniformDepositAmount) : null,
                TicketCode.Encode(r.CheckInToken),
                r.CheckedOut, r.CheckedOutAt,
                r.PaidDeposit, r.DepositReturned,
                priceItems.Sum(p => p.Price), priceItems, r.PaidSurcharge
            );
        }).ToList();
    }

    [HttpPost("{slug}/participants/{id}/checkin")]
    // Zusätzlich zum normalen Login akzeptiert dieser eine Endpunkt auch das separat signierte
    // Offline-Token (siehe IOfflineTokenService) — der einzige Schreibpfad, den die Offline-
    // Check-In-App gegen die Produktiv-API auslöst.
    [EventAccess(EventRights.CheckIn, AuthenticationSchemes = "Bearer,Offline", GlobalRoles = CheckInRoles)]
    public async Task<IActionResult> CheckIn(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        if (reg == null || reg.Event?.Slug != slug) return NotFound();

        // Nicht eingecheckt oder abgereist (Wiederkehr) → einchecken
        if (!reg.CheckedIn || reg.CheckedOut)
        {
            // Check-In erst nach Bezahlung — verhindert Einlass ohne bezahltes Ticket,
            // egal ob online über die Web-Ansicht oder offline über den Türrechner
            // (Offline-App vertraut lokal nie ihrem eigenen Zustand, sondern dem, was
            // der Server hier zurückmeldet).
            if (reg.Status != "Paid")
            {
                var notPaid = L.T("checkin.ticket.notPaidShort");
                LogWebOperation(reg, "CheckIn", "Rejected", "NotPaid", notPaid);
                await db.SaveChangesAsync(ct);
                return Conflict(new { error = notPaid });
            }

            reg.CheckedIn = true;
            reg.CheckedInAt = DateTime.UtcNow;
            reg.CheckedOut = false;
            reg.CheckedOutAt = null;
            LogWebOperation(reg, "CheckIn", "Applied");
            await db.SaveChangesAsync(ct);
        }
        else
        {
            LogWebOperation(reg, "CheckIn", "Duplicate");
            await db.SaveChangesAsync(ct);
        }

        return Ok(new { reg.CheckedIn, reg.CheckedInAt, reg.Status });
    }

    // Regulär auschecken (Abreise) in der Web-Ansicht — wie in der App darf das, wer einchecken darf.
    // Eine an der Tür kassierte Kaution wird dabei abgerechnet.
    [HttpPost("{slug}/participants/{id}/checkout")]
    [EventAccess(EventRights.CheckIn, GlobalRoles = CheckInRoles)]
    public async Task<IActionResult> CheckOut(string slug, Guid id, [FromBody] WebCheckOutRequest request, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        if (reg == null || reg.Event?.Slug != slug) return NotFound();
        if (!reg.CheckedIn || reg.CheckedOut)
        {
            var (code, message) = reg.CheckedOut
                ? ("AlreadyCheckedOut", L.T("checkin.ticket.alreadyCheckedOut"))
                : ("NotCheckedIn", L.T("checkin.ticket.notCheckedIn"));
            LogWebOperation(reg, "CheckOut", "Rejected", code, message);
            await db.SaveChangesAsync(ct);
            return Conflict(new { error = message });
        }

        var note = string.IsNullOrWhiteSpace(request.DepositNote) ? null : request.DepositNote.Trim();
        var depositHeld = CheckInSyncService.DepositHeld(reg);
        if (CheckInSyncService.DepositReturnError(depositHeld, request.DepositReturned, note) is { } error)
        {
            LogWebOperation(reg, "CheckOut", "Rejected", "BadRequest", error);
            await db.SaveChangesAsync(ct);
            return BadRequest(new { error });
        }

        reg.CheckedOut = true;
        reg.CheckedOutAt = DateTime.UtcNow;
        if (depositHeld > 0)
        {
            reg.DepositReturned = request.DepositReturned;
            reg.DepositNote = note;
        }
        LogWebOperation(reg, "CheckOut", "Applied",
            payload: depositHeld > 0 ? new { depositReturned = request.DepositReturned ?? 0, depositNote = note } : null);
        await db.SaveChangesAsync(ct);

        return Ok(new { reg.CheckedOut, reg.CheckedOutAt, reg.DepositReturned });
    }

    [HttpDelete("{slug}/participants/{id}/checkin")]
    // Siehe CheckIn: zusätzlich zum normalen Login auch per Offline-Token nutzbar
    // (Auschecken/Korrektur eines versehentlichen Check-Ins soll auch offline möglich sein).
    [EventAccess(EventRights.Tickets, AuthenticationSchemes = "Bearer,Offline", GlobalRoles = "Admin,Registrar")]
    public async Task<IActionResult> UndoCheckIn(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        if (reg == null || reg.Event?.Slug != slug) return NotFound();

        if (reg.CheckedIn)
        {
            reg.CheckedIn = false;
            reg.CheckedInAt = null;
            reg.CheckedOut = false;
            reg.CheckedOutAt = null;
            LogWebOperation(reg, "UndoCheckIn", "Applied");
        }
        else
            LogWebOperation(reg, "UndoCheckIn", "Duplicate");
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    // Vorgang der Web-Ansicht ins Protokoll der Check-In-App schreiben (Gerät „Weboberfläche“). Gespeichert wird mit
    // dem folgenden SaveChanges des Aufrufers.
    private void LogWebOperation(Registration reg, string type, string result, string? code = null, string? message = null, object? payload = null)
    {
        var now = DateTime.UtcNow;
        db.CheckInOperations.Add(new CheckInOperation
        {
            Id = Guid.NewGuid(),
            EventId = reg.EventId,
            RegistrationId = reg.Id,
            DeviceId = CheckInOperation.WebDeviceId,
            UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : Guid.Empty,
            Type = type,
            PayloadJson = payload == null ? "{}" : System.Text.Json.JsonSerializer.Serialize(payload),
            ClientTime = now,
            ReceivedAt = now,
            Result = result,
            Code = code,
            Message = message,
        });
    }
}

public record ParticipantSnapshotDto(
    Guid Id,
    int? TicketNumber,
    string FirstName,
    string LastName,
    string Email,
    Guid ParticipantCategoryId,
    string Category,
    string Status,
    string CryptCode,
    bool CheckedIn,
    DateTime? CheckedInAt,
    string Address,
    DateTime BirthDate,
    string? ImportantInfo,
    string? AssignedRoom,
    string? AssignedGroup,
    decimal? PaidAmount,
    string? CharacterName,
    decimal? OnSitePaymentSurchargeAmount,
    decimal? CategoryPrice,
    decimal? DepositAmount,
    // Ticketkennung (QR-Code/Strichcode) — die Web-Suche nimmt damit auch gescannte Codes an
    string? CheckInCode = null,
    // Abreise (Auschecken in der Check-In-App)
    bool CheckedOut = false,
    DateTime? CheckedOutAt = null,
    // An der Tür kassierte Kaution und was davon beim Auschecken zurückging
    decimal? PaidDeposit = null,
    decimal? DepositReturned = null,
    // Endpreis ohne Zuschlag/Kaution (Ticket + Zusatzbuchungen, auch nachgebuchte − Rabatt + Spätzahlerzuschlag) und seine Zeilen,
    // dazu der schon an der Tür kassierte Zuschlag. Ältere App-Versionen ignorieren die Felder.
    decimal? TotalPrice = null,
    List<PriceItem>? PriceItems = null,
    decimal? PaidSurcharge = null
);

public record WebCheckOutRequest(decimal? DepositReturned, string? DepositNote);

public record CategorySnapshotDto(Guid Id, string Name, decimal? Price);
