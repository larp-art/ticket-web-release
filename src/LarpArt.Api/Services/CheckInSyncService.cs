using System.Security.Claims;
using System.Text.Json;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// Regeln der Check-In-App (API v2): Rechte je Ticketart, Snapshot/Änderungen als DTOs und das
// Anwenden hochgeladener Operationen inklusive Konflikterkennung. Konflikte entstehen nur bei
// Offline-Operationen — online ausgeführte Aktionen werden bei einem Problem sofort abgelehnt,
// damit der Helfer am Einlass es direkt sieht.
public class CheckInSyncService(
    AppDbContext db,
    IPermissionService permissions,
    UserManager<ApplicationUser> userManager,
    RegistrationMailer mailer)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Toleranz für abweichende Geräteuhren bei der Prüfung "lag die Aktion in einer Sitzung?"
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(7);

    public static readonly string[] EditableFields =
        ["firstName", "lastName", "email", "importantInfo", "assignedRoom", "assignedGroup", "characterName", "participantCategoryId"];

    // ── Rechte ───────────────────────────────────────────────────────────────

    // Prinzipal mit den AKTUELLEN Rollen aus der Datenbank — Rechte gelten immer im jetzigen Stand,
    // auch für Operationen, die tagelang offline auf dem Gerät lagen.
    public async Task<ClaimsPrincipal?> LoadPrincipalAsync(Guid userId)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user == null || (user.LockoutEnd.HasValue && user.LockoutEnd > DateTimeOffset.UtcNow)) return null;
        var roles = await userManager.GetRolesAsync(user);
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Email, user.Email ?? "") };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "CheckInV2"));
    }

    // Jeweils mit einer Rolle für alle Veranstaltungen oder per Freigabe: "Check-In" für die App, Eventadmins leiten den Check-In
    public Task<bool> CanUseAppAsync(ClaimsPrincipal user, Guid eventId, CancellationToken ct) =>
        CanAsync(user, ModulePermission.CheckInApp, eventId, EventRights.CheckIn, ct);

    public Task<bool> CanResolveConflictsAsync(ClaimsPrincipal user, Guid eventId, CancellationToken ct) =>
        CanAsync(user, ModulePermission.CheckInConflicts, eventId, EventRights.Admin, ct);

    public Task<bool> CanManageDeviceAsync(ClaimsPrincipal user, Guid eventId, CancellationToken ct) =>
        CanAsync(user, ModulePermission.CheckInDevice, eventId, EventRights.Admin, ct);

    private async Task<bool> CanAsync(ClaimsPrincipal user, ModulePermission module, Guid eventId, EventRights right, CancellationToken ct) =>
        permissions.IsAdmin(user) || await permissions.HasModuleAsync(user, module, ct)
        || (await permissions.EventRightsAsync(user, eventId, ct)).HasFlag(right);

    // Einchecken (inkl. Bezahlen an der Tür) = Recht "Einchecken" der Ticketart. Bearbeiten und Neuanmeldung:
    // wer die Ticketart ohnehin verwalten darf (Bestätigen), oder Check-In-Personal, wenn die Veranstaltung
    // es in der Kachel "Check-In" erlaubt.
    public async Task<List<CategoryRights>> GetRightsAsync(ClaimsPrincipal user, Event ev, CancellationToken ct)
    {
        var result = new List<CategoryRights>();
        foreach (var cat in ev.ParticipantCategories)
        {
            var checkIn = await permissions.HasTicketPermissionAsync(user, cat.Id, TicketAction.CheckIn, ct);
            var manage = await permissions.HasTicketPermissionAsync(user, cat.Id, TicketAction.Confirm, ct);
            result.Add(new CategoryRights(cat.Id, checkIn,
                Edit: manage || (checkIn && ev.CheckInCanEditTickets),
                WalkIn: manage || (checkIn && ev.CheckInCanCreateTickets),
                Manage: manage));
        }
        return result;
    }

    // ── Snapshot / Änderungen ────────────────────────────────────────────────

    public static EventMetaDto ToEventMeta(Event ev, Dictionary<Guid, int> occupied) => new(
        ev.Id, ev.Slug, ev.Title, ev.StartDate, ev.EndDate, ev.MinAge, ev.TicketCodeFormat,
        ev.CheckInCanCreateTickets, ev.CheckInCanEditTickets, ev.HasDeposit, ev.UniformDepositAmount,
        ev.ParticipantCategories.OrderBy(c => c.SortOrder).Select(c => new CategoryMetaDto(
            c.Id, c.Name, c.Price ?? 0, c.Count, occupied.GetValueOrDefault(c.Id),
            c.HasOnSitePaymentSurcharge && EventModules.CashSurchargeOn(ev) ? c.OnSitePaymentSurchargeAmount ?? 0 : 0,
            ev.HasDeposit ? c.DepositAmount ?? ev.UniformDepositAmount ?? 0 : 0)).ToList(),
        ev.CheckInMapApp);

    public async Task<Dictionary<Guid, int>> OccupiedAsync(Guid eventId, CancellationToken ct) =>
        await db.Registrations
            .Where(r => r.EventId == eventId).Where(ApplicationEvents.OccupiesPlace(await ApplicationEvents.IsAsync(db, eventId, ct)))
            .GroupBy(r => r.ParticipantCategoryId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    public async Task<List<RegistrationDto>> ToDtosAsync(Event ev, List<Registration> regs, CancellationToken ct)
    {
        var ids = regs.Select(r => r.Id).ToList();
        var selfService = await db.RegistrationAddons
            .Where(ra => ids.Contains(ra.RegistrationId) && ra.Status == "Booked")
            .Select(ra => new { ra.RegistrationId, ra.AdditionalBookingId })
            .ToListAsync(ct);
        var addonsByReg = selfService.ToLookup(x => x.RegistrationId, x => x.AdditionalBookingId);
        return regs.Select(r => ToDto(r, ev, addonsByReg[r.Id])).ToList();
    }

    private static RegistrationDto ToDto(Registration r, Event ev, IEnumerable<Guid> selfServiceAddonIds) => new(
        r.Id, r.TicketNumber, TicketCode.Encode(r.CheckInToken), r.FirstName, r.LastName, r.Email, r.BirthDate,
        r.ParticipantCategoryId, r.Status, r.PaidAmount, r.CheckedIn, r.CheckedInAt,
        r.ImportantInfo, r.AssignedRoom, r.AssignedGroup, r.CharacterName,
        RegistrationPricing.BuildPriceItems(r, ev, selfServiceAddonIds).Sum(p => p.Price),
        r.IsDeleted, r.CheckedOut, r.CheckedOutAt, r.PaidDeposit, r.DepositReturned);

    private Task<List<Guid>> SelfServiceIdsAsync(Guid registrationId, CancellationToken ct) =>
        db.RegistrationAddons.Where(ra => ra.RegistrationId == registrationId && ra.Status == "Booked")
            .Select(ra => ra.AdditionalBookingId).ToListAsync(ct);

    // Erwarteter Gesamtbetrag beim Bezahlen an der Tür — wie MarkPaidAtCheckIn (Web-Check-In)
    public async Task<decimal> DoorAmountAsync(Registration reg, Event ev, bool waiveSurcharge, CancellationToken ct)
    {
        var selfServiceIds = await db.RegistrationAddons
            .Where(ra => ra.RegistrationId == reg.Id && ra.Status == "Booked")
            .Select(ra => ra.AdditionalBookingId)
            .ToListAsync(ct);
        return RegistrationPricing.BuildPriceItems(reg, ev, selfServiceIds).Sum(p => p.Price) + Extras(reg.ParticipantCategoryId, ev, waiveSurcharge);
    }

    private static decimal Extras(Guid categoryId, Event ev, bool waiveSurcharge)
    {
        var (surcharge, deposit) = ExtraParts(categoryId, ev, waiveSurcharge);
        return surcharge + deposit;
    }

    private static (decimal Surcharge, decimal Deposit) ExtraParts(Guid categoryId, Event ev, bool waiveSurcharge)
    {
        var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == categoryId);
        var surcharge = category?.HasOnSitePaymentSurcharge == true && EventModules.CashSurchargeOn(ev) && !waiveSurcharge ? category.OnSitePaymentSurchargeAmount ?? 0 : 0;
        var deposit = ev.HasDeposit ? category?.DepositAmount ?? ev.UniformDepositAmount ?? 0 : 0;
        return (surcharge, deposit);
    }

    // ── Operationen ──────────────────────────────────────────────────────────

    public async Task<OperationResultDto> ApplyAsync(Event ev, CheckInDevice device, OperationDto op, Guid uploadedBy, CancellationToken ct)
    {
        var stored = await db.CheckInOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == op.Id, ct);
        if (stored != null) return await ResultAsync(ev, stored.Id, stored.Result, stored.Code, stored.Message, stored.RegistrationId, ct);

        var outcome = await ProcessAsync(ev, device, op, force: false, ct);

        // Online-Aktionen werden nicht als Konflikt zurückgehalten, sondern sofort abgelehnt
        if (outcome.Result == "Conflict" && !op.Offline)
            outcome = outcome with { Result = "Rejected" };

        // Angewendete Änderungen sind bereits gespeichert; alles andere (abgelehnt, Konflikt) darf
        // nichts an der Anmeldung verändern — nur der Protokolleintrag kommt dazu.
        db.ChangeTracker.Clear();
        var record = new CheckInOperation
        {
            Id = op.Id,
            EventId = ev.Id,
            RegistrationId = op.RegistrationId,
            DeviceId = device.Id,
            UserId = op.UserId,
            UploadedByUserId = uploadedBy,
            Type = op.Type,
            PayloadJson = op.Data?.GetRawText() ?? "{}",
            Offline = op.Offline,
            ClientTime = op.ClientTime.ToUniversalTime(),
            Result = outcome.Result,
            Code = outcome.Code,
            Message = outcome.Message,
        };
        db.CheckInOperations.Add(record);
        if (outcome.Result == "Conflict")
        {
            db.CheckInConflicts.Add(new CheckInConflict
            {
                EventId = ev.Id,
                RegistrationId = op.RegistrationId,
                OperationId = op.Id,
                Code = outcome.Code ?? "Conflict",
                Message = outcome.Message ?? "",
                ServerStateJson = outcome.ServerState,
            });
        }

        try
        {
            await db.SaveChangesAsync(ct);
            await outcome.Tx!.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await outcome.Tx!.DisposeAsync();
            db.ChangeTracker.Clear();
            // Dieselbe Operation kam parallel ein zweites Mal — deren Ergebnis gilt
            var other = await db.CheckInOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == op.Id, ct);
            if (other == null) throw;
            return await ResultAsync(ev, other.Id, other.Result, other.Code, other.Message, other.RegistrationId, ct);
        }
        await outcome.Tx.DisposeAsync();

        if (outcome.AfterCommit != null) await outcome.AfterCommit(ct);
        db.ChangeTracker.Clear();
        return await ResultAsync(ev, op.Id, outcome.Result, outcome.Code, outcome.Message, op.RegistrationId, ct);
    }

    // Konflikt auflösen: "apply" wendet die zurückgehaltene Operation ohne die Konfliktprüfung an,
    // "discard" verwirft sie (der Stand auf dem Server bleibt).
    public async Task<string?> ResolveAsync(Event ev, CheckInConflict conflict, bool apply, Guid resolverId, string? note, CancellationToken ct)
    {
        var record = await db.CheckInOperations.FirstAsync(o => o.Id == conflict.OperationId, ct);
        if (apply)
        {
            var op = new OperationDto(record.Id, record.UserId, record.Type, record.RegistrationId, record.ClientTime, true,
                JsonDocument.Parse(record.PayloadJson).RootElement);
            var device = await db.CheckInDevices.FirstAsync(d => d.Id == record.DeviceId, ct);
            var outcome = await ProcessAsync(ev, device, op, force: true, ct);
            if (outcome.Result is "Rejected")
            {
                await outcome.Tx!.DisposeAsync();
                db.ChangeTracker.Clear();
                return outcome.Message ?? L.T("checkin.conflict.cannotApply");
            }
            record.Result = "Applied";
            record.Code = "ResolvedApplied";
            Mark(conflict, "Applied", resolverId, note);
            await db.SaveChangesAsync(ct);
            await outcome.Tx!.CommitAsync(ct);
            await outcome.Tx.DisposeAsync();
            if (outcome.AfterCommit != null) await outcome.AfterCommit(ct);
        }
        else
        {
            record.Code = "ResolvedDiscarded";
            Mark(conflict, "Discarded", resolverId, note);
            await db.SaveChangesAsync(ct);
        }
        return null;
    }

    private static void Mark(CheckInConflict c, string status, Guid resolverId, string? note)
    {
        c.Status = status;
        c.ResolvedByUserId = resolverId;
        c.ResolvedAt = DateTime.UtcNow;
        c.ResolutionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    private sealed record Outcome(string Result, string? Code = null, string? Message = null, string? ServerState = null)
    {
        public Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? Tx { get; init; }
        public Func<CancellationToken, Task>? AfterCommit { get; init; }
    }

    // Prüft und wendet eine Operation an. Läuft in einer Transaktion mit Zeilensperre auf der Anmeldung,
    // damit zwei Geräte dasselbe Ticket nicht gleichzeitig einchecken. Committet NICHT — das übernimmt
    // der Aufrufer zusammen mit dem Protokolleintrag.
    private async Task<Outcome> ProcessAsync(Event ev, CheckInDevice device, OperationDto op, bool force, CancellationToken ct)
    {
        var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var outcome = await ProcessCoreAsync(ev, device, op, force, ct);
            return outcome with { Tx = tx };
        }
        catch
        {
            await tx.DisposeAsync();
            throw;
        }
    }

    private async Task<Outcome> ProcessCoreAsync(Event ev, CheckInDevice device, OperationDto op, bool force, CancellationToken ct)
    {
        var clientTime = op.ClientTime.ToUniversalTime();
        if (!force)
        {
            if (clientTime > DateTime.UtcNow + ClockSkew)
                return new Outcome("Rejected", "ClockInFuture", L.T("checkin.operation.clockInFuture"));
            if (clientTime < DateTime.UtcNow - SessionLifetime - ClockSkew)
                return new Outcome("Rejected", "TooOld", L.T("checkin.operation.tooOld"));
            var sessions = await db.CheckInDeviceSessions.AsNoTracking().Where(s => s.DeviceId == device.Id && s.UserId == op.UserId
                && s.IssuedAt - ClockSkew <= clientTime && s.ExpiresAt + ClockSkew >= clientTime).ToListAsync(ct);
            if (sessions.Count == 0)
                return new Outcome("Rejected", "NoSession", L.T("checkin.operation.noSession"));
            // Nur wer die PIN der Person kennt, kommt an ihren Sitzungsschlüssel — ohne gültige Signatur keine Aktion in ihrem Namen
            if (!sessions.Any(s => CheckInSecurity.VerifySignature(op, s.SigningKey)))
                return new Outcome("Rejected", "BadSignature", L.T("checkin.operation.badSignature"));
        }

        var user = await LoadPrincipalAsync(op.UserId);
        if (user == null || !await CanUseAppAsync(user, ev.Id, ct))
            return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.app"));

        if (op.Type == "CreateWalkIn")
            return await CreateWalkInAsync(ev, op, user, force, ct);

        if (op.RegistrationId == null)
            return new Outcome("Rejected", "BadRequest", L.T("checkin.operation.ticketMissing"));

        // Zeilensperre bis zum Commit — parallele Operationen auf dasselbe Ticket warten hier
        var reg = await db.Registrations
            .FromSqlInterpolated($"SELECT * FROM \"Registrations\" WHERE \"Id\" = {op.RegistrationId.Value} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (reg == null || reg.EventId != ev.Id)
            return new Outcome("Rejected", "NotFound", L.T("checkin.ticket.notFound"));

        var rights = await GetRightsAsync(user, ev, ct);
        var catRights = rights.FirstOrDefault(r => r.CategoryId == reg.ParticipantCategoryId);
        var state = JsonSerializer.Serialize(new { reg.Status, reg.PaidAmount, reg.CheckedIn, reg.CheckedInAt, reg.CheckedOut, reg.CheckedOutAt, reg.IsDeleted, reg.FirstName, reg.LastName }, Json);

        switch (op.Type)
        {
            case "CheckIn":
            {
                if (catRights?.CheckIn != true) return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.checkIn"));
                // Nach dem Auschecken ist erneutes Einchecken (Wiederkehr) erlaubt
                if (reg.CheckedIn && !reg.CheckedOut)
                    return force ? new Outcome("Applied") : new Outcome("Conflict", "DoubleCheckIn",
                        L.T("checkin.ticket.doubleCheckIn", ("time", LocalTime(reg.CheckedInAt))), state);
                if (!force && (reg.IsDeleted || reg.Status is "Cancelled" or "Transferred" or "Waitlisted"))
                    return new Outcome("Conflict", "TicketInvalid", L.T("checkin.ticket.invalid", ("status", StatusLabel(reg))), state);
                if (!force && reg.Status != "Paid")
                    return new Outcome("Conflict", "NotPaid", L.T("checkin.ticket.notPaid"), state);
                reg.CheckedIn = true;
                reg.CheckedInAt = op.Offline ? clientTime : DateTime.UtcNow;
                reg.CheckedOut = false;
                reg.CheckedOutAt = null;
                await db.SaveChangesAsync(ct);
                return new Outcome("Applied");
            }
            case "UndoCheckIn":
            {
                if (catRights?.Edit != true) return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.undoCheckIn"));
                if (!reg.CheckedIn) return new Outcome("Duplicate");
                reg.CheckedIn = false;
                reg.CheckedInAt = null;
                reg.CheckedOut = false;
                reg.CheckedOutAt = null;
                await db.SaveChangesAsync(ct);
                return new Outcome("Applied");
            }
            case "CheckOut":
                return await CheckOutAsync(reg, op, catRights, force, clientTime, state, ct);
            case "MarkPaid":
            {
                if (catRights?.CheckIn != true) return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.payment"));
                var amount = op.Data?.TryGetProperty("amount", out var a) == true && a.TryGetDecimal(out var am) ? am : (decimal?)null;
                var waive = op.Data?.TryGetProperty("waiveSurcharge", out var w) == true && w.ValueKind == JsonValueKind.True;
                var expected = op.Data?.TryGetProperty("expectedStatus", out var es) == true ? es.GetString() : null;
                if (amount == null) return new Outcome("Rejected", "BadRequest", L.T("checkin.payment.amountMissing"));

                if (!force)
                {
                    if (reg.IsDeleted || reg.Status is "Cancelled" or "Transferred")
                        return new Outcome("Conflict", "TicketInvalid", L.T("checkin.ticket.invalid", ("status", StatusLabel(reg))), state);
                    if (reg.Status == "Paid")
                        return reg.PaidAmount == amount ? new Outcome("Duplicate")
                            : new Outcome("Conflict", "AlreadyPaid", L.T("checkin.ticket.alreadyPaid", ("amount", Euro(reg.PaidAmount))), state);
                    if (expected != null && reg.Status != expected)
                        return new Outcome("Conflict", "StatusChanged", L.T("checkin.ticket.statusChanged", ("status", StatusLabel(reg))), state);
                    var serverAmount = await DoorAmountAsync(reg, ev, waive, ct);
                    if (serverAmount != amount)
                        return new Outcome("Conflict", "AmountMismatch",
                            L.T("checkin.payment.amountMismatch", ("paid", Euro(amount)), ("expected", Euro(serverAmount))), state);
                }
                reg.UpdateStatus("Paid");
                reg.PaidAmount = amount;
                (reg.PaidSurcharge, reg.PaidDeposit) = ExtraParts(reg.ParticipantCategoryId, ev, waive);
                // Preisstufen: an der Tür bezahlt = heute
                PaymentStageLock.Apply(reg, ev, await SelfServiceIdsAsync(reg.Id, ct), PriceStages.Today());
                await db.SaveChangesAsync(ct);
                var regId = reg.Id;
                return new Outcome("Applied") { AfterCommit = c => SendStatusMailAsync(regId, c) };
            }
            case "SetFields":
                return await SetFieldsAsync(ev, reg, op, rights, catRights, force, state, ct);
            default:
                return new Outcome("Rejected", "BadRequest", L.T("checkin.operation.unknown", ("type", op.Type)));
        }
    }

    // Abreise erfassen. Liegt eine an der Tür kassierte Kaution vor (PaidDeposit, noch nicht abgerechnet), muss die App
    // angeben, wie viel davon zurückgegeben wurde; wird etwas einbehalten, ist ein Grund Pflicht.
    private async Task<Outcome> CheckOutAsync(Registration reg, OperationDto op, CategoryRights? catRights, bool force,
        DateTime clientTime, string state, CancellationToken ct)
    {
        if (catRights?.CheckIn != true) return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.checkOut"));
        decimal? returned = op.Data?.TryGetProperty("depositReturned", out var dr) == true && dr.TryGetDecimal(out var d) ? d : null;
        var note = op.Data?.TryGetProperty("depositNote", out var dn) == true && dn.ValueKind == JsonValueKind.String ? dn.GetString()?.Trim() : null;
        if (string.IsNullOrEmpty(note)) note = null;

        var depositHeld = DepositHeld(reg);
        if (DepositReturnError(depositHeld, returned, note) is { } depositError)
            return new Outcome("Rejected", "BadRequest", depositError);

        if (!force)
        {
            // Schon ausgecheckt: gleiche Angabe zur Kaution (oder keine) = dasselbe nochmal, sonst zeigt der Konflikt die Abweichung
            if (reg.CheckedOut)
                return returned == null || returned == reg.DepositReturned ? new Outcome("Duplicate")
                    : new Outcome("Conflict", "AlreadyCheckedOut",
                        L.T("checkin.ticket.alreadyCheckedOutWithDeposit", ("time", LocalTime(reg.CheckedOutAt)), ("amount", Euro(reg.DepositReturned))), state);
            if (!reg.CheckedIn)
                return new Outcome("Conflict", "NotCheckedIn", L.T("checkin.ticket.notCheckedIn"), state);
        }

        reg.CheckedOut = true;
        reg.CheckedOutAt = op.Offline ? clientTime : DateTime.UtcNow;
        if (depositHeld > 0)
        {
            reg.DepositReturned = returned;
            reg.DepositNote = note;
        }
        await db.SaveChangesAsync(ct);
        return new Outcome("Applied");
    }

    // An der Tür kassierte Kaution, die beim Auschecken noch abzurechnen ist
    public static decimal DepositHeld(Registration reg) => reg.DepositReturned == null ? reg.PaidDeposit ?? 0 : 0;

    // Gilt für App und Web: Rückgabe muss angegeben sein, darf die Kaution nicht übersteigen, Einbehalt braucht einen Grund
    public static string? DepositReturnError(decimal depositHeld, decimal? returned, string? note)
    {
        if (depositHeld <= 0) return null;
        if (returned == null) return L.T("checkin.deposit.returnRequired");
        if (returned < 0 || returned > depositHeld) return L.T("checkin.deposit.returnRange", ("max", Euro(depositHeld)));
        if (returned < depositHeld && note == null) return L.T("checkin.deposit.reasonRequired");
        return null;
    }

    private async Task<Outcome> SetFieldsAsync(Event ev, Registration reg, OperationDto op, List<CategoryRights> rights,
        CategoryRights? catRights, bool force, string state, CancellationToken ct)
    {
        if (catRights?.Edit != true) return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.edit"));
        if (op.Data?.TryGetProperty("fields", out var fields) != true || fields.ValueKind != JsonValueKind.Object)
            return new Outcome("Rejected", "BadRequest", L.T("checkin.fields.none"));

        var changes = new List<(string Field, string? New)>();
        var changedOnServer = new List<string>();
        foreach (var f in fields.EnumerateObject())
        {
            if (!EditableFields.Contains(f.Name)) return new Outcome("Rejected", "BadRequest", L.T("checkin.fields.notEditable", ("field", f.Name)));
            // E-Mail (Zugang zu "Meine Buchung") und Ticketart (Preis, Kontingent) nur, wer die Ticketart verwalten darf —
            // nicht schon mit "Check-In darf Tickets bearbeiten"
            if (f.Name is "email" or "participantCategoryId" && catRights.Manage != true)
                return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.manageRequired"));
            var oldValue = f.Value.TryGetProperty("old", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            var newValue = f.Value.TryGetProperty("new", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var current = Get(reg, f.Name);
            if (Same(current, newValue)) continue;
            if (!force && !Same(current, oldValue)) changedOnServer.Add(f.Name);
            changes.Add((f.Name, newValue));
        }
        if (changedOnServer.Count > 0)
            return new Outcome("Conflict", "FieldChanged",
                L.T("checkin.fields.changedOnServer", ("fields", string.Join(", ", changedOnServer))), state);

        foreach (var (field, value) in changes)
        {
            if (field == "participantCategoryId")
            {
                if (!Guid.TryParse(value, out var catId) || ev.ParticipantCategories.All(c => c.Id != catId))
                    return new Outcome("Rejected", "BadRequest", L.T("checkin.category.unknown"));
                if (rights.FirstOrDefault(r => r.CategoryId == catId)?.Manage != true)
                    return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.newCategory"));
            }
            if (field is "firstName" or "lastName" && string.IsNullOrWhiteSpace(value))
                return new Outcome("Rejected", "BadRequest", L.T("checkin.fields.nameRequired"));
        }
        var characterBefore = CharacterEditing.Snapshot.Of(reg);
        var categoryBefore = reg.ParticipantCategoryId;
        foreach (var (field, value) in changes) Set(reg, field, value);
        // Preisstufen: festgeschriebener Preis gilt nur für die bisherige Ticketart, nach dem Wechsel heute neu prüfen
        if (reg.ParticipantCategoryId != categoryBefore && reg.StagePriceLocked != null)
        {
            PaymentStageLock.Unlock(reg);
            PaymentStageLock.Apply(reg, ev, await SelfServiceIdsAsync(reg.Id, ct), PriceStages.Today());
        }
        CharacterEditing.Record(db, reg, characterBefore, CharacterEditing.Now(), "Check-In");
        await db.SaveChangesAsync(ct);
        if (changes.Any(c => c.Field == "assignedGroup")) await PlayerGroupList.RememberAsync(db, reg.AssignedGroup, ct);
        return changes.Count == 0 ? new Outcome("Duplicate") : new Outcome("Applied");
    }

    private async Task<Outcome> CreateWalkInAsync(Event ev, OperationDto op, ClaimsPrincipal user, bool force, CancellationToken ct)
    {
        var d = op.Data;
        string? Str(string name) => d?.TryGetProperty(name, out var v) == true && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;

        if (op.RegistrationId == null || d == null) return new Outcome("Rejected", "BadRequest", L.T("checkin.walkIn.dataMissing"));
        if (!Guid.TryParse(Str("categoryId"), out var categoryId) || ev.ParticipantCategories.All(c => c.Id != categoryId))
            return new Outcome("Rejected", "BadRequest", L.T("checkin.category.unknown"));
        var rights = await GetRightsAsync(user, ev, ct);
        if (rights.FirstOrDefault(r => r.CategoryId == categoryId)?.WalkIn != true)
            return new Outcome("Rejected", "NoPermission", L.T("checkin.permission.walkIn"));
        var firstName = Str("firstName");
        var lastName = Str("lastName");
        if (string.IsNullOrEmpty(firstName) || string.IsNullOrEmpty(lastName))
            return new Outcome("Rejected", "BadRequest", L.T("checkin.walkIn.nameRequired"));
        if (!DateTime.TryParse(Str("birthDate"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var birthDate))
            return new Outcome("Rejected", "BadRequest", L.T("checkin.walkIn.birthDateMissing"));
        if (await db.Registrations.AnyAsync(r => r.Id == op.RegistrationId.Value, ct))
            return new Outcome("Rejected", "BadRequest", L.T("checkin.walkIn.exists"));

        decimal? paidAmount = null;
        var waive = false;
        if (d.Value.TryGetProperty("payment", out var pay) && pay.ValueKind == JsonValueKind.Object)
        {
            paidAmount = pay.TryGetProperty("amount", out var a) && a.TryGetDecimal(out var am) ? am : null;
            waive = pay.TryGetProperty("waiveSurcharge", out var w) && w.ValueKind == JsonValueKind.True;
            if (paidAmount == null) return new Outcome("Rejected", "BadRequest", L.T("checkin.payment.amountMissing"));
        }
        var checkIn = d.Value.TryGetProperty("checkIn", out var ci) && ci.ValueKind == JsonValueKind.True;
        if (checkIn && paidAmount == null && !force)
            return new Outcome("Rejected", "NotPaid", L.T("checkin.walkIn.paymentRequired"));

        var category = ev.ParticipantCategories.First(c => c.Id == categoryId);
        var reg = new Registration
        {
            Id = op.RegistrationId.Value,
            EventId = ev.Id,
            FirstName = firstName,
            LastName = lastName,
            Email = (Str("email") ?? "").ToLowerInvariant(),
            Address = Str("address") ?? "",
            BirthDate = birthDate,
            ParticipantCategoryId = categoryId,
            AgbAccepted = d.Value.TryGetProperty("agbAccepted", out var agb) && agb.ValueKind == JsonValueKind.True,
            ImportantInfo = Str("importantInfo"),
            Status = paidAmount != null ? "Paid" : "Confirmed",
            ConfirmedAt = DateTime.UtcNow,
            PaidAt = paidAmount != null ? DateTime.UtcNow : null,
            PaidAmount = paidAmount,
            CryptCode = Guid.NewGuid().ToString("N").ToUpper(),
            CreatedAt = DateTime.UtcNow,
        };

        if (!force)
        {
            if (category.Count.HasValue)
            {
                var occupied = await db.Registrations.Where(r => r.EventId == ev.Id && r.ParticipantCategoryId == categoryId)
                    .CountAsync(ApplicationEvents.OccupiesPlace(ev.IsApplicationEvent), ct);
                if (occupied >= category.Count.Value)
                    return new Outcome("Conflict", "CapacityExceeded", L.T("checkin.category.full", ("category", category.Name), ("occupied", occupied), ("capacity", category.Count)));
            }
            if (paidAmount != null)
            {
                var expected = RegistrationPricing.BuildPriceItems(reg, ev).Sum(p => p.Price) + Extras(categoryId, ev, waive);
                if (expected != paidAmount)
                    return new Outcome("Conflict", "AmountMismatch", L.T("checkin.payment.amountMismatch", ("paid", Euro(paidAmount)), ("expected", Euro(expected))));
            }
        }

        if (paidAmount != null) (reg.PaidSurcharge, reg.PaidDeposit) = ExtraParts(categoryId, ev, waive);
        reg.TicketNumber = (await db.Registrations.Where(r => r.EventId == ev.Id).MaxAsync(r => (int?)r.TicketNumber, ct) ?? 0) + 1;
        if (checkIn)
        {
            reg.CheckedIn = true;
            reg.CheckedInAt = op.Offline ? op.ClientTime.ToUniversalTime() : DateTime.UtcNow;
        }
        db.Registrations.Add(reg);
        await db.SaveChangesAsync(ct);

        var regId = reg.Id;
        return new Outcome("Applied")
        {
            AfterCommit = async c =>
            {
                var created = await db.Registrations.Include(r => r.Event).FirstAsync(r => r.Id == regId, c);
                if (string.IsNullOrEmpty(created.Email)) return;
                await mailer.QueueConfirmationEmailAsync(created.Event, created, c);
                if (created.Status == "Paid") await mailer.QueueStatusEmailAsync(created, c);
            },
        };
    }

    private async Task SendStatusMailAsync(Guid registrationId, CancellationToken ct)
    {
        var reg = await db.Registrations.Include(r => r.Event).FirstAsync(r => r.Id == registrationId, ct);
        if (!string.IsNullOrEmpty(reg.Email)) await mailer.QueueStatusEmailAsync(reg, ct);
    }

    private async Task<OperationResultDto> ResultAsync(Event ev, Guid opId, string result, string? code, string? message, Guid? registrationId, CancellationToken ct)
    {
        RegistrationDto? dto = null;
        if (registrationId != null)
        {
            var reg = await db.Registrations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == registrationId && r.EventId == ev.Id, ct);
            if (reg != null) dto = (await ToDtosAsync(ev, [reg], ct))[0];
        }
        return new OperationResultDto(opId, result, code, message, dto);
    }

    // Eigene Texte (checkin.status.*): im Satz, daher klein geschrieben – anders als die Statusnamen in status.json
    internal static string StatusLabel(Registration r) => r.IsDeleted ? L.T("checkin.status.deleted")
        : r.Status is "Pending" or "Confirmed" or "Waitlisted" or "Paid" or "PartialPayment" or "Cancelled" or "Transferred"
            ? L.T("checkin.status." + r.Status) : r.Status;

    // Betrag mit Währung in der Sprache des Aufrufs (nicht mehr in der Kultur des Servers); ohne Betrag nur die Währung
    private static string Euro(decimal? value) => value is { } v ? L.Money(v) : L.T("format.money", ("amount", ""));

    // Meldungen sind für Menschen am Einlass — Uhrzeit in deutscher Zeit statt UTC
    private static readonly TimeZoneInfo Berlin = FindBerlin();

    // Fehlt die Zeitzonen-Datenbank im Container, lieber UTC als ein ausgefallener Check-In
    private static TimeZoneInfo FindBerlin()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }

    private static string LocalTime(DateTime? utc) =>
        utc is { } t ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t, DateTimeKind.Utc), Berlin).ToString(L.T("checkin.format.shortDateTime"), L.Culture) : "?";

    private static bool Same(string? a, string? b) => (string.IsNullOrEmpty(a) ? null : a) == (string.IsNullOrEmpty(b) ? null : b);

    private static string? Get(Registration r, string field) => field switch
    {
        "firstName" => r.FirstName,
        "lastName" => r.LastName,
        "email" => r.Email,
        "importantInfo" => r.ImportantInfo,
        "assignedRoom" => r.AssignedRoom,
        "assignedGroup" => r.AssignedGroup,
        "characterName" => r.CharacterName,
        "participantCategoryId" => r.ParticipantCategoryId.ToString(),
        _ => null,
    };

    private static void Set(Registration r, string field, string? value)
    {
        var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        switch (field)
        {
            case "firstName": r.FirstName = v!; break;
            case "lastName": r.LastName = v!; break;
            case "email": r.Email = (v ?? "").ToLowerInvariant(); break;
            case "importantInfo": r.ImportantInfo = v; break;
            case "assignedRoom": r.AssignedRoom = v; break;
            case "assignedGroup": r.AssignedGroup = v; break;
            case "characterName": r.CharacterName = v; break;
            case "participantCategoryId": r.ParticipantCategoryId = Guid.Parse(v!); break;
        }
    }
}

