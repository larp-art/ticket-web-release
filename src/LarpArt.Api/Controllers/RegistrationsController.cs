using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
﻿using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Security.Claims;
using System.Web;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/events/{slug}/registrations")]
[RegistrationInEvent]
public class RegistrationsController(
    AppDbContext db,
    IConfiguration config,
    IEmailOutboxService emailOutbox,
    IEmailTemplateService emailTemplates,
    IFileStorageService fileStorage,
    IEmailConfigService emailConfig,
    IPermissionService permissionService,
    IExportService exportService,
    IPaymentRecipientService paymentRecipients,
    RegistrationMailer mailer) : ControllerBase
{
    // Wer mit einer Rolle für alle Veranstaltungen Anmeldungen verwalten bzw. sehen darf (sonst per Freigabe, siehe EventAccess)
    private const string TicketRoles = "Admin,Registrar,Ticketverwaltung";
    private const string MailLogRoles = "Admin,Editor,Registrar,Observer,Kassenwart,EventManager,Ticketverwaltung";

    static readonly string[] AllowedStatuses =
        ["Pending", "Confirmed", "Waitlisted", "Paid", "PartialPayment", "Cancelled", "Transferred"];

    [HttpPost]
    [EnableRateLimiting("registration")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> Register(string slug, [FromForm] RegistrationRequest request,
        [FromServices] Microsoft.AspNetCore.Identity.UserManager<ApplicationUser> userManager, CancellationToken ct)
    {
        // Wartungsmodus "medium"/"on": Anmeldungen bleiben nur für Admin/EventManager offen
        // (z.B. um während Wartungsarbeiten weiterzutesten) — kein [Authorize] auf der Route,
        // da sie für Gäste ohne Login erreichbar sein muss; die Middleware befüllt User aber
        // trotzdem, falls ein gültiges Token mitgeschickt wurde.
        var maintenanceSettings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (maintenanceSettings?.MaintenanceMode is "medium" or "on" &&
            !User.IsInRole("Admin") && !User.IsInRole("EventManager"))
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = L.T("registrations.maintenance") });
        }

        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .Include(e => e.RegistrationFields)
            .Include(e => e.DiscountOptions)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);

        if (ev == null || !ev.IsPublished) return NotFound();

        // Übernahme eines Tickets durch eine Ersatzperson (Link aus "Meine Buchung", siehe TicketTransfers): Ticketart und
        // E-Mail stehen fest, Rabatte und Zusatzbuchungen kommen nicht aus dem Formular, kein Platzcheck (der Platz ist belegt)
        Registration? transferFrom = null;
        var transferNeedsApproval = false;
        if (!string.IsNullOrWhiteSpace(request.TransferToken))
        {
            var hash = PersonalDataExport.HashToken(request.TransferToken.Trim());
            transferFrom = await db.Registrations.FirstOrDefaultAsync(r => r.TransferTokenHash == hash && r.EventId == ev.Id, ct);
            if (transferFrom == null)
                return BadRequest(new { error = L.T("registrations.transfer.linkInvalid"), code = "transfer_invalid" });
            if (!TicketTransfers.StillPossible(transferFrom, ev, maintenanceSettings, DateTime.UtcNow))
                return Conflict(new { error = L.T("registrations.transfer.closed"), code = "transfer_closed" });
            transferNeedsApproval = CancellationPolicy.For(maintenanceSettings, ev)?.TransferNeedsApproval ?? false;
            request.ParticipantCategoryId = transferFrom.ParticipantCategoryId;
            request.Email = transferFrom.TransferRequestEmail ?? "";
            request.AdditionalBookingIds = null;
            request.DiscountOptionIds = null;
            request.DiscountCode = null;
        }

        if (!ev.ParticipantCategories.Any(c => c.Id == request.ParticipantCategoryId))
            return BadRequest(new { error = L.T("registrations.category.gone") });

        // Abgeschaltete Bereiche der Veranstaltung (EventModules) nimmt die Anmeldung nicht an, was das Formular auch schickt.
        // Zusatzbuchungen nur aus dieser Veranstaltung.
        if (!EventModules.On(ev, EventModules.AdditionalBookings)) request.AdditionalBookingIds = null;
        else if (request.AdditionalBookingIds != null)
            request.AdditionalBookingIds = request.AdditionalBookingIds.Where(id => ev.AdditionalBookings.Any(b => b.Id == id)).Distinct().ToList();
        if (!EventModules.On(ev, EventModules.Discounts)) { request.DiscountOptionIds = null; request.DiscountCode = null; }
        if (!EventModules.On(ev, EventModules.CharacterTypes)) request.CharacterType = null;

        // Verlangt der Betreiber die Einwilligung für Gesundheitsdaten (HealthConsent)? Dann ist das Feld dazu nie Pflicht.
        var healthConsentOn = await db.SiteSettings.Select(s => s.HealthConsentEnabled).FirstOrDefaultAsync(ct);
        var missing = RegistrationFormRules.FirstMissing(ev, ev.ParticipantCategories.First(c => c.Id == request.ParticipantCategoryId),
            new RegistrationFormRules.Answers(request.Address, request.ImportantInfo, request.CategoryInfo, request.CharacterName, request.CharacterGroup,
                request.CharacterType, request.CharacterDescription, request.CharacterImage != null, request.CustomFieldAnswersJson),
            healthConsentOn);
        if (missing != null)
            return BadRequest(new { error = L.T("registrations.requiredField", ("field", missing)) });

        // Mindestalter am ersten Veranstaltungstag. Wer Tickets verwaltet (Schnellanmeldung im Backend), darf Ausnahmen eintragen.
        var eventRights = await permissionService.EventRightsAsync(User, ev.Id, ct);
        var staff = User.IsInRole("Admin") || User.IsInRole("EventManager") || User.IsInRole("Registrar") || User.IsInRole("Ticketverwaltung")
            || eventRights.HasFlag(EventRights.Tickets);
        // Neuanmeldung an der Tür (Web-Check-in): wie in der Check-In-App gleich bestätigt, damit die Person sofort in der
        // Check-in-Liste steht. Nur für die Orga: wer Tickets verwaltet, oder wer einchecken darf, wenn die Veranstaltung dem
        // Check-in Neuanmeldungen erlaubt. Dem Kennzeichen aus dem Formular allein wird nie geglaubt.
        var atDoor = request.AtDoor && transferFrom == null
            && (staff || (ev.CheckInCanCreateTickets && (User.IsInRole("CheckIn") || eventRights.HasFlag(EventRights.CheckIn))));
        // Nach Veranstaltungsende keine Anmeldung mehr; die Orga kann über die Schnellanmeldung nachtragen
        if (!staff && transferFrom == null && DateTime.UtcNow >= CancellationSchedules.EventEndUtc(ev))
            return Conflict(new { error = L.T("registrations.eventEnded"), code = "event_ended" });

        if (AgeRules.Check(request.BirthDate, ev.StartDate, staff ? 0 : EventModules.EffectiveMinAge(ev), DateOnly.FromDateTime(DateTime.UtcNow)) is string ageError)
            return BadRequest(new { error = ageError, code = "min_age" });

        // AGB sind immer Pflicht (nicht abschaltbar); bisher prüfte das nur das Formular im Browser. Die Schnellanmeldung
        // im Backend fragt selbst danach.
        if (!staff && !request.AgbAccepted)
            return BadRequest(new { error = L.T("registrations.termsRequired"), code = "agb_required" });

        // Gesundheitsangaben ("Wichtige Informationen") nur mit Einwilligung, wenn der Betreiber sie verlangt (HealthConsent)
        if (HealthConsent.Needed(healthConsentOn, staff, request.ImportantInfo) && !request.HealthConsent)
            return BadRequest(new { error = L.T("registrations.healthConsent.required"), code = HealthConsent.ErrorCode });
        var healthConsentGiven = healthConsentOn && request.HealthConsent && !string.IsNullOrWhiteSpace(request.ImportantInfo);

        var firstName = request.FirstName.Trim();
        var lastName  = request.LastName.Trim();
        var email     = request.Email.Trim().ToLowerInvariant();

        if (ev.IsInvitationOnly && transferFrom == null)
        {
            var isInvited = await db.EventInvitations.AnyAsync(i => i.EventId == ev.Id && i.Email == email, ct);
            if (!isInvited)
                return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("registrations.invitationOnly") });
        }

        var isDuplicate = await db.Registrations.AnyAsync(r =>
            r.EventId == ev.Id &&
            !r.IsDeleted &&
            r.FirstName.ToLower() == firstName.ToLower() &&
            r.LastName.ToLower() == lastName.ToLower() &&
            r.Email == email &&
            r.Status != "Cancelled" &&
            r.Status != "Transferred", ct);

        if (isDuplicate)
            return Conflict(new { error = L.T("registrations.duplicate") });

        // Kategorie voll? Belegt sind alle aktiven Anmeldungen außer denen auf der Warteliste. Ohne Warteliste-Schalter der
        // Veranstaltung wird abgelehnt, mit Schalter kommt die Anmeldung als "Anmeldung auf Warteliste" (Status Waitlisted).
        var category = ev.ParticipantCategories.First(c => c.Id == request.ParticipantCategoryId);
        var waitlisted = false;
        // Bewerbungsveranstaltung (ApplicationEvents): Bewerben können sich beliebig viele, die Platzgrenze greift erst bei der
        // Zulassung. Nur die Neuanmeldung an der Tür ist gleich bestätigt und braucht deshalb sofort einen freien Platz.
        var applies = ev.IsApplicationEvent && transferFrom == null && !atDoor;
        if (category.Count.HasValue && transferFrom == null && !applies)
        {
            var occupied = await db.Registrations
                .Where(r => r.EventId == ev.Id && r.ParticipantCategoryId == category.Id)
                .CountAsync(ApplicationEvents.OccupiesPlace(ev.IsApplicationEvent), ct);
            if (occupied >= category.Count.Value)
            {
                if (!EventModules.WaitlistWhenFull(ev.ModuleConfigJson))
                    return Conflict(new { error = L.T("registrations.category.soldOut", ("category", category.Name)), code = "sold_out" });
                waitlisted = true;
            }
        }

        // Gewählte Zusatzbuchungen mit Platzgrenze: ist eine voll, kommt sie auf ihre eigene Warteliste (nicht fest gebucht, nicht
        // berechnet) — die Anmeldung selbst geht normal durch. Nachrücken wie bei Nachbuchungen (TicketPortalController.CancelAddon).
        var waitlistedAddons = new List<EventAdditionalBooking>();
        foreach (var addonId in request.AdditionalBookingIds?.Distinct().ToList() ?? [])
        {
            var addon = ev.AdditionalBookings.FirstOrDefault(b => b.Id == addonId);
            if (addon?.TotalCapacity is not int addonCap) continue;
            if (await AddonOccupancy.BookedCountAsync(db, ev.Id, addon.Id, ct) >= addonCap)
                waitlistedAddons.Add(addon);
        }
        if (waitlistedAddons.Count > 0)
            request.AdditionalBookingIds = request.AdditionalBookingIds!.Where(id => waitlistedAddons.All(a => a.Id != id)).Distinct().ToList();

        // Angekreuzte Rabatte: nur Optionen dieser Veranstaltung, mit Betrag für die Ticketart, mit Konto/Rolle, falls verlangt,
        // mit Begründung bei "für Rabatt bewerben" und bei Optionen mit Rabattcode mit dem gültigen Code. Der Client-Wert allein genügt nie.
        var discounts = new List<RegistrationDiscount>();
        var discountIds = request.DiscountOptionIds?.Distinct().ToList() ?? [];
        if (discountIds.Count > 0)
        {
            Dictionary<Guid, string>? reasons = null;
            try { reasons = string.IsNullOrWhiteSpace(request.DiscountReasonsJson) ? null : JsonSerializer.Deserialize<Dictionary<Guid, string>>(request.DiscountReasonsJson); }
            catch (JsonException) { return BadRequest(new { error = L.T("pricing.discount.invalidData") }); }
            var account = await DiscountRules.LoadAccountAsync(User, userManager);
            // Zeitstempel je Rabatt um eine Millisekunde versetzt (Postgres speichert Mikrosekunden): Die Reihenfolge (Bezeichnung "A, B", Ticketverwaltung) bleibt die der Auswahl
            var discountTime = DateTime.UtcNow;
            foreach (var optionId in discountIds)
            {
                var option = ev.DiscountOptions.FirstOrDefault(o => o.Id == optionId);
                if (option == null)
                    return BadRequest(new { error = L.T("pricing.discount.optionGone") });
                var label = string.IsNullOrWhiteSpace(option.Label) ? L.T("pricing.discount.defaultLabel") : option.Label.Trim();
                if (DiscountRules.AmountFor(option, request.ParticipantCategoryId) is not decimal amount)
                    return BadRequest(new { error = L.T("pricing.discount.notForCategory", ("label", label)) });
                switch (DiscountRules.Restriction(option, account))
                {
                    case DiscountRules.NeedsLogin:
                        return BadRequest(new { error = L.T("pricing.discount.needsAccount", ("label", label)) });
                    case DiscountRules.MissingRole:
                        return BadRequest(new { error = L.T("pricing.discount.notForAccount", ("label", label)) });
                }
                if (option.Code != null)
                {
                    if (DiscountRules.NormalizeCode(request.DiscountCode) != option.Code)
                        return BadRequest(new { error = L.T("pricing.discount.codeMissing", ("label", label)) });
                    if (DiscountRules.CodeProblem(option, await DiscountRules.RedemptionCountAsync(db, ev.Id, option.Id, ct), DateTime.UtcNow) is string problem)
                        return BadRequest(new { error = L.T("pricing.discount.registerWithout", ("problem", DiscountRules.CodeProblemMessage(problem)), ("label", label)), code = problem });
                }
                var reason = reasons != null && reasons.TryGetValue(option.Id, out var r) && !string.IsNullOrWhiteSpace(r) ? r.Trim() : null;
                if (option.RequiresReason && reason == null)
                    return BadRequest(new { error = L.T("pricing.discount.reasonRequired", ("label", label)) });
                if (reason?.Length > DiscountRules.MaxReasonLength)
                    return BadRequest(new { error = L.T("pricing.discount.reasonTooLong", ("label", label), ("max", DiscountRules.MaxReasonLength)) });
                discounts.Add(new RegistrationDiscount
                {
                    Id = Guid.NewGuid(), DiscountOptionId = option.Id, Label = option.Label.Trim(), Amount = amount,
                    Reason = option.RequiresReason ? reason : null, Code = option.Code, CreatedAt = discountTime.AddMilliseconds(discounts.Count),
                });
            }
        }

        string? imageUrl = null;
        try
        {
            imageUrl = await fileStorage.SaveImageAsync(
                request.CharacterImage?.OpenReadStream(),
                request.CharacterImage?.FileName,
                "characters", ct);

            var nextTicketNumber = (await db.Registrations
                .Where(r => r.EventId == ev.Id)
                .MaxAsync(r => (int?)r.TicketNumber, ct) ?? 0) + 1;

            var registration = new Registration
            {
                Id = Guid.NewGuid(),
                EventId = ev.Id,
                FirstName = request.FirstName.Trim(),
                LastName = request.LastName.Trim(),
                Email = request.Email.Trim().ToLowerInvariant(),
                Address = request.Address?.Trim() ?? string.Empty,
                BirthDate = DateTime.SpecifyKind(request.BirthDate, DateTimeKind.Utc),
                ParticipantCategoryId = request.ParticipantCategoryId,
                AgbAccepted = request.AgbAccepted,
                ImportantInfo = request.ImportantInfo?.Trim(),
                HealthConsentAt = healthConsentGiven ? DateTime.UtcNow : null,
                HealthConsentText = healthConsentGiven ? HealthConsent.Text() : null,
                CategoryInfo = string.IsNullOrWhiteSpace(request.CategoryInfo) ? null : request.CategoryInfo.Trim(),
                AdditionalBookingIdsJson = request.AdditionalBookingIds != null
                    ? JsonSerializer.Serialize(request.AdditionalBookingIds)
                    : null,
                CharacterName = request.CharacterName?.Trim(),
                CharacterGroup = request.CharacterGroup?.Trim(),
                // Zugeteilt wird in der Schreibweise der Gruppenliste; die eigene Angabe bleibt, wie sie eingegeben wurde
                AssignedGroup = await PlayerGroupList.CanonicalAsync(db, request.CharacterGroup, ct),
                CharacterDescription = request.CharacterDescription?.Trim(),
                CharacterType = request.CharacterType?.Trim(),
                CharacterImageUrl = imageUrl,
                CustomFieldAnswersJson = request.CustomFieldAnswersJson,
                Status = waitlisted ? "Waitlisted" : "Pending",
                TicketNumber = nextTicketNumber,
                CryptCode = Guid.NewGuid().ToString("N").ToUpper(),
                CreatedAt = DateTime.UtcNow,
                // Zählt in der Telemetrie als "an der Tür", auch wenn sie auf der Warteliste landet
                CreatedAtDoor = atDoor,
                // Bewerbungsveranstaltung: Die Bewerbung gilt von Anfang an als angefordert (Marker und Filter im Ticketkontingent)
                ApplicationRequestedAt = applies ? DateTime.UtcNow : null,
                // Sprache der Person: die der Anfrage, mit der sie sich anmeldet oder ein Ticket übernimmt. Trägt die Orga jemanden
                // ein (Schnellanmeldung, Web-Check-in: atDoor), bleibt sie offen = Standardsprache der Instanz.
                Language = atDoor ? null : L.Language,
            };
            // An der Tür gleich bestätigt (Zahlungsfrist läuft ab jetzt). Auf der Warteliste bleibt sie, bis ein Platz frei ist.
            if (atDoor && !waitlisted) registration.UpdateStatus("Confirmed");

            foreach (var d in discounts)
            {
                d.RegistrationId = registration.Id;
                db.RegistrationDiscounts.Add(d);
            }
            RegistrationPricing.SyncDiscountTotal(registration, discounts);

            db.Registrations.Add(registration);
            if (transferFrom != null)
            {
                registration.TransferredFromId = transferFrom.Id;
                transferFrom.TransferTokenHash = null; // Link ist benutzt
                if (!transferNeedsApproval)
                    await CompleteTransferAsync(transferFrom, registration, ev, ct);
            }
            foreach (var addon in waitlistedAddons)
            {
                var position = await db.RegistrationAddons.CountAsync(ra => ra.AdditionalBookingId == addon.Id && ra.Status == "Waitlisted"
                    && !ra.Registration.IsDeleted && ra.Registration.Status != "Cancelled" && ra.Registration.Status != "Transferred", ct) + 1;
                db.RegistrationAddons.Add(new RegistrationAddon
                {
                    Id = Guid.NewGuid(), RegistrationId = registration.Id, AdditionalBookingId = addon.Id,
                    Status = "Waitlisted", WaitlistPosition = position, CreatedAt = DateTime.UtcNow,
                });
            }
            await db.SaveChangesAsync(ct);
            await PlayerGroupList.RememberAsync(db, registration.CharacterGroup, ct);

            if (transferFrom != null)
            {
                await NotifyTransferAsync(transferFrom, registration, ev, maintenanceSettings, transferNeedsApproval, ct);
                return StatusCode(StatusCodes.Status201Created, new { registration.Id, registration.Status, Transfer = new { NeedsApproval = transferNeedsApproval } });
            }

            await QueueConfirmationEmailAsync(ev, registration, ct, waitlistedAddons.Select(a => a.Name).ToList());

            return StatusCode(StatusCodes.Status201Created, new { registration.Id, registration.Status, WaitlistedAddons = waitlistedAddons.Select(a => a.Name) });
        }
        catch (LarpArt.Infrastructure.Services.InvalidImageException ex)
        {
            fileStorage.TryDelete(imageUrl);
            return BadRequest(new { error = L.T("registrations.characterImage", ("message", ex.UserMessage)) });
        }
        catch
        {
            fileStorage.TryDelete(imageUrl);
            throw;
        }
    }

    [HttpGet]
    [EventAccess(EventRights.Tickets | EventRights.Payments | EventRights.Applications, GlobalRoles = MailLogRoles)]
    public async Task<IActionResult> GetAll(string slug, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .Include(e => e.RegistrationFields.OrderBy(f => f.SortOrder))
            .Include(e => e.DiscountOptions)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        // CryptCode ist der einzige "Schlüssel", den das anonyme Ticket-Portal akzeptiert, um
        // eine Buchung zu stornieren/übertragen/ändern — nur mit dem Recht "Zugangscode sehen" (CryptCodeAccess).
        var canSeeCryptCode = await CryptCodeAccess.CanSeeAsync(User, permissionService, ev.Id, ct);

        var registrations = await db.Registrations
            .Where(r => r.EventId == ev.Id)
            .OrderBy(r => r.CharacterGroup).ThenBy(r => r.LastName).ThenBy(r => r.FirstName)
            .Select(r => new
            {
                r.Id, r.FirstName, r.LastName, r.Email, r.Address,
                r.BirthDate, r.ParticipantCategoryId, r.AgbAccepted,
                r.DiscountLabel, r.DiscountAmount, r.LateFeeAmount, r.AddonCancellationFee,
                r.StagePriceLocked, r.StageLockedOn, r.StageLockedId, r.StageLockedLabel,
                Discounts = r.Discounts.OrderBy(d => d.CreatedAt).Select(d => new { d.Id, d.DiscountOptionId, d.Label, d.Amount, d.Reason, d.Code }).ToList(), r.LateFeeAppliedAt, r.InvalidatedAt, r.InvalidReason,
                r.ImportantInfo, r.HealthConsentAt, r.CategoryInfo, r.AdditionalBookingIdsJson,
                r.CharacterName, r.CharacterGroup, r.CharacterDescription,
                r.CharacterType, r.CharacterImageUrl, r.CharacterEditOverride, r.CharacterChangedAt,
                r.Status, r.TransferNote, CryptCode = canSeeCryptCode ? r.CryptCode : null, r.TicketNumber, r.AssignedGroup, r.CampGroupId, r.AssignedRoom, r.PaidAmount, r.CreatedAt, r.IsDeleted, r.DeletedAt, r.CustomFieldAnswersJson, r.ApplicationRequestedAt, r.PaymentPeriodStartedAt,
                r.ConfirmedAt, r.PaidAt, r.CancelledAt, r.CancelledBySelf, r.CancelledAsWithdrawal, r.CancellationFee,
                r.TransferRequestName, r.TransferRequestEmail, r.TransferRequestedAt, r.TransferredFromId, r.TransferredToId,
                TransferLinkOpen = r.TransferTokenHash != null,
                r.CheckedIn, r.CheckedInAt, r.CheckedOut, r.CheckedOutAt,
                r.PaidSurcharge, r.PaidDeposit, r.DepositReturned, r.DepositNote, r.InvoiceNumber,
                // Maßgebliche Bewerbung (zugelassen, sonst neueste angenommene, in Prüfung oder abgelehnte); Applications sind
                // alle, in der Reihenfolge des Einreichens (für Filter und Kennzeichen)
                Application = db.CharacterApplications
                    .Where(a => a.RegistrationId == r.Id)
                    .OrderByDescending(a => a.IsAdmitted)
                    .ThenBy(a => a.Status == "Accepted" ? 0 : a.Status == "Pending" ? 1 : 2)
                    .ThenByDescending(a => a.CreatedAt)
                    .Select(a => new { a.Id, a.Title, a.Status, a.IsAdmitted, a.ReviewNote, a.CreatedAt, a.CharacterType, a.ImageUrls })
                    .FirstOrDefault(),
                Applications = db.CharacterApplications
                    .Where(a => a.RegistrationId == r.Id)
                    .OrderBy(a => a.CreatedAt)
                    .Select(a => new { a.Id, a.Title, a.Status, a.IsAdmitted, a.ReviewNote, a.CreatedAt, a.CharacterType, a.ImageUrls })
                    .ToList(),
                SelfServiceAddons = db.RegistrationAddons
                    .Where(ra => ra.RegistrationId == r.Id)
                    .Select(ra => new { ra.AdditionalBookingId, ra.Status, ra.WaitlistPosition, ra.CreatedAt })
                    .ToList(),
            })
            .ToListAsync(ct);

        // Blacklist: Treffer werden nur markiert ("Blacklist prüfen!"), die Anmeldung selbst bleibt unberührt.
        // Abgleich beim Lesen, damit auch Anmeldungen von vor dem Eintrag auffallen. Grund und Eintrag nur für Admins.
        var blacklist = await db.BlacklistEntries.AsNoTracking().ToListAsync(ct);
        var seesBlacklistDetails = User.IsInRole("Admin");
        var blacklistHits = new Dictionary<Guid, object>();
        foreach (var r in registrations)
        {
            var hit = BlacklistMatcher.Match(blacklist, r.FirstName, r.LastName, r.Email, r.BirthDate);
            if (hit == null) continue;
            blacklistHits[r.Id] = new
            {
                hit.Kind,
                EntryId = seesBlacklistDetails ? hit.EntryId : (Guid?)null,
                Reason = seesBlacklistDetails ? blacklist.First(e => e.Id == hit.EntryId).Reason : null,
            };
        }

        var categories = ev.ParticipantCategories.ToDictionary(c => c.Id.ToString(), c => c.Name);
        var categoryPrices = ev.ParticipantCategories
            .Where(c => c.Price.HasValue)
            .ToDictionary(c => c.Id.ToString(), c => c.Price!.Value);
        var additionalBookings = ev.AdditionalBookings.ToDictionary(b => b.Id.ToString(), b => b.Name);
        var additionalBookingPrices = ev.AdditionalBookings
            .Where(b => b.Price.HasValue)
            .ToDictionary(b => b.Id.ToString(), b => b.Price!.Value);

        var addonIds = ev.AdditionalBookings.Select(b => b.Id).ToList();
        var addonStats = await db.RegistrationAddons
            .Where(ra => addonIds.Contains(ra.AdditionalBookingId) && !ra.Registration.IsDeleted
                      && ra.Registration.Status != "Cancelled" && ra.Registration.Status != "Transferred")
            .GroupBy(ra => new { ra.AdditionalBookingId, ra.Status })
            .Select(g => new { g.Key.AdditionalBookingId, g.Key.Status, Count = g.Count() })
            .ToListAsync(ct);

        var adminAddonCounts = registrations
            .Where(r => !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred"
                     && !string.IsNullOrEmpty(r.AdditionalBookingIdsJson))
            .SelectMany(r =>
            {
                try { return JsonSerializer.Deserialize<List<Guid>>(r.AdditionalBookingIdsJson!) ?? []; }
                catch { return []; }
            })
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count());

        var addonCapacities = ev.AdditionalBookings.ToDictionary(b => b.Id.ToString(), b => new
        {
            b.TotalCapacity,
            b.IsAvailableForSelfService,
            BookedCount = (addonStats.FirstOrDefault(s => s.AdditionalBookingId == b.Id && s.Status == "Booked")?.Count ?? 0)
                        + (adminAddonCounts.TryGetValue(b.Id, out var adminCount) ? adminCount : 0),
            WaitlistedCount = addonStats.FirstOrDefault(s => s.AdditionalBookingId == b.Id && s.Status == "Waitlisted")?.Count ?? 0,
        });

        var characterTypes = await db.CharacterTypeOptions
            .Where(t => t.ShowInTickets)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => t.Name)
            .ToArrayAsync(ct);

        // Map room name → area name for Druckerei (handles legacy AssignedRoom without area prefix)
        var areaByRoom = await db.DistributionRooms
            .Where(r => r.EventId == ev.Id && r.PositionId != null)
            .Select(r => new { r.Name, PositionName = r.Position!.Name })
            .ToListAsync(ct);
        var areaByRoomDict = areaByRoom
            .GroupBy(r => r.Name)
            .ToDictionary(g => g.Key, g => g.First().PositionName);

        var totalCapacity = ev.ParticipantCategories.Sum(c => c.Count ?? 0);
        // Wie ApplicationEvents.OccupiesPlace: In Bewerbungsveranstaltungen belegen eingegangene Anmeldungen noch keinen Platz
        var activeCount = registrations.Count(r => !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred" && r.Status != "Waitlisted"
            && !(ev.IsApplicationEvent && r.Status == "Pending"));
        int? freeSlots = totalCapacity > 0 ? totalCapacity - activeCount : (int?)null;

        var categoryCapacities = ev.ParticipantCategories
            .Where(c => c.Count.HasValue)
            .ToDictionary(c => c.Id.ToString(), c => c.Count!.Value);

        var registrationFields = ev.RegistrationFields.Select(f => new { f.Id, f.Label, f.FieldType, f.OptionsJson, f.Placeholder, f.IsRequired, f.SortOrder }).ToList();

        var paymentDeadlineDays = await LoadPaymentDeadlineDaysAsync(ct);

        // Ohne Fristbeginn (weder bestätigt noch zur Zahlung aufgefordert) gibt es kein Zahlungsziel und keine Überfällig-Markierung.
        var paymentDue = registrations.ToDictionary(r => r.Id, r => r.PaymentPeriodStartedAt is { } start
            ? PaymentDue.ForEvent(ev, start, paymentDeadlineDays).Effective : null);
        var today = DateTime.UtcNow.Date;
        var lateFeesDue = registrations
            .Where(r => !r.IsDeleted && r.LateFeeAmount == null && r.Status is not ("Paid" or "Cancelled" or "Transferred" or "Waitlisted"))
            .Select(r => (r.Id, Amount: LateFees.DueAmount(ev, ev.ParticipantCategories.FirstOrDefault(c => c.Id == r.ParticipantCategoryId), r.PaymentPeriodStartedAt, paymentDeadlineDays, today)))
            .Where(x => x.Amount != null)
            .ToDictionary(x => x.Id, x => x.Amount);
        // Storno-Staffel je Anmeldung (Zahlungsdaten bzw. eigene der Veranstaltung) fürs Ticket-Detail
        var cancellationPolicy = CancellationPolicy.For(await db.SiteSettings.FirstOrDefaultAsync(ct), ev);
        var nowUtc = DateTime.UtcNow;
        var cancellationSchedules = registrations.ToDictionary(r => r.Id, r =>
        {
            var schedule = CancellationSchedules.Compute(cancellationPolicy, ev, new Registration { Status = r.Status, CreatedAt = r.CreatedAt });
            return new
            {
                schedule.Configured,
                Phase = schedule.PhaseAt(nowUtc),
                Stages = TicketPortalController.StagesDto(schedule, nowUtc),
                FeeType = cancellationPolicy?.Fee.Enabled == true ? cancellationPolicy.FeeType : null,
                FeeValue = cancellationPolicy?.Fee.Enabled == true ? cancellationPolicy.FeeValue : (decimal?)null,
            };
        });
        // Preisstufen: gültiger Ticketpreis je Anmeldung (festgeschrieben oder heutige Stufe) für Endpreis und Anzeige
        var priceStageList = PriceStages.For(ev);
        var stageToday = PriceStages.Today();
        // Auch ohne Preisstaffel, solange Anmeldungen einen festgeschriebenen Stufenpreis haben (Event zurückgestellt)
        var ticketPrices = priceStageList.Count == 0 && !registrations.Any(r => r.StagePriceLocked != null) ? null
            : registrations.ToDictionary(r => r.Id, r =>
        {
            var sp = PriceStages.TicketPrice(new Registration
            {
                ParticipantCategoryId = r.ParticipantCategoryId, StagePriceLocked = r.StagePriceLocked,
                StageLockedId = r.StageLockedId, StageLockedLabel = r.StageLockedLabel,
            }, ev, ev.ParticipantCategories.FirstOrDefault(c => c.Id == r.ParticipantCategoryId), stageToday);
            return new
            {
                sp.Price, sp.Locked, r.StageLockedOn,
                Label = sp.Locked ? sp.LockedLabel : sp.Stage != null ? PriceStages.Describe(sp.Stage) : null,
                EndsOn = sp.Stage?.EndsOn, sp.NextPrice,
            };
        });
        var discountOptions = ev.DiscountOptions.OrderBy(o => o.SortOrder).Select(o => new
        {
            o.Id, o.Label, o.Amount, o.PerCategory, o.RequiresReason,
            CategoryAmounts = DiscountRules.CategoryAmounts(o).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        }).ToList();

        // Lagergruppen: wirksame Zuordnung je Anmeldung (von Hand, sonst nach der Gruppe); r.CampGroupId ist nur die von Hand
        var camps = await CampGroupLookup.LoadAsync(db, ev.Id, ct);
        var campByRegistration = registrations
            .Select(r => (r.Id, Camp: camps.Resolve(r.CampGroupId, r.AssignedGroup)))
            .Where(x => x.Camp != null)
            .ToDictionary(x => x.Id, x => x.Camp!.Value);

        return Ok(new { ev.Title, ev.TitleEn, ev.Slug, ev.IsApplicationEvent, campGroups = camps.Groups, campByRegistration, TotalCapacity = totalCapacity, ev.ShowFreeSlots, FreeSlots = freeSlots, categories, categoryPrices, categoryCapacities, additionalBookings, additionalBookingPrices, addonCapacities, registrations, characterTypes, areaByRoom = areaByRoomDict, registrationFields, paymentDue,
            discountOptions, lateFeesDue, cancellationSchedules, blacklistHits,
            // Gilt für Tickets ohne eigene Freischaltung: was die Veranstaltung erlaubt (Charakterdaten anpassen)
            characterEditByEvent = CharacterEditing.For(ev, new Registration(), nowUtc).Open,
            PaymentPolicy = priceStageList.Count > 0 ? PaymentPolicies.Stages : PaymentPolicies.Deadline, ticketPrices });
    }

    [HttpPatch("{id}/status")]
    // Die eigentliche Berechtigung prüft HasTicketPermissionAsync pro Ticketkategorie.
    [Authorize]
    public async Task<IActionResult> UpdateStatus(string slug, Guid id, [FromBody] StatusRequest request, CancellationToken ct)
    {
        if (!AllowedStatuses.Contains(request.Status))
            return BadRequest(L.T("registrations.status.invalid"));

        var reg = await db.Registrations
            .Include(r => r.Event)
                .ThenInclude(e => e.ParticipantCategories)
            .Include(r => r.Event)
                .ThenInclude(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();

        if (!reg.Event!.CheckInCanEditTickets && await IsCheckInOnlyAsync(reg.EventId, ct))
            return Forbid();

        TicketAction requiredAction = request.Status switch
        {
            "Confirmed" or "Waitlisted" => TicketAction.Confirm,
            "Paid" or "PartialPayment"  => TicketAction.MarkPaid,
            _                           => TicketAction.Cancel,
        };

        if (!await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, requiredAction, ct))
            return Forbid();

        // Überbuchen: Ein Ticket von der Warteliste in einen platzbelegenden Status zu holen, obwohl die Kategorie voll ist,
        // dürfen nur Admin und Eventmanager (die Platzanzeige im Ticketkontingent zeigt die Kategorie dann als überbucht).
        // In Bewerbungsveranstaltungen belegt auch "Eingegangen" noch keinen Platz, dort gilt dasselbe beim Bestätigen von Hand.
        var applicationEvent = reg.Event!.IsApplicationEvent;
        if ((reg.Status == "Waitlisted" || (applicationEvent && reg.Status == "Pending")) && OccupiesPlace(request.Status)
            && !(applicationEvent && request.Status == "Pending"))
        {
            var category = reg.Event!.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
            if (category?.Count is int capacity)
            {
                var occupied = await db.Registrations
                    .Where(r => r.EventId == reg.EventId && r.ParticipantCategoryId == reg.ParticipantCategoryId && r.Id != reg.Id)
                    .CountAsync(ApplicationEvents.OccupiesPlace(applicationEvent), ct);
                if (occupied >= capacity && !User.IsInRole("Admin") && !User.IsInRole("EventManager")
                    && !(await permissionService.EventRightsAsync(User, reg.EventId, ct)).HasFlag(EventRights.Admin))
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        error = L.T("registrations.category.overbookingNotAllowed", ("category", category.Name), ("occupied", occupied), ("capacity", capacity)),
                        code = "overbooking_not_allowed",
                    });
            }
        }

        // Übernahme mit Freigabe: Bestätigen (oder Bezahlt) übernimmt Zahlung und Zusatzbuchungen des alten Tickets, das dann
        // "Übertragen" wird. Der Status ergibt sich aus dem übernommenen Zahlungsstand.
        if (reg.TransferredFromId is { } fromId && reg.Status == "Pending" && request.Status is "Confirmed" or "Paid" or "PartialPayment"
            && await db.Registrations.FirstOrDefaultAsync(r => r.Id == fromId && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred", ct) is { } transferFrom)
        {
            await CompleteTransferAsync(transferFrom, reg, reg.Event!, ct);
            await db.SaveChangesAsync(ct);
            if (reg.Status is "Confirmed" or "Paid" or "PartialPayment") await QueueConfirmedEmailAsync(reg, ct);
            var e = TicketTransfers.E;
            var (doneSubject, doneHtml) = TransferDoneMail(transferFrom, reg.Event!, $"{e(reg.FirstName)} {e(reg.LastName)}");
            await emailOutbox.QueueAsync(to: transferFrom.Email, subject: doneSubject, htmlBody: doneHtml,
                label: L.T("registrations.mailLabel.transferDone", ("from", $"{transferFrom.FirstName} {transferFrom.LastName}"), ("to", $"{reg.FirstName} {reg.LastName}")),
                registrationId: transferFrom.Id, emailType: "TransferDone", sendImmediately: true, ct: ct);
            return NoContent();
        }

        decimal? total = request.Status is "Confirmed" or "Paid"
            ? BuildPriceItems(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct)).Sum(p => p.Price)
            : null;
        // Nichts zu zahlen (kostenlose Ticketart, Rabatt bzw. Rabattcode über den ganzen Preis): Bestätigen heißt zugleich
        // "Bezahlt". Die Mail bleibt die Bestätigungsmail — sie enthält bei 0 € keinen Zahlungshinweis.
        var newStatus = request.Status == "Confirmed" && total <= 0 ? "Paid" : request.Status;
        reg.UpdateStatus(newStatus, request.TransferNote);

        if (newStatus == "Paid")
        {
            reg.PaidAmount = total < 0 ? 0 : total;
            reg.PaidSurcharge = null;
            reg.PaidDeposit = null;
            // Preisstufen: "Bezahlt" heißt heute vollständig gezahlt
            PaymentStageLock.Apply(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct), PriceStages.Today());
        }

        await db.SaveChangesAsync(ct);

        if (request.Status == "Confirmed")
            await QueueConfirmedEmailAsync(reg, ct);
        else
            await QueueStatusEmailAsync(reg, ct);

        return NoContent();
    }

    [HttpPatch("{id}/paid-amount")]
    [Authorize]
    public async Task<IActionResult> UpdatePaidAmount(string slug, Guid id, [FromBody] PaidAmountRequest request, CancellationToken ct)
    {
        var reg = await LoadForPaymentAsync(slug, id, ct);
        if (reg == null) return NotFound();

        if (!reg.Event!.CheckInCanEditTickets && await IsCheckInOnlyAsync(reg.EventId, ct))
            return Forbid();

        if (!await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.MarkPaid, ct))
            return Forbid();

        var oldPaid = reg.PaidAmount ?? 0;
        // Preisstufen: Gleicher Betrag mit Eingangstag = nur der Eingangstag wird korrigiert (Feld "Zahlungseingang am" an der
        // Anmeldung). Dann die Festschreibung lösen und für den neuen Tag neu prüfen, sonst bliebe die alte Stufe stehen.
        var receivedOnCorrection = request.PaidOn != null && request.PaidAmount != null && request.PaidAmount == reg.PaidAmount
            && PriceStages.Active(reg.Event!);
        reg.PaidAmount = request.PaidAmount;
        // Ohne Zahlung gibt es auch keinen mitkassierten Zuschlag und keine Kaution mehr
        if (request.PaidAmount == null) (reg.PaidSurcharge, reg.PaidDeposit) = (null, null);
        if (receivedOnCorrection) PaymentStageLock.Unlock(reg);
        // Preisstufen: Eingangstag der Zahlung entscheidet über den Preis (vor dem Statusabgleich)
        PaymentStageLock.Apply(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct),
            PaymentStageLock.ReceivedOn(request.PaidOn), decreased: (request.PaidAmount ?? 0) < oldPaid);

        // Status folgt dem Betrag (wie "Zahlung erfassen"): reicht er für den Endpreis "Bezahlt", sonst "Teilzahlung", ohne
        // Zahlung "Bestätigt". Nur bei bestätigten Tickets mit Preis — offene, Warteliste, Storno, Übertragung und kostenlose
        // Tickets bleiben, wie sie sind.
        var oldStatus = reg.Status;
        if (reg.Status is "Confirmed" or "Paid" or "PartialPayment")
        {
            var total = BuildPriceItems(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct)).Sum(p => p.Price);
            var paid = reg.PaidTowardsPrice ?? 0;
            if (total > 0)
            {
                var status = paid >= total ? "Paid" : paid > 0 ? "PartialPayment" : "Confirmed";
                if (status != reg.Status) reg.UpdateStatus(status);
            }
        }
        await db.SaveChangesAsync(ct);

        // Mail nur, wenn eine höhere Zahlung den Status hebt (nicht bei Korrekturen nach unten)
        if ((reg.PaidAmount ?? 0) > oldPaid && reg.Status != oldStatus && reg.Status is "Paid" or "PartialPayment")
            await QueueStatusEmailAsync(reg, ct);
        return NoContent();
    }

    /// <summary>
    /// Zahlung erfassen (z. B. eine Banküberweisung): addiert den Betrag auf "Gezahlt" und zieht den Status nach — reicht die Summe
    /// für den Endpreis, "Bezahlt" (mit der üblichen Status-Mail), sonst "Teilzahlung". Negative Beträge korrigieren (z. B. eine
    /// falsch zugeordnete Überweisung zurücknehmen), dann ohne Mail. Warteliste, Storno und Übertragung behalten ihren Status.
    /// Mit operationId bucht derselbe Vorgang auch bei Wiederholungen und gleichzeitigen Anfragen nur einmal
    /// (PaymentOperation); ob er gebucht ist, sagt GET /api/payments/operations/{operationId}.
    /// </summary>
    [HttpPost("{id}/payments")]
    [Authorize]
    public async Task<IActionResult> RecordPayment(string slug, Guid id, [FromBody] RecordPaymentRequest request, CancellationToken ct)
    {
        if (request.Amount == 0) return BadRequest(new { error = L.T("registrations.payment.amountMissing") });
        if (request.OperationId == Guid.Empty) return BadRequest(new { error = L.T("registrations.payment.operationInvalid") });

        // Zeilensperre bis zum Commit, erst danach lesen: Gleichzeitige Zahlungen auf dieselbe Anmeldung laufen nacheinander
        // und addieren sich (die InMemory-DB der Tests kennt weder Sperren noch Transaktionen).
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (tx != null) await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Registrations\" WHERE \"Id\" = {id} FOR UPDATE", ct);

        var reg = await LoadWithEventAsync(id, ct);
        if (reg == null || reg.Event?.Slug != slug) return NotFound();
        var known = request.OperationId is { } knownId
            ? await db.PaymentOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == knownId, ct)
            : null;
        if (reg.IsDeleted && known == null) return NotFound();
        if (!await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.MarkPaid, ct))
            return Forbid();
        if (known != null) return await KnownOperationAsync(known, reg, request.Amount, ct);

        var selfServiceIds = await LoadSelfServiceAddonIdsAsync(reg.Id, ct);
        var paid = Math.Max(0, Math.Round((reg.PaidAmount ?? 0) + request.Amount, 2));
        reg.PaidAmount = paid;
        // Preisstufen: Eingangstag der Zahlung entscheidet über den Preis, danach der Endpreis
        PaymentStageLock.Apply(reg, reg.Event!, selfServiceIds, PaymentStageLock.ReceivedOn(request.PaidOn), decreased: request.Amount < 0);
        var total = BuildPriceItems(reg, reg.Event!, selfServiceIds).Sum(p => p.Price);

        var oldStatus = reg.Status;
        if (reg.Status is not ("Cancelled" or "Transferred" or "Waitlisted"))
        {
            var status = total > 0 && paid >= total ? "Paid"
                : paid > 0 ? "PartialPayment"
                : reg.Status is "Paid" or "PartialPayment" ? "Confirmed" : reg.Status;
            if (status != reg.Status) reg.UpdateStatus(status);
        }
        if (request.OperationId is { } operationId)
            db.PaymentOperations.Add(new PaymentOperation { Id = operationId, RegistrationId = reg.Id, Amount = Math.Round(request.Amount, 2) });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (tx != null && request.OperationId != null)
        {
            // Dieselbe Kennung wurde gleichzeitig für eine andere Anmeldung gebucht (bei derselben wartet die Zeilensperre)
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            var other = await db.PaymentOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == request.OperationId, ct);
            if (other == null || await LoadWithEventAsync(id, ct) is not { } current) throw;
            return await KnownOperationAsync(other, current, request.Amount, ct);
        }
        // Ab hier ohne das Token der Anfrage: Bricht der Aufrufer ab, gilt die Buchung trotzdem, dann gehört auch die Mail dazu
        if (tx != null) await tx.CommitAsync(CancellationToken.None);

        // Mail nur, wenn eine Zahlung den Status hebt (nicht bei Korrekturen)
        if (request.Amount > 0 && reg.Status != oldStatus && reg.Status is "Paid" or "PartialPayment")
            await QueueStatusEmailAsync(reg, CancellationToken.None);

        return Ok(new { reg.Status, PaidAmount = paid, Total = total, Outstanding = total - paid, Duplicate = false });
    }

    private Task<Registration?> LoadWithEventAsync(Guid id, CancellationToken ct) => db.Registrations
        .Include(r => r.Event).ThenInclude(e => e.ParticipantCategories)
        .Include(r => r.Event).ThenInclude(e => e.AdditionalBookings)
        .FirstOrDefaultAsync(r => r.Id == id, ct);

    // Bekannte Vorgangskennung: nichts buchen, keine Mail. Passt sie zu Anmeldung und Betrag, kommt der aktuelle Stand zurück.
    private async Task<IActionResult> KnownOperationAsync(PaymentOperation known, Registration reg, decimal amount, CancellationToken ct)
    {
        if (known.RegistrationId != reg.Id || known.Amount != Math.Round(amount, 2))
            return Conflict(new { error = L.T("registrations.payment.operationMismatch"), code = "operation_mismatch" });
        var paid = reg.PaidAmount ?? 0;
        var total = BuildPriceItems(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct)).Sum(p => p.Price);
        return Ok(new { reg.Status, PaidAmount = paid, Total = total, Outstanding = total - paid, Duplicate = true });
    }

    // Dedizierter Endpunkt für "Am Check-In als bezahlt markieren" (Web-Check-In-Ansicht)
    // — bewusst getrennt vom generischen PATCH .../status oben, das
    // unverändert bleibt und nie einen Conzahlerzuschlag berechnet. Nur wer über diesen
    // Weg bezahlt (an der Tür statt vorab), bekommt den je Kategorie konfigurierten
    // Zuschlag aufgeschlagen, sofern das Check-In-Personal ihn nicht erlässt. Absoluter
    // Routen-Override (wie EventsController.GetDetailAdmin), damit die URL sich neben
    // CheckIn/UndoCheckIn in CheckInController einreiht, obwohl die Implementierung hier
    // liegt (Wiederverwendung von BuildPriceItems/LoadSelfServiceAddonIdsAsync/QueueStatusEmailAsync).
    [HttpPost("~/api/checkin/{slug}/participants/{id}/mark-paid")]
    [EventAccess(EventRights.CheckIn | EventRights.Payments, GlobalRoles = "Admin,Registrar,CheckIn")]
    public async Task<IActionResult> MarkPaidAtCheckIn(string slug, Guid id, [FromBody] CheckInPaymentRequest request, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
                .ThenInclude(e => e.ParticipantCategories)
            .Include(r => r.Event)
                .ThenInclude(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null || reg.Event?.Slug != slug) return NotFound();

        if (!reg.Event!.CheckInCanEditTickets && await IsCheckInOnlyAsync(reg.EventId, ct))
            return Forbid();

        if (!await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.MarkPaid, ct))
            return Forbid();

        // Gelöschte, stornierte und übertragene Tickets werden an der Tür nicht wieder „bezahlt“ (und damit einlassbar).
        // Gleiche Regel wie in der App (CheckInSyncService); wer so ein Ticket zurückholen will, macht das in der Ticketverwaltung.
        if (reg.IsDeleted || reg.Status is "Cancelled" or "Transferred")
            return Conflict(new { error = L.T("checkin.ticket.invalid", ("status", CheckInSyncService.StatusLabel(reg))) });

        var category = reg.Event!.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
        var selfServiceIds = await LoadSelfServiceAddonIdsAsync(reg.Id, ct);
        var amount = BuildPriceItems(reg, reg.Event!, selfServiceIds).Sum(p => p.Price);

        // Schon an der Tür kassierter Zuschlag (Teilzahlung, danach nachgebucht) bleibt kassiert — Erlassen gilt dann nicht mehr.
        // Ist der Barzahlerzuschlag der Veranstaltung aus, kommt keiner neu dazu.
        var surchargeApplied = category?.HasOnSitePaymentSurcharge == true
            && ((EventModules.CashSurchargeOn(reg.Event!) && !request.WaiveSurcharge) || reg.PaidSurcharge is > 0);
        if (surchargeApplied) amount += category!.OnSitePaymentSurchargeAmount ?? 0;

        var depositAmount = reg.Event!.HasDeposit ? (category?.DepositAmount ?? reg.Event!.UniformDepositAmount ?? 0) : 0;
        amount += depositAmount;

        reg.UpdateStatus("Paid");
        // Nie weniger als schon gezahlt (z. B. Überzahlung per Überweisung)
        reg.PaidAmount = Math.Max(amount, reg.PaidAmount ?? 0);
        reg.PaidSurcharge = surchargeApplied ? category!.OnSitePaymentSurchargeAmount ?? 0 : 0;
        reg.PaidDeposit = depositAmount;
        // Preisstufen: an der Tür bezahlt = heute
        PaymentStageLock.Apply(reg, reg.Event!, selfServiceIds, PriceStages.Today());
        await db.SaveChangesAsync(ct);

        await QueueStatusEmailAsync(reg, ct);

        return Ok(new { reg.Status, reg.PaidAmount, surchargeApplied });
    }

    // Belegt dieser Status einen Platz im Kontingent? (Warteliste, storniert und übertragen nicht)
    private static bool OccupiesPlace(string status) => status is not ("Waitlisted" or "Cancelled" or "Transferred");

    // Nur Check-In-Personal: Rolle "CheckIn" ohne eine, die Tickets verwaltet. Mit einer Freigabe für Tickets oder Zahlungen der
    // Veranstaltung gilt das nicht, dann zählen diese Rechte.
    private async Task<bool> IsCheckInOnlyAsync(Guid eventId, CancellationToken ct) =>
        User.IsInRole("CheckIn") && !User.IsInRole("Admin") && !User.IsInRole("Registrar") && !User.IsInRole("Ticketverwaltung")
        && (await permissionService.EventRightsAsync(User, eventId, ct) & (EventRights.Tickets | EventRights.Payments)) == 0;

    [HttpPatch("{id}/assigned-group")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> UpdateAssignedGroup(string slug, Guid id, [FromBody] AssignedGroupRequest request, CancellationToken ct)
    {
        var reg = await db.Registrations.FindAsync([id], ct);
        if (reg == null) return NotFound();
        var changed = PlayerGroup.Key(reg.AssignedGroup) != PlayerGroup.Key(request.AssignedGroup);
        reg.AssignedGroup = await PlayerGroupList.CanonicalAsync(db, request.AssignedGroup, ct);
        await db.SaveChangesAsync(ct);
        if (changed) await PlayerGroupList.RememberAsync(db, reg.AssignedGroup, ct);
        return NoContent();
    }

    [HttpPatch("{id}/assigned-room")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> UpdateAssignedRoom(string slug, Guid id, [FromBody] AssignedRoomRequest request, CancellationToken ct)
    {
        var reg = await db.Registrations.FindAsync([id], ct);
        if (reg == null) return NotFound();
        reg.AssignedRoom = string.IsNullOrWhiteSpace(request.AssignedRoom) ? null : request.AssignedRoom.Trim();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{id}")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> UpdateRegistration(string slug, Guid id, [FromBody] UpdateRegistrationRequest request, CancellationToken ct)
    {
        var reg = await LoadWithEventAsync(id, ct);
        if (reg == null) return NotFound();
        // Ticketart nur aus dieser Veranstaltung: An ihr hängen Preis, Zielkonto und die Rechte an der Anmeldung
        if (request.ParticipantCategoryId != reg.ParticipantCategoryId
            && !await db.EventParticipantCategories.AnyAsync(c => c.Id == request.ParticipantCategoryId && c.EventId == reg.EventId, ct))
            return BadRequest(new { error = L.T("registrations.category.goneInEvent") });
        // Die Mailadresse bestimmt, wohin Bestätigung und Zugangscode gehen: Ändern darf sie nur, wer den Zugangscode ohnehin
        // sehen darf. Sonst ließe sich der Code über "Bestätigung erneut senden" an die eigene Adresse holen.
        if (!string.Equals(request.Email.Trim(), reg.Email, StringComparison.OrdinalIgnoreCase)
            && !await CryptCodeAccess.CanSeeAsync(User, permissionService, reg.EventId, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = L.T("registrations.email.changeNeedsAccessCode") });

        var characterBefore = CharacterEditing.Snapshot.Of(reg);
        reg.FirstName = request.FirstName.Trim();
        reg.LastName = request.LastName.Trim();
        reg.Email = request.Email.Trim().ToLowerInvariant();
        reg.Address = request.Address.Trim();
        reg.BirthDate = DateTime.SpecifyKind(request.BirthDate, DateTimeKind.Utc);
        var categoryChanged = reg.ParticipantCategoryId != request.ParticipantCategoryId;
        reg.ParticipantCategoryId = request.ParticipantCategoryId;
        reg.ImportantInfo = string.IsNullOrWhiteSpace(request.ImportantInfo) ? null : request.ImportantInfo.Trim();
        reg.CategoryInfo = string.IsNullOrWhiteSpace(request.CategoryInfo) ? null : request.CategoryInfo.Trim();
        reg.AdditionalBookingIdsJson = request.AdditionalBookingIds?.Count > 0
            ? JsonSerializer.Serialize(request.AdditionalBookingIds)
            : null;
        reg.CharacterName = string.IsNullOrWhiteSpace(request.CharacterName) ? null : request.CharacterName.Trim();
        var groupChanged = await CharacterEditing.SetGroupAsync(db, reg, request.CharacterGroup, ct);
        reg.CharacterDescription = string.IsNullOrWhiteSpace(request.CharacterDescription) ? null : request.CharacterDescription.Trim();
        reg.TransferNote = string.IsNullOrWhiteSpace(request.TransferNote) ? null : request.TransferNote.Trim();

        // Rabatte per Orga entfernen (KeepDiscountIds = welche bleiben) oder hinzufügen (AddDiscountOptionIds, mit den aktuellen
        // Beträgen der Option für die Ticketart). Die Orga ist an Konto, Rolle und Begründung nicht gebunden. null = unverändert.
        if (request.KeepDiscountIds != null || request.AddDiscountOptionIds != null)
        {
            var current = await db.RegistrationDiscounts.Where(d => d.RegistrationId == reg.Id).OrderBy(d => d.CreatedAt).ToListAsync(ct);
            var kept = request.KeepDiscountIds == null ? current : current.Where(d => request.KeepDiscountIds.Contains(d.Id)).ToList();
            db.RegistrationDiscounts.RemoveRange(current.Except(kept));
            var addIds = request.AddDiscountOptionIds?.Distinct().Where(o => kept.All(d => d.DiscountOptionId != o)).ToList() ?? [];
            if (addIds.Count > 0)
            {
                var options = await db.EventDiscountOptions.Where(o => o.EventId == reg.EventId && addIds.Contains(o.Id)).ToListAsync(ct);
                if (options.Count != addIds.Count)
                    return BadRequest(new { error = L.T("pricing.discount.optionGone") });
                var addedAt = DateTime.UtcNow;
                foreach (var (option, index) in options.OrderBy(o => o.SortOrder).Select((o, i) => (o, i)))
                {
                    if (DiscountRules.AmountFor(option, reg.ParticipantCategoryId) is not decimal amount)
                        return BadRequest(new { error = L.T("pricing.discount.notForCategory", ("label", string.IsNullOrWhiteSpace(option.Label) ? L.T("pricing.discount.defaultLabel") : option.Label)) });
                    var added = new RegistrationDiscount
                    {
                        Id = Guid.NewGuid(), RegistrationId = reg.Id, DiscountOptionId = option.Id,
                        Label = option.Label.Trim(), Amount = amount, CreatedAt = addedAt.AddMilliseconds(index),
                    };
                    db.RegistrationDiscounts.Add(added);
                    kept.Add(added);
                }
            }
            RegistrationPricing.SyncDiscountTotal(reg, kept);
        }

        // Preisstufen: Ein festgeschriebener Preis gilt nur für die Ticketart, für die er gezahlt wurde. Nach einem Wechsel
        // wird für die neue Ticketart mit dem heutigen Tag neu geprüft.
        if (categoryChanged && reg.StagePriceLocked != null)
        {
            PaymentStageLock.Unlock(reg);
            PaymentStageLock.Apply(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct), PriceStages.Today());
        }

        CharacterEditing.Record(db, reg, characterBefore, CharacterEditing.Now(), Actor());
        await db.SaveChangesAsync(ct);
        if (groupChanged) await PlayerGroupList.RememberAsync(db, reg.CharacterGroup, ct);
        return NoContent();
    }

    [HttpPatch("{id}/character-type")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> UpdateCharacterType(string slug, Guid id, [FromBody] CharacterTypeRequest request, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();

        var characterBefore = CharacterEditing.Snapshot.Of(reg);
        reg.CharacterType = string.IsNullOrWhiteSpace(request.CharacterType) ? null : request.CharacterType.Trim();
        CharacterEditing.Record(db, reg, characterBefore, CharacterEditing.Now(), Actor());

        if (await RequiresApplicationAsync(reg.CharacterType, ct))
        {
            reg.ApplicationRequestedAt ??= DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            await QueueApplicationRequiredEmailAsync(reg, ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    // Wer aus der Orga etwas geändert hat (Verlauf der Charakterdaten)
    private string Actor() => User?.FindFirstValue(ClaimTypes.Email) ?? User?.Identity?.Name ?? L.T("registrations.character.changedByOrganisers");

    /// <summary>Darf die teilnehmende Person ihre Charakterdaten anpassen? null = wie die Veranstaltung, sonst freigeschaltet/gesperrt.</summary>
    [HttpPatch("{id:guid}/character-edit")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> SetCharacterEdit(string slug, Guid id, [FromBody] CharacterEditRequest request, CancellationToken ct)
    {
        var reg = await db.Registrations.FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (reg == null) return NotFound();
        reg.CharacterEditOverride = request.Override;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Verlauf der Charakterdaten, neueste zuerst. Was zusammen gespeichert wurde, steht in einem Eintrag.</summary>
    [HttpGet("{id:guid}/character-history")]
    [EventAccess(EventRights.Tickets | EventRights.Payments | EventRights.Applications, GlobalRoles = MailLogRoles)]
    public async Task<IActionResult> GetCharacterHistory(string slug, Guid id, CancellationToken ct)
    {
        if (!await db.Registrations.AnyAsync(r => r.Id == id && r.Event.Slug == slug, ct)) return NotFound();
        var rows = await db.RegistrationCharacterChanges.AsNoTracking().Where(c => c.RegistrationId == id).ToListAsync(ct);
        return Ok(rows
            .GroupBy(c => new { c.ChangedAt, c.ByParticipant, c.ChangedBy })
            .OrderByDescending(g => g.Key.ChangedAt)
            .Select(g => new
            {
                g.Key.ChangedAt, g.Key.ByParticipant, g.Key.ChangedBy,
                Changes = g.OrderBy(c => Array.IndexOf(CharacterFields, c.Field)).Select(c => new { c.Field, c.OldValue, c.NewValue }),
            }));
    }

    private static readonly string[] CharacterFields = ["type", "application", "reviewNote", "name", "group", "assignedGroup", "description"];

    /// <summary>Markierung "Charakter geändert" abhaken. Hat die Person seit dem Anzeigen wieder etwas geändert, bleibt sie stehen.</summary>
    [HttpPost("{id:guid}/character-history/seen")]
    [EventAccess(EventRights.Tickets | EventRights.Applications, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> MarkCharacterChangeSeen(string slug, Guid id, [FromBody] CharacterSeenRequest request, CancellationToken ct)
    {
        var reg = await db.Registrations.FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (reg == null) return NotFound();
        if (reg.CharacterChangedAt is { } changed)
        {
            if (changed > request.ChangedAt.ToUniversalTime())
                return Conflict(new { code = "changed", error = L.T("registrations.character.changedMeanwhile") });
            reg.CharacterChangedAt = null;
            await db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    // ── Überbuchte Zusatzbuchungen ─────────────────────────────────────────────

    /// <summary>Wer liegt bei dieser Zusatzbuchung über der Platzgrenze? Die zuletzt gebuchten — sie kämen beim Auflösen auf die
    /// Warteliste der Zusatzbuchung.</summary>
    [HttpGet("addon-overbooking/{addonId:guid}")]
    [EventAccess(EventRights.Admin, GlobalRoles = "Admin,EventManager")]
    public async Task<IActionResult> GetAddonOverbooking(string slug, Guid addonId, CancellationToken ct)
    {
        var eventId = await db.Events.Where(e => e.Slug == slug).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        var addon = await db.EventAdditionalBookings.FirstOrDefaultAsync(b => b.Id == addonId && b.EventId == eventId, ct);
        if (addon == null) return NotFound();
        var over = await AddonOccupancy.OverbookedAsync(db, addon, ct);
        return Ok(over.Select(h => new { h.RegistrationId, h.FirstName, h.LastName, h.Status, h.Rebooked, h.BookedAt }));
    }

    /// <summary>Überbuchung auflösen: die zuletzt gebuchten über der Grenze kommen auf die Warteliste der Zusatzbuchung (werden
    /// nicht mehr berechnet und rücken nach, sobald ein Platz frei wird).</summary>
    [HttpPost("addon-overbooking/{addonId:guid}/resolve")]
    [EventAccess(EventRights.Admin, GlobalRoles = "Admin,EventManager")]
    public async Task<IActionResult> ResolveAddonOverbooking(string slug, Guid addonId, CancellationToken ct)
    {
        var eventId = await db.Events.Where(e => e.Slug == slug).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        var addon = await db.EventAdditionalBookings.FirstOrDefaultAsync(b => b.Id == addonId && b.EventId == eventId, ct);
        if (addon == null) return NotFound();
        var over = await AddonOccupancy.OverbookedAsync(db, addon, ct);
        foreach (var h in over) await AddonOccupancy.MoveToWaitlistAsync(db, h, addon.Id, ct);
        await db.SaveChangesAsync(ct);
        await AddonOccupancy.RenumberWaitlistAsync(db, addon.Id, ct);
        await db.SaveChangesAsync(ct);
        return Ok(new { moved = over.Count });
    }

    // ── Hilfsmethoden ──────────────────────────────────────────────────────────

    private Task QueueConfirmationEmailAsync(Event ev, Registration reg, CancellationToken ct, IReadOnlyList<string>? waitlistedAddons = null) =>
        mailer.QueueConfirmationEmailAsync(ev, reg, ct, waitlistedAddons);

    private Task QueueStatusEmailAsync(Registration reg, CancellationToken ct) => mailer.QueueStatusEmailAsync(reg, ct);

    private async Task QueueApplicationRequiredEmailAsync(Registration reg, CancellationToken ct)
    {
        var rule = await emailConfig.GetRuleAsync("ApplicationRequired", ct);
        if (!rule.Enabled) return;

        var (_, _, applicationUrl) = await BuildUrlsAsync(reg, ct);
        var ev = reg.Event!;

        EmailContent content;
        using (RegistrationMailer.LanguageOf(reg))
            content = emailTemplates.ApplicationRequired(
                EventText.Title(ev), reg.FirstName, L.Content(reg.CharacterType!), applicationUrl, reg.CryptCode);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.applicationRequired", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "ApplicationRequired",
            sendImmediately: rule.SendImmediately, ct: ct);
    }

    // Liegt im RegistrationMailer, weil auch die Zulassung in einer Bewerbungsveranstaltung das Ticket bestätigt
    private Task QueueConfirmedEmailAsync(Registration reg, CancellationToken ct) => mailer.QueueConfirmedEmailAsync(reg, paymentRecipients, ct);

    [HttpDelete("{id}")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> DeleteRegistration(string slug, Guid id, [FromQuery] bool sendEmail = false, CancellationToken ct = default)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();

        reg.IsDeleted = true;
        reg.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (sendEmail)
            await QueueDeletionEmailAsync(reg, ct);

        return NoContent();
    }

    [HttpDelete("{id}/selfservice-addons/{addonId}")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> DeleteSelfServiceAddon(string slug, Guid id, Guid addonId, CancellationToken ct)
    {
        var booking = await db.RegistrationAddons
            .FirstOrDefaultAsync(ra => ra.RegistrationId == id && ra.AdditionalBookingId == addonId, ct);
        if (booking == null) return NotFound();
        db.RegistrationAddons.Remove(booking);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Gebühr selbst stornierter Zusatzbuchungen erlassen (Orga-Kulanz): die Preiszeile entfällt
    [HttpDelete("{id}/addon-cancellation-fee")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> WaiveAddonCancellationFee(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations.FirstOrDefaultAsync(r => r.Id == id && r.Event.Slug == slug, ct);
        if (reg == null) return NotFound();
        reg.AddonCancellationFee = null;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id}/restore")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> RestoreRegistration(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations.FindAsync([id], ct);
        if (reg == null) return NotFound();

        reg.IsDeleted = false;
        reg.DeletedAt = null;
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    [HttpPost("{id}/resend-confirmation")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> ResendConfirmation(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
                .ThenInclude(e => e.ParticipantCategories)
            .Include(r => r.Event)
                .ThenInclude(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();

        var ev = reg.Event!;
        var (_, portalUrl, applicationUrl) = await BuildUrlsAsync(reg, ct);
        // Wie beim ersten Versand (RegistrationMailer): In einer Bewerbungsveranstaltung mit dem Link zur Bewerbung
        var eventApplication = ev.IsApplicationEvent && reg.ApplicationRequestedAt != null && reg.Status == "Pending";
        var needsApplication = eventApplication || await RequiresApplicationAsync(reg.CharacterType, ct);

        EmailContent content;
        using (RegistrationMailer.LanguageOf(reg))
            content = emailTemplates.RegistrationConfirmation(
                EventText.Title(ev), reg.FirstName, reg.CryptCode,
                portalUrl, needsApplication, applicationUrl, reg.CreatedAt, reg.TicketNumber, eventApplication: eventApplication);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.confirmationAgain", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "Confirmation",
            sendImmediately: false, ct: ct);

        return NoContent();
    }

    // Ticketkennung neu ausstellen (z.B. weil ein Foto des QR-Codes kursiert) — der alte Code ist
    // danach ungültig. Geht die Kennung per Mail raus und ist das Ticket bezahlt, kommt die Mail
    // "Zahlung eingegangen" mit dem neuen Code erneut.
    [HttpPost("{id}/reissue-check-in-token")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> ReissueCheckInToken(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations.Include(r => r.Event).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null || reg.Event?.Slug != slug) return NotFound();

        reg.CheckInToken = Guid.NewGuid();
        await db.SaveChangesAsync(ct);

        var mailed = reg.Status == "Paid" && TicketCode.InEmail(reg.Event);
        if (mailed) await QueueStatusEmailAsync(reg, ct);

        return Ok(new { mailed });
    }

    [HttpPost("{id}/request-application")]
    [EventAccess(EventRights.Tickets | EventRights.Applications, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> RequestApplication(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();

        var ev = reg.Event!;
        var (_, _, applicationUrl) = await BuildUrlsAsync(reg, ct);
        EmailContent content;
        using (RegistrationMailer.LanguageOf(reg))
        {
            var characterType = reg.CharacterType != null ? L.Content(reg.CharacterType) : L.T("registrations.character.specialCharacter");
            content = emailTemplates.ApplicationRequired(
                EventText.Title(ev), reg.FirstName, characterType, applicationUrl, reg.CryptCode, eventApplication: ev.IsApplicationEvent);
        }

        reg.ApplicationRequestedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.applicationRequested", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "ApplicationRequired",
            sendImmediately: false, ct: ct);

        return NoContent();
    }

    // ── Mail-Protokoll einer Anmeldung ─────────────────────────────────────────

    /// <summary>Mails zu einer Anmeldung aus dem Postausgang, neueste zuerst: gesendet, wartend oder fehlgeschlagen.
    /// Zurückgezogene (Superseded) fehlen, sie sind nie rausgegangen. Titel ist die Beschriftung ohne den Namen.</summary>
    [HttpGet("{id:guid}/emails")]
    [EventAccess(EventRights.Tickets | EventRights.Payments | EventRights.Applications, GlobalRoles = MailLogRoles)]
    public async Task<IActionResult> GetEmails(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations.Where(r => r.Id == id && r.Event!.Slug == slug)
            .Select(r => new { r.FirstName, r.LastName }).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound();

        var mails = await db.EmailOutbox
            .Where(e => e.RegistrationId == id && e.Status != "Superseded")
            .OrderByDescending(e => e.SentAt ?? e.CreatedAt)
            .Select(e => new { e.Id, e.Label, e.Subject, e.Status, e.CreatedAt, e.SentAt })
            .ToListAsync(ct);
        var suffix = $" — {reg.FirstName} {reg.LastName}";
        return Ok(mails.Select(m => new
        {
            m.Id,
            Title = string.IsNullOrWhiteSpace(m.Label) ? m.Subject : m.Label.EndsWith(suffix) ? m.Label[..^suffix.Length] : m.Label,
            m.Subject, m.Status, m.CreatedAt, m.SentAt,
        }));
    }

    /// <summary>Der verschickte Text einer Mail. Ohne das Recht "Zugangscode sehen" ist der Zugangscode geschwärzt
    /// (er steckt im Link zu "Meine Buchung"). Ticketcode-Bilder hängen erst beim Versand an und fehlen hier.</summary>
    [HttpGet("{id:guid}/emails/{mailId:guid}")]
    [EventAccess(EventRights.Tickets | EventRights.Payments | EventRights.Applications, GlobalRoles = MailLogRoles)]
    public async Task<IActionResult> GetEmail(string slug, Guid id, Guid mailId, CancellationToken ct)
    {
        var reg = await db.Registrations.Where(r => r.Id == id && r.Event!.Slug == slug)
            .Select(r => new { r.CryptCode, r.EventId }).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound();
        var cryptCode = reg.CryptCode;

        var mail = await db.EmailOutbox
            .Where(e => e.Id == mailId && e.RegistrationId == id && e.Status != "Superseded")
            .Select(e => new { e.Subject, e.HtmlBody, e.To, e.Status, e.CreatedAt, e.SentAt })
            .FirstOrDefaultAsync(ct);
        if (mail == null) return NotFound();

        var (subject, html) = (mail.Subject, mail.HtmlBody);
        if (cryptCode.Length > 0 && !await CryptCodeAccess.CanSeeAsync(User, permissionService, reg.EventId, ct))
        {
            subject = subject.Replace(cryptCode, "••••••", StringComparison.OrdinalIgnoreCase);
            html = html.Replace(cryptCode, "••••••", StringComparison.OrdinalIgnoreCase);
        }
        return Ok(new { Subject = subject, Html = html, mail.To, mail.Status, mail.CreatedAt, mail.SentAt });
    }

    // ── DSGVO-Auskunft ─────────────────────────────────────────────────────────

    /// <summary>DSGVO-Auskunft (Art. 15/20) zur Adresse dieser Anmeldung als ZIP (JSON + HTML) — umfasst alle Veranstaltungen und
    /// ein Benutzerkonto mit dieser Adresse. Deshalb nicht je Ticketart, sondern nur mit "Bestätigen & Stornieren (alle)"
    /// (RoleConfig.CanManageAllRegistrations) oder Admin. Jeder Export wird protokolliert (wer, wann, welche Adresse).</summary>
    [HttpGet("{id:guid}/data-export")]
    [Authorize(Roles = "Admin,Registrar,Ticketverwaltung")]
    public async Task<IActionResult> DataExport(string slug, Guid id, [FromServices] ILogger<RegistrationsController> logger, CancellationToken ct)
    {
        var email = await db.Registrations.Where(r => r.Id == id && r.Event!.Slug == slug)
            .Select(r => r.Email).FirstOrDefaultAsync(ct);
        if (email == null) return NotFound();
        var perms = await permissionService.GetPermissionsAsync(User, ct);
        if (!perms.IsAdmin && !perms.CanManageAllRegistrations) return Forbid();

        var now = DateTime.UtcNow;
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var json = await PersonalDataExport.BuildJsonAsync(db, email, siteUrl, now, ct);

        logger.LogInformation("DSGVO-Auskunft exportiert von {User} ({UserId}) für {Email} (Anmeldung {RegistrationId})",
            User.Identity?.Name, User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, email, id);
        Response.Headers.CacheControl = "no-store";
        return File(PersonalDataExport.Zip(json), "application/zip", PersonalDataExport.FileName(now));
    }

    // Ticketübertragung: Link zum Übernahme-Formular erneut an die Ersatzperson schicken (neuer Link, der vorige wird ungültig)
    [HttpPost("{id}/transfer-link")]
    [EventAccess(EventRights.Tickets, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> ResendTransferLink(string slug, Guid id, [FromServices] IEmailService emailService, CancellationToken ct)
    {
        var reg = await db.Registrations.Include(r => r.Event).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();
        if (reg.TransferTokenHash == null || string.IsNullOrWhiteSpace(reg.TransferRequestEmail))
            return Conflict(new { error = L.T("registrations.transfer.noneOpen") });
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (!TicketTransfers.StillPossible(reg, reg.Event!, settings, DateTime.UtcNow))
            return Conflict(new { error = L.T("registrations.transfer.deadlinePassed") });
        return await TicketTransfers.SendLinkAsync(db, emailService, config, reg, reg.Event!, settings, ct, inRegistrationLanguage: true) is { } failure
            ? MailFailed.Result(L.T("registrations.transfer.earlierLinkStillValid", ("message", failure.Message)))
            : NoContent();
    }

    [HttpPost("{id}/resend-payment-request")]
    [EventAccess(EventRights.Tickets | EventRights.Payments, GlobalRoles = TicketRoles)]
    public async Task<IActionResult> ResendPaymentRequest(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event)
                .ThenInclude(e => e.ParticipantCategories)
            .Include(r => r.Event)
                .ThenInclude(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();

        var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);

        if (payment == null)
            return UnprocessableEntity(new { error = L.T("registrations.payment.noRecipient") });
        payment = payment.ForEvent(reg.Event!);

        var (_, portalUrl, _) = await BuildUrlsAsync(reg, ct);
        var ev = reg.Event!;
        var selfServiceIds = await LoadSelfServiceAddonIdsAsync(reg.Id, ct);
        var items = BuildPriceItems(reg, ev, selfServiceIds);
        if (items.Sum(p => p.Price) <= 0)
            return UnprocessableEntity(new { error = L.T("registrations.payment.nothingToPay") });

        // Die erste Zahlungsaufforderung von Hand startet die Zahlungsfrist, wenn sie nicht schon mit der Bestätigung lief.
        reg.StartPaymentPeriod();
        await db.SaveChangesAsync(ct);

        var content = mailer.PaymentRequestFor(reg, ev, portalUrl, selfServiceIds, payment, reg.PaymentPeriodStartedAt);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.paymentRequest", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "PaymentRequest",
            sendImmediately: false, ct: ct);

        return NoContent();
    }

    [HttpPost("{id}/test-payment-request")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> TestPaymentRequest(string slug, Guid id, [FromBody] TestPaymentRequestBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Email))
            return BadRequest(new { error = L.T("registrations.payment.emailRequired") });

        var reg = await db.Registrations
            .Include(r => r.Event)
                .ThenInclude(e => e!.ParticipantCategories)
            .Include(r => r.Event)
                .ThenInclude(e => e!.AdditionalBookings)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg == null) return NotFound();

        var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);

        if (payment == null)
            return UnprocessableEntity(new { error = L.T("registrations.payment.noRecipient") });
        payment = payment.ForEvent(reg.Event!);

        var (_, portalUrl, _) = await BuildUrlsAsync(reg, ct);
        var ev = reg.Event!;
        var selfServiceIds = await LoadSelfServiceAddonIdsAsync(reg.Id, ct);

        // Testmail an die eigene Adresse: so, wie die Person der Anmeldung sie bekäme (in ihrer Sprache)
        var content = mailer.PaymentRequestFor(reg, ev, portalUrl, selfServiceIds, payment, registrationDate: null, isTest: true);

        var failure = await emailOutbox.QueueAsync(
            to: body.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.paymentRequestTest", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "PaymentRequest",
            sendImmediately: true, ct: ct, noResend: true);

        return failure == null ? NoContent() : MailFailed.Result(failure.Message);
    }

    private const string LateFeeMailType = "LateFeePaymentRequest";

    /// <summary>Spätzahlerzuschlag von Hand anwenden: nur im Verzug und mit dem Betrag aus der Veranstaltung (LateFees).
    /// Dabei kommt eine Zahlungsaufforderung in den Postausgang.</summary>
    [HttpPost("{id}/late-fee")]
    [Authorize]
    public async Task<IActionResult> ApplyLateFee(string slug, Guid id, CancellationToken ct)
    {
        var reg = await LoadForPaymentAsync(slug, id, ct);
        if (reg == null) return NotFound();
        if (!await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.MarkPaid, ct))
            return Forbid();
        if (reg.Status is "Cancelled" or "Transferred") return BadRequest(new { error = L.T("registrations.ticketInactive") });

        if (reg.LateFeeAmount != null) return BadRequest(new { error = L.T("registrations.lateFee.alreadyApplied") });

        var amount = reg.Status is "Paid" or "Waitlisted" ? null : LateFees.DueAmount(reg.Event!,
            reg.Event!.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId),
            reg.PaymentPeriodStartedAt, await LoadPaymentDeadlineDaysAsync(ct), DateTime.UtcNow);
        if (amount != null && BuildPriceItems(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct)).Sum(p => p.Price) - (reg.PaidTowardsPrice ?? 0) <= 0)
            amount = null;
        if (amount == null) return BadRequest(new { error = L.T("registrations.lateFee.notDue") });

        reg.LateFeeAmount = Math.Round(amount.Value, 2);
        reg.LateFeeAppliedAt = DateTime.UtcNow;
        await SyncPaidStatusAsync(reg, ct);
        await db.SaveChangesAsync(ct);
        var mailQueued = await QueueLateFeePaymentRequestAsync(reg, reg.Event!, ct);
        return Ok(new { reg.LateFeeAmount, reg.Status, mailQueued });
    }

    /// <summary>Spätzahlerzuschlag erlassen.</summary>
    [HttpDelete("{id}/late-fee")]
    [Authorize]
    public async Task<IActionResult> RemoveLateFee(string slug, Guid id, CancellationToken ct)
    {
        var reg = await LoadForPaymentAsync(slug, id, ct);
        if (reg == null) return NotFound();
        if (!await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.MarkPaid, ct))
            return Forbid();

        reg.LateFeeAmount = null;
        reg.LateFeeAppliedAt = null;
        await SyncPaidStatusAsync(reg, ct);
        await db.SaveChangesAsync(ct);
        await SupersedeLateFeeMailsAsync(reg.Id, ct);
        return Ok(new { reg.Status });
    }

    /// <summary>Allen im Verzug mit offenem Betrag den Zuschlag aus der Veranstaltung berechnen, soweit das Recht reicht.
    /// Je Zuschlag kommt eine Zahlungsaufforderung in den Postausgang.</summary>
    [HttpPost("late-fees/apply-overdue")]
    [Authorize]
    public async Task<IActionResult> ApplyOverdueLateFees(string slug, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();
        var allowedCategories = new HashSet<Guid>();
        foreach (var category in ev.ParticipantCategories)
            if (await permissionService.HasTicketPermissionAsync(User, category.Id, TicketAction.MarkPaid, ct)) allowedCategories.Add(category.Id);
        if (allowedCategories.Count == 0) return Forbid();

        var templateDays = await LoadPaymentDeadlineDaysAsync(ct);
        var regs = await db.Registrations
            .Where(r => r.EventId == ev.Id && !r.IsDeleted && r.LateFeeAmount == null
                && r.Status != "Paid" && r.Status != "Cancelled" && r.Status != "Transferred" && r.Status != "Waitlisted")
            .ToListAsync(ct);

        var applied = 0;
        var mailsQueued = 0;
        foreach (var reg in regs)
        {
            var amount = LateFees.DueAmount(ev, ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId), reg.PaymentPeriodStartedAt, templateDays, DateTime.UtcNow);
            if (amount == null) continue;
            if (!allowedCategories.Contains(reg.ParticipantCategoryId)) continue;
            var total = BuildPriceItems(reg, ev, await LoadSelfServiceAddonIdsAsync(reg.Id, ct)).Sum(p => p.Price);
            if (total - (reg.PaidTowardsPrice ?? 0) <= 0) continue;
            reg.LateFeeAmount = amount;
            reg.LateFeeAppliedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            applied++;
            if (await QueueLateFeePaymentRequestAsync(reg, ev, ct)) mailsQueued++;
        }
        return Ok(new { applied, mailsQueued });
    }

    /// <summary>Ticket wegen zu lange ausstehender Zahlung für ungültig erklären: Es wird storniert (Platz frei, am Einlass
    /// abgelehnt), der Grund bleibt intern. Zurück geht es über einen normalen Statuswechsel.</summary>
    [HttpPost("{id}/invalidate")]
    [Authorize]
    public async Task<IActionResult> Invalidate(string slug, Guid id, [FromBody] InvalidateRequest request, CancellationToken ct)
    {
        var reg = await LoadForPaymentAsync(slug, id, ct);
        if (reg == null) return NotFound();
        if (!await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.Cancel, ct))
            return Forbid();
        if (reg.Status is "Cancelled" or "Transferred") return BadRequest(new { error = L.T("registrations.ticketInactive") });

        reg.UpdateStatus("Cancelled");
        reg.InvalidatedAt = DateTime.UtcNow;
        reg.InvalidReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        await db.SaveChangesAsync(ct);
        await SupersedeLateFeeMailsAsync(reg.Id, ct);
        if (request.SendEmail) await QueueStatusEmailAsync(reg, ct);
        return Ok(new { reg.Status, reg.InvalidatedAt });
    }

    // Zahlungsaufforderung nach dem Zuschlag: Sie wartet im Postausgang und nennt eine neue Frist ab heute, weil die alte vorbei ist.
    // Ohne Zahlungsempfänger mit IBAN entsteht keine Mail.
    private async Task<bool> QueueLateFeePaymentRequestAsync(Registration reg, Event ev, CancellationToken ct)
    {
        var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);
        if (payment == null) return false;

        var (_, portalUrl, _) = await BuildUrlsAsync(reg, ct);
        var content = mailer.PaymentRequestFor(reg, ev, portalUrl, await LoadSelfServiceAddonIdsAsync(reg.Id, ct), payment.ForEvent(ev), DateTime.UtcNow);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.lateFeePaymentRequest", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: LateFeeMailType,
            sendImmediately: false, ct: ct);
        return true;
    }

    // Erlassen oder ungültig erklärt: Eine noch wartende oder fehlgeschlagene Aufforderung darf nicht mehr rausgehen.
    private Task SupersedeLateFeeMailsAsync(Guid registrationId, CancellationToken ct) =>
        db.EmailOutbox
            .Where(e => e.RegistrationId == registrationId && e.EmailType == LateFeeMailType && (e.Status == "Pending" || e.Status == "Failed"))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, "Superseded"), ct);

    private async Task<Registration?> LoadForPaymentAsync(string slug, Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event).ThenInclude(e => e!.ParticipantCategories)
            .Include(r => r.Event).ThenInclude(e => e!.AdditionalBookings)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        return reg == null || reg.Event?.Slug != slug || reg.IsDeleted ? null : reg;
    }

    // Zuschlag ändert den Endpreis: "Bezahlt" und "Teilzahlung" nachziehen, ohne Mail.
    private async Task SyncPaidStatusAsync(Registration reg, CancellationToken ct)
    {
        var total = BuildPriceItems(reg, reg.Event!, await LoadSelfServiceAddonIdsAsync(reg.Id, ct)).Sum(p => p.Price);
        var paid = reg.PaidTowardsPrice ?? 0;
        if (reg.Status == "Paid" && paid < total) reg.UpdateStatus("PartialPayment");
        else if (reg.Status == "PartialPayment" && total > 0 && paid >= total) reg.UpdateStatus("Paid");
    }

    private async Task<int?> LoadPaymentDeadlineDaysAsync(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(settings?.PaymentRequestTemplateJson)) return null;
        try
        {
            return JsonSerializer.Deserialize<PaymentRequestTextTemplate>(settings.PaymentRequestTemplateJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })?.DeadlineDays;
        }
        catch { return null; }
    }

    // Übernahme abschließen: Zusatzbuchungen und Zahlung des alten Tickets aufs neue, altes Ticket "Übertragen"
    private async Task CompleteTransferAsync(Registration from, Registration to, Event ev, CancellationToken ct)
    {
        var selfServiceIds = await LoadSelfServiceAddonIdsAsync(from.Id, ct);
        await TicketTransfers.MoveAddonsAsync(db, from, to, ct);
        TicketTransfers.TakeOverPayment(from, to, BuildPriceItems(to, ev, selfServiceIds).Sum(p => p.Price));
        TicketTransfers.Complete(from, to);
    }

    // Mails nach der Übernahme: Ersatzperson (Bestätigung bzw. Eingang), bisherige Person und Orga
    private async Task NotifyTransferAsync(Registration from, Registration to, Event ev, SiteSettings? settings, bool needsApproval,
        CancellationToken ct)
    {
        to.Event = ev;
        if (to.Status is "Confirmed" or "Paid" or "PartialPayment") await QueueConfirmedEmailAsync(to, ct);
        else await QueueConfirmationEmailAsync(ev, to, ct);

        var e = TicketTransfers.E;
        var who = $"{e(to.FirstName)} {e(to.LastName)} ({e(to.Email)})";
        if (!needsApproval)
        {
            var (doneSubject, doneHtml) = TransferDoneMail(from, ev, who);
            await emailOutbox.QueueAsync(to: from.Email, subject: doneSubject, htmlBody: doneHtml,
                label: L.T("registrations.mailLabel.transferDone", ("from", $"{from.FirstName} {from.LastName}"), ("to", $"{to.FirstName} {to.LastName}")),
                registrationId: from.Id, emailType: "TransferDone", sendImmediately: true, ct: ct);
        }
        // Die Orga liest in der Standardsprache der Instanz, nicht in der Sprache der Ersatzperson (deren Anfrage läuft hier)
        string orgaSubject, orgaHtml, orgaLabel;
        using (L.Use(Languages.Default))
        {
            orgaSubject = L.T(needsApproval ? "registrations.transfer.organisersSubjectPending" : "registrations.transfer.organisersSubjectDone", ("event", ev.Title));
            orgaHtml = "<p>" + L.T("registrations.transfer.organisersBody", ("who", who), ("number", from.TicketNumber is { } n ? $" #{n}" : ""),
                    ("from", $"{e(from.FirstName)} {e(from.LastName)}"), ("event", e(ev.Title))) + "</p>"
                + "<p>" + L.T(needsApproval ? "registrations.transfer.organisersPending" : "registrations.transfer.organisersDone") + "</p>";
            orgaLabel = L.T("registrations.mailLabel.transfer", ("from", $"{from.FirstName} {from.LastName}"), ("to", $"{to.FirstName} {to.LastName}"));
        }
        await TicketTransfers.QueueOrgaMailAsync(emailOutbox, settings, config, orgaSubject, orgaHtml, orgaLabel, to.Id, ct);
    }

    // "Dein Ticket wurde übertragen" an die bisherige Person, in der Sprache ihrer Anmeldung. who: schon HTML-kodiert.
    private static (string Subject, string Html) TransferDoneMail(Registration from, Event ev, string who)
    {
        var e = TicketTransfers.E;
        using (RegistrationMailer.LanguageOf(from))
        {
            var title = EventText.Title(ev);
            return (L.T("registrations.transfer.doneSubject", ("event", title)),
                $"<p>{L.T("registrations.transfer.doneGreeting", ("firstName", e(from.FirstName)))}</p>"
                + $"<p>{L.T("registrations.transfer.doneBody", ("who", who), ("event", e(title)))}</p>");
        }
    }

    // Gemeinsame Berechnung in RegistrationPricing (auch für die Orga-Finanzen).
    private static List<PriceItem> BuildPriceItems(Registration reg, Event ev, IEnumerable<Guid>? selfServiceAddonIds = null)
        => RegistrationPricing.BuildPriceItems(reg, ev, selfServiceAddonIds);

    private async Task<List<Guid>> LoadSelfServiceAddonIdsAsync(Guid registrationId, CancellationToken ct)
        => await db.RegistrationAddons
            .Where(ra => ra.RegistrationId == registrationId && ra.Status == "Booked")
            .Select(ra => ra.AdditionalBookingId)
            .ToListAsync(ct);

    private Task<(string siteUrl, string portalUrl, string applicationUrl)> BuildUrlsAsync(Registration reg, CancellationToken ct) =>
        mailer.BuildUrlsAsync(reg, ct);

    private Task<bool> RequiresApplicationAsync(string? characterType, CancellationToken ct) => mailer.RequiresApplicationAsync(characterType, ct);

    private async Task QueueDeletionEmailAsync(Registration reg, CancellationToken ct)
    {
        var rule = await emailConfig.GetRuleAsync("Deleted", ct);
        if (!rule.Enabled) return;

        var ev = reg.Event!;
        EmailContent content;
        using (RegistrationMailer.LanguageOf(reg))
            content = emailTemplates.RegistrationDeleted(EventText.Title(ev), reg.FirstName, reg.CryptCode);

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.deleted", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "Deleted",
            sendImmediately: rule.SendImmediately, ct: ct);
    }

    private Task<string?> GetApplicationStatusLabelAsync(Registration reg, CancellationToken ct) => mailer.GetApplicationStatusLabelAsync(reg, ct);

    [HttpPost("~/api/events/{slug}/test-payment-request")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> TestPaymentRequestMustermann(string slug, [FromBody] MustermannTestBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Email))
            return BadRequest(new { error = L.T("registrations.payment.emailRequired") });

        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var payment = await paymentRecipients.BuildPaymentRequestDataForEventAsync(ev.Id, body.CategoryId, ct);

        if (payment == null)
            return UnprocessableEntity(new { error = L.T("registrations.payment.noRecipient") });
        payment = payment.ForEvent(ev);

        var items = new List<PriceItem>();
        if (body.CategoryId.HasValue)
        {
            var cat = ev.ParticipantCategories.FirstOrDefault(c => c.Id == body.CategoryId.Value);
            if (RegistrationPricing.TicketLine(new Registration { ParticipantCategoryId = body.CategoryId.Value }, ev, cat, PriceStages.Today()) is { } ticket)
                items.Add(ticket);
        }
        if (body.AdditionalBookingIds != null)
        {
            foreach (var b in ev.AdditionalBookings.Where(b => body.AdditionalBookingIds.Contains(b.Id) && b.Price > 0))
                items.Add(new PriceItem(L.Content(b.Name), b.Price!.Value));
        }

        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var portalUrl = $"{siteUrl}/meine-buchung?email=max.mustermann%40example.com&code=MUSTERMANN";

        var content = emailTemplates.PaymentRequest(
            EventText.Title(ev), "Max", "Mustermann", "MUSTERMANN",
            portalUrl, items, payment, ticketNumber: 99,
            vatPercent: EventModules.EffectiveVatPercent(ev), isTest: true,
            priceStages: body.CategoryId is { } previewCategory ? PriceStages.ForMail(new Registration { ParticipantCategoryId = previewCategory }, ev) : null);

        var failure = await emailOutbox.QueueAsync(
            to: body.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("registrations.mailLabel.paymentRequestSample", ("event", ev.Title)),
            registrationId: null, emailType: "PaymentRequest",
            sendImmediately: true, ct: ct, noResend: true);

        return failure == null ? NoContent() : MailFailed.Result(failure.Message);
    }

    [HttpGet("export")]
    [EventAccess(EventRights.Tickets | EventRights.Payments, GlobalRoles = "Admin,Registrar,Kassenwart,Ticketverwaltung")]
    public async Task<IActionResult> ExportRegistrations(string slug, CancellationToken ct)
    {
        var eventEntity = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (eventEntity == null) return NotFound();

        var bytes = await exportService.ExportRegistrationsToExcelAsync(eventEntity.Id, ct);
        var filename = L.T("registrations.export.fileName", ("slug", slug), ("date", DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", filename);
    }
}

public class RegistrationRequest
{
    [FromForm] public string FirstName { get; set; } = string.Empty;
    [FromForm] public string LastName { get; set; } = string.Empty;
    [FromForm] public string Email { get; set; } = string.Empty;
    [FromForm] public string? Address { get; set; }
    [FromForm] public DateTime BirthDate { get; set; }
    [FromForm] public Guid ParticipantCategoryId { get; set; }
    [FromForm] public bool AgbAccepted { get; set; }
    [FromForm] public string? ImportantInfo { get; set; }
    /// <summary>Einwilligung zu den Gesundheitsangaben in ImportantInfo angekreuzt (siehe HealthConsent)</summary>
    [FromForm] public bool HealthConsent { get; set; }
    [FromForm] public string? CategoryInfo { get; set; }
    [FromForm] public List<Guid>? AdditionalBookingIds { get; set; }
    [FromForm] public string? CharacterName { get; set; }
    [FromForm] public string? CharacterGroup { get; set; }
    [FromForm] public string? CharacterDescription { get; set; }
    [FromForm] public string? CharacterType { get; set; }
    public IFormFile? CharacterImage { get; set; }
    [FromForm] public string? CustomFieldAnswersJson { get; set; }
    // Angekreuzte Rabattoptionen und Begründungen je Option ({"<Options-Id>": "Begründung"}), siehe EventDiscountOption
    [FromForm] public List<Guid>? DiscountOptionIds { get; set; }
    [FromForm] public string? DiscountReasonsJson { get; set; }
    // Eingegebener Rabattcode (für Optionen mit Code, siehe EventsController.CheckDiscountCode)
    [FromForm] public string? DiscountCode { get; set; }
    // Link der Ticketübernahme (TicketTransfers): Formular der Ersatzperson
    [FromForm] public string? TransferToken { get; set; }
    // Neuanmeldung aus dem Web-Check-in: gleich bestätigt und in der Telemetrie "an der Tür" (nur für die Orga, siehe Register)
    [FromForm] public bool AtDoor { get; set; }
}

public record TestPaymentRequestBody(string Email);
public record MustermannTestBody(string Email, Guid? CategoryId, List<Guid>? AdditionalBookingIds);

public record StatusRequest(string Status, string? TransferNote = null);
public record AssignedGroupRequest(string? AssignedGroup);
public record AssignedRoomRequest(string? AssignedRoom);
public record CharacterTypeRequest(string? CharacterType);
public record CharacterEditRequest(bool? Override);
public record CharacterSeenRequest(DateTime ChangedAt);
// PaidOn: Eingangstag der Zahlung (Preisstufen), ohne Angabe heute
public record PaidAmountRequest(decimal? PaidAmount, DateOnly? PaidOn = null);
public record RecordPaymentRequest(decimal Amount, string? Note = null, DateOnly? PaidOn = null, Guid? OperationId = null);
public record InvalidateRequest(string? Reason = null, bool SendEmail = true);
public record CheckInPaymentRequest(bool WaiveSurcharge);
public record UpdateRegistrationRequest(
    string FirstName,
    string LastName,
    string Email,
    string Address,
    DateTime BirthDate,
    Guid ParticipantCategoryId,
    string? ImportantInfo,
    string? CategoryInfo,
    List<string>? AdditionalBookingIds,
    string? CharacterName,
    string? CharacterGroup,
    string? CharacterDescription,
    string? TransferNote,
    // Rabatte: null = unverändert lassen. KeepDiscountIds = Ids der Rabatte (RegistrationDiscount), die bleiben;
    // AddDiscountOptionIds = Rabattoptionen der Veranstaltung, die die Orga hinzufügt.
    List<Guid>? KeepDiscountIds = null,
    List<Guid>? AddDiscountOptionIds = null
);