// Manage = Ticketart verwalten (Bestätigen) — nötig für E-Mail-Adresse und Ticketart einer Anmeldung
public record CategoryRights(Guid CategoryId, bool CheckIn, bool Edit, bool WalkIn, bool Manage = false);

public record CategoryMetaDto(Guid Id, string Name, decimal Price, int? Capacity, int Occupied, decimal OnSiteSurcharge, decimal Deposit);

public record EventMetaDto(
    Guid Id, string Slug, string Title, DateTime StartDate, DateTime EndDate, int MinAge, string TicketCodeFormat,
    bool CheckInCanCreateTickets, bool CheckInCanEditTickets, bool HasDeposit, decimal? UniformDepositAmount,
    List<CategoryMetaDto> Categories, bool CheckInMap = false);

// Price = Ticketpreis inkl. Zusatzbuchungen und Rabatt; am Einlass kommen ggf. Barzahlerzuschlag und Kaution dazu (EventMetaDto)
public record RegistrationDto(
    Guid Id, int? TicketNumber, string Code, string FirstName, string LastName, string Email, DateTime BirthDate,
    Guid CategoryId, string Status, decimal? PaidAmount, bool CheckedIn, DateTime? CheckedInAt,
    string? ImportantInfo, string? AssignedRoom, string? AssignedGroup, string? CharacterName, decimal Price, bool Deleted,
    bool CheckedOut, DateTime? CheckedOutAt, decimal? PaidDeposit, decimal? DepositReturned);

// Signature = HMAC-SHA256 über CheckInSecurity.Canonical mit dem Sitzungsschlüssel der ausführenden Person
public record OperationDto(Guid Id, Guid UserId, string Type, Guid? RegistrationId, DateTime ClientTime, bool Offline, JsonElement? Data,
    string? Signature = null);

public record OperationResultDto(Guid Id, string Result, string? Code, string? Message, RegistrationDto? Registration);
