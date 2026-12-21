using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Text.Json;
using System.Web;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/ticket-portal")]
public partial class TicketPortalController(
    AppDbContext db,
    IConfiguration config,
    IEmailService emailService,
    IEmailOutboxService emailOutbox,
    IEmailTemplateService emailTemplates,
    IEmailConfigService emailConfig,
    IPaymentRecipientService paymentRecipients) : ControllerBase
{
    [HttpGet("my-booking")]
    public async Task<IActionResult> GetMyBooking([FromQuery] string email, [FromQuery] string code, CancellationToken ct,
        [FromServices] StripeConfig? stripe = null)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(code))
            return BadRequest();

        var reg = await Booking(email, code)
            .Include(r => r.Event).ThenInclude(e => e.ParticipantCategories)
            .Include(r => r.Event).ThenInclude(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(ct);

        if (reg == null) return NotFound(L.T("portal.booking.notFound"));

        var category = reg.Event.ParticipantCategories
            .FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);

        // PriceItem serialisiert identisch zum früheren anonymen Objekt (name/price).
        var priceItems = await PriceItemsAsync(reg, reg.Event, markSelfService: false, ct);

        // Alle Bewerbungen der Anmeldung in der Reihenfolge des Einreichens. Application ist die maßgebliche: die
        // zugelassene, sonst die neueste angenommene, sonst die neueste in Prüfung, sonst die neueste abgelehnte (für ältere Seiten und Kurzanzeigen).
        var applications = await db.CharacterApplications
            .Where(a => a.RegistrationId == reg.Id)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new { a.Id, a.Title, a.Status, a.IsAdmitted, a.ReviewNote, a.CreatedAt, a.CharacterType, a.Description, a.ImageUrls })
            .ToListAsync(ct);
        var application = applications.OrderByDescending(a => a.IsAdmitted).ThenBy(a => ApplicationRank(a.Status)).ThenByDescending(a => a.CreatedAt).FirstOrDefault();

        var characterTypeOptions = await db.CharacterTypeOptions
            .Where(t => t.ShowInTickets)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new { t.Name, t.RequiresApplication })
            .ToListAsync(ct);
        var characterTypes = characterTypeOptions.Select(t => t.Name).ToArray();
        // Für die Bewerbung wählbar: die Typen, die eine Bewerbung brauchen, eingeschränkt auf die Auswahl der Veranstaltung
        var eventTypes = ParseCharacterTypes(reg.Event.CharacterTypesJson);
        var applicationCharacterTypes = characterTypeOptions
            .Where(t => t.RequiresApplication && (eventTypes == null || eventTypes.Contains(t.Name)))
            .Select(t => t.Name).ToArray();

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var policy = CancellationPolicy.For(settings, reg.Event);
        var schedule = CancellationSchedules.Compute(policy, reg.Event, reg);
        // Rechnung/Quittung zum Herunterladen, wenn die Orga das freigegeben hat (Einstellungen → Tickets)
        var invoiceSettings = InvoiceSettings.Parse(settings?.InvoiceSettingsJson);
        var (invoiceAvailable, receiptAvailable) = InvoiceService.PortalDocuments(invoiceSettings, reg);

        return Ok(new
        {
            reg.Id,
            reg.FirstName,
            reg.LastName,
            reg.Email,
            reg.Status,
            reg.TransferNote,
            reg.CreatedAt,
            reg.CharacterName,
            reg.CharacterGroup,
            reg.CharacterType,
            CharacterEdit = CharacterEditing.For(reg.Event, reg, now) is { Open: true } edit ? new { edit.LastDay } : null,
            Event = new { reg.Event.Title, reg.Event.TitleEn, reg.Event.Slug, reg.Event.StartDate, reg.Event.EndDate, VatPercent = EventModules.EffectiveVatPercent(reg.Event) },
            Category = category == null ? null : new { category.Name, category.Price },
            PriceItems = priceItems,
            reg.PaidAmount,
            Application = application,
            Applications = applications,
            MaxApplications = reg.Event.MaxApplicationsPerRegistration,
            MaxApplicationImages = settings?.MaxApplicationImages ?? SiteSettings.DefaultMaxApplicationImages,
            ApplicationCharacterTypes = applicationCharacterTypes,
            RequiresApplication = reg.ApplicationRequestedAt != null || await RequiresApplicationAsync(reg.CharacterType, ct),
            CharacterTypes = characterTypes,
            reg.TicketNumber,
            TicketCode = BuildTicketCode(reg),
            PayPal = await BuildPayPalAsync(reg, priceItems, ct),
            // Knopf "Jetzt online bezahlen" (StartStripeCheckout): offener Betrag, null = nicht angeboten
            Stripe = StripeAmountDue(reg, priceItems, stripe?.Current) is { } stripeDue ? new { Amount = stripeDue } : null,
            // Knopf "Zahlungsdaten neu anfordern" (RequestPaymentData)
            CanRequestPaymentData = HasOpenPayment(reg, priceItems)
                && await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct) != null,
            Cancellation = CancellationDto(policy, schedule, now, reg, priceItems.Sum(p => p.Price)),
            // Preisstufen: festgeschriebener Preis bzw. Preis der laufenden Stufe und was danach gilt (null = keine Stufen)
            PriceStage = StageDto(reg, category),
            // Angefragte Übertragung (Link an die Ersatzperson verschickt) bzw. Übernahme, die auf die Orga wartet
            TransferRequest = reg.TransferTokenHash == null ? null : new { Name = reg.TransferRequestName, Email = reg.TransferRequestEmail, RequestedAt = reg.TransferRequestedAt },
            TransferPendingApproval = await db.Registrations
                .Where(r => r.TransferredFromId == reg.Id && r.Status == "Pending" && !r.IsDeleted)
                .Select(r => new { Name = r.FirstName + " " + r.LastName, r.Email })
                .FirstOrDefaultAsync(ct),
            Documents = new { Invoice = invoiceAvailable, Receipt = receiptAvailable },
        });
    }

    // Storno-Staffel eines Tickets für "Meine Buchung" und die Ticketverwaltung: aktuelle Stufe, Stufen mit ihrem Ende
    // (LastDay = letzter Tag, Time = Uhrzeit, wenn die Stufe nicht am Tagesende endet), Gebühr und Rückzahlung beim
    // Storno jetzt, was die Teilnehmenden selbst dürfen und wie ein Storno ausgegangen ist.
    // Stufen eines Tickets mit Ende (LastDay, Time nur wenn nicht am Tagesende), laufender und vergangener Stufe
    internal static List<object> StagesDto(CancellationSchedule schedule, DateTime nowUtc) => schedule.Windows.Select(w =>
    {
        var end = CancellationSchedules.ToBerlin(w.EndsUtc);
        var endOfDay = end.TimeOfDay == TimeSpan.Zero;
        return (object)new
        {
            w.Phase,
            LastDay = (endOfDay ? end.AddDays(-1) : end).ToString("yyyy-MM-dd"),
            Time = endOfDay ? null : end.ToString("HH:mm"),
            Current = !schedule.UnconfirmedFree && nowUtc >= w.StartsUtc && nowUtc < w.EndsUtc,
            Past = nowUtc >= w.EndsUtc,
        };
    }).ToList();

    internal static object CancellationDto(CancellationPolicy? policy, CancellationSchedule schedule, DateTime nowUtc,
        Domain.Entities.Registration reg, decimal ticketPrice)
    {
        var paid = Math.Max(0, reg.PaidTowardsPrice ?? 0);
        var fee = policy is { Fee.Enabled: true } ? TicketCancellationFee(policy, reg, ticketPrice) : (decimal?)null;
        return new
        {
            schedule.Configured,
            Phase = schedule.PhaseAt(nowUtc),
            schedule.UnconfirmedFree,
            Stages = StagesDto(schedule, nowUtc),
            CanSelfCancel = schedule.AllowsSelfCancel(nowUtc),
            CanTransfer = schedule.AllowsTransfer(nowUtc),
            Fee = fee is not { } amount ? null : new
            {
                policy!.FeeType,
                policy.FeeValue,
                Amount = amount,
                Paid = paid,
                Refund = Math.Max(0, paid - amount),
                Outstanding = Math.Max(0, amount - paid),
            },
            Paid = paid,
            reg.CancelledAt,
            reg.CancelledBySelf,
            CancelledFree = reg.CancelledAsWithdrawal,
            reg.CancellationFee,
        };
    }

    // Was beim Storno einer gehaltenen Zusatzbuchung jetzt fällig bliebe: "jederzeit stornierbar" nichts, sonst nach der
    // Storno-Staffel des Tickets (Never/Special lassen sich gar nicht selbst stornieren)
    static decimal AddonFee(EventAdditionalBooking addon, CancellationSchedule schedule, CancellationPolicy? policy, DateTime now) =>
        AddonCancellationModes.Normalize(addon.CancellationMode) == AddonCancellationModes.AsTicket
            ? schedule.AddonCancellationFee(policy, now, addon.Price ?? 0) : 0m;

    // Stornogebühr fürs ganze Ticket in der Stufe "gegen Gebühr": die Gebühr auf den Preis ohne die schon fällige Gebühr
    // stornierter Zusatzbuchungen, die kommt obendrauf (sonst würde sie ein zweites Mal prozentual belastet bzw. erlassen)
    public static decimal TicketCancellationFee(CancellationPolicy policy, Domain.Entities.Registration reg, decimal ticketPrice)
    {
        var retained = Math.Max(0, reg.AddonCancellationFee ?? 0);
        return policy.FeeFor(ticketPrice - retained) + retained;
    }

    private static object? StageDto(Registration reg, EventParticipantCategory? category)
    {
        // Festgeschriebener Preis bleibt sichtbar ("Preis gesichert"), auch wenn das Event wieder auf Zahlungsziel steht
        if (!PriceStages.Active(reg.Event) && reg.StagePriceLocked == null) return null;
        var sp = PriceStages.TicketPrice(reg, reg.Event, category, PriceStages.Today());
        return new
        {
            sp.Locked,
            LockedLabel = sp.LockedLabel,
            LockedOn = reg.StageLockedOn,
            sp.Price,
            Label = sp.Stage != null ? PriceStages.Describe(sp.Stage) : null,
            CustomLabel = sp.Stage?.Label,
            EndsOn = sp.Stage?.EndsOn,
            sp.NextPrice,
            NextEndsOn = sp.NextStage?.EndsOn,
        };
    }

    // Knopf "Mit PayPal bezahlen" — nur wenn die Veranstaltung PayPal anbietet, zur Zahlung aufgefordert wurde und etwas
    // offen ist. Betrag und Verwendungszweck wie in der Zahlungsaufforderung (offener Betrag ohne Zuschlag/Kaution).
    private async Task<object?> BuildPayPalAsync(Registration reg, List<PriceItem> priceItems, CancellationToken ct)
    {
        if (!reg.Event.AllowPayPal || reg.PaymentPeriodStartedAt is not { } start
            || reg.Status is "Cancelled" or "Transferred" or "Waitlisted" or "Paid")
            return null;
        var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);
        if (payment?.PayPalMeName == null) return null;
        payment = payment.ForEvent(reg.Event);

        var amountDue = Math.Max(0m, priceItems.Sum(p => p.Price) - (reg.PaidTowardsPrice ?? 0));
        var url = payment.PayPalUrl(amountDue);
        if (url == null) return null;
        var deadline = payment.DueDates(start).Effective is { } due ? L.Date(due) : null;
        var reference = payment.Purpose(reg.FirstName, reg.LastName, EventText.Title(reg.Event), amountDue, deadline, reg.CryptCode, reg.TicketNumber)
            ?? (reg.TicketNumber.HasValue ? L.T("portal.payment.ticketReference", ("number", reg.TicketNumber)) : reg.CryptCode);
        return new { Url = url, Amount = amountDue, Reference = reference };
    }

    // Rangfolge für die maßgebliche Bewerbung einer Anmeldung, nach der zugelassenen: angenommen vor in Prüfung vor abgelehnt
    internal static int ApplicationRank(string status) => status switch { "Accepted" => 0, "Pending" => 1, _ => 2 };

    private static HashSet<string>? ParseCharacterTypes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<List<string>>(json) is { Count: > 0 } list ? [.. list] : null; }
        catch (JsonException) { return null; }
    }

    // Ticketkennung für "Meine Buchung" — nur wenn die Orga QR-Code/Strichcode eingestellt hat und
    // die Anmeldung noch einen Platz hat. Unbezahlte Tickets zeigen den Code mit Hinweis; am Einlass
    // greift ohnehin das Bezahlt-Gate.
    private static object? BuildTicketCode(Registration reg)
    {
        var format = reg.Event.TicketCodeFormat;
        if (format == TicketCode.FormatNumber || !EventModules.On(reg.Event, EventModules.CheckIn) || reg.Status is "Cancelled" or "Transferred" or "Waitlisted")
            return null;

        var digits = TicketCode.Encode(reg.CheckInToken);
        return new
        {
            Format = format,
            Digits = digits,
            QrSvg = TicketCode.ShowsQr(format) ? TicketCodeRenderer.QrSvg(digits) : null,
            BarcodeSvg = TicketCode.ShowsBarcode(format) ? TicketCodeRenderer.BarcodeSvg(digits) : null,
            IsPaid = reg.Status == "Paid",
        };
    }

    // ── Charakterdaten anpassen (Regeln: CharacterEditing) ─────────────────────

    /// <summary>Formular zum Anpassen der Charakterdaten. Ist es gesperrt, nur der Grund dafür.</summary>
    [HttpGet("my-booking/character")]
    public async Task<IActionResult> GetCharacter([FromQuery] string email, [FromQuery] string code, CancellationToken ct)
    {
        var reg = await Booking(email, code).Include(r => r.Event).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));

        var state = CharacterEditing.For(reg.Event, reg, DateTime.UtcNow);
        var title = new { reg.Event.Title, reg.Event.TitleEn };
        if (!state.Open) return Ok(new { Open = false, state.Reason, state.LastDay, Event = title });
        var accepted = await CharacterEditing.AcceptedAsync(db, reg, ct);
        return Ok(new
        {
            Open = true,
            state.LastDay,
            Event = title,
            reg.CharacterType,
            reg.CharacterName,
            reg.CharacterGroup,
            reg.CharacterDescription,
            Types = await CharacterEditing.TypesAsync(db, reg.Event, ct),
            Required = RegistrationFormRules.RequiredCharacterKeys(reg.Event),
            // Typ der zugelassenen Bewerbung ("" = ohne Typ): Wird er geändert, verliert sie die Zulassung und geht zurück in die
            // Prüfung (die Seite fragt vorher nach). AcceptedTypes: alle mit angenommener Bewerbung, sie brauchen keine neue.
            AdmittedTypes = accepted.Where(a => a.IsAdmitted).Select(a => CharacterEditing.AcceptedType(a, reg.CharacterType)),
            AcceptedTypes = accepted.Select(a => CharacterEditing.AcceptedType(a, reg.CharacterType)),
            Version = CharacterEditing.Version(reg, accepted),
        });
    }

    [HttpPut("my-booking/character")]
    [EnableRateLimiting("application")]
    public async Task<IActionResult> UpdateCharacter([FromBody] UpdateCharacterRequest request, CancellationToken ct)
    {
        await using var tx = await BeginAsync(ct);
        var reg = await BookingForUpdate(request.Email, request.Code).Include(r => r.Event).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));

        var now = CharacterEditing.Now();
        var state = CharacterEditing.For(reg.Event, reg, now);
        if (!state.Open)
            return Conflict(new { code = "closed", state.Reason, error = L.T("portal.character.closed") });
        if (request.Version != CharacterEditing.Version(reg, await CharacterEditing.AcceptedAsync(db, reg, ct)))
            return Conflict(new { code = "changed", error = L.T("portal.character.changed") });

        var types = await CharacterEditing.TypesAsync(db, reg.Event, ct);
        // Ohne Auswahl bleibt der Typ. Ein Typ, den es nicht mehr gibt, darf stehen bleiben, aber nicht neu gewählt werden.
        var type = types.Count == 0 ? reg.CharacterType : CharacterEditing.Clean(request.CharacterType);
        var name = CharacterEditing.Clean(request.CharacterName);
        var group = CharacterEditing.Clean(request.CharacterGroup);
        var description = CharacterEditing.Clean(request.CharacterDescription);
        bool Changed(string? before, string? after) => CharacterEditing.Clean(before) != after;
        var typeChanged = Changed(reg.CharacterType, CharacterEditing.Clean(type));

        if (typeChanged && type != null && types.All(t => t.Name != type))
            return BadRequest(new { error = L.T("portal.character.typeNotOffered") });
        if (Changed(reg.CharacterName, name) && name?.Length > CharacterEditing.MaxNameLength)
            return BadRequest(new { error = L.T("portal.character.nameTooLong", ("max", CharacterEditing.MaxNameLength)) });
        if (Changed(reg.CharacterGroup, group) && group?.Length > PlayerGroup.MaxNameLength)
            return BadRequest(new { error = L.T("portal.character.groupTooLong", ("max", PlayerGroup.MaxNameLength)) });
        if (Changed(reg.CharacterDescription, description) && description?.Length > CharacterEditing.MaxDescriptionLength)
            return BadRequest(new { error = L.T("portal.character.descriptionTooLong", ("max", CharacterEditing.MaxDescriptionLength)) });
        foreach (var key in RegistrationFormRules.RequiredCharacterKeys(reg.Event))
        {
            var (label, value) = key switch
            {
                "characterName" => (L.T("portal.character.field.name"), name),
                "characterGroup" => (L.T("portal.character.field.group"), group),
                "characterType" => (L.T("portal.character.field.type"), type),
                _ => (L.T("portal.character.field.description"), description),
            };
            // Ohne wählbaren Typ ließe sich ein leerer Pflichttyp nie ausfüllen
            if (value == null && (key != "characterType" || types.Count > 0))
                return BadRequest(new { error = L.T("portal.character.requiredField", ("label", label)) });
        }

        var before = CharacterEditing.Snapshot.Of(reg);
        if (Changed(reg.CharacterName, name)) reg.CharacterName = name;
        if (Changed(reg.CharacterDescription, description)) reg.CharacterDescription = description;
        var groupChanged = Changed(reg.CharacterGroup, group) && await CharacterEditing.SetGroupAsync(db, reg, group, ct);
        var needsApplication = typeChanged && await CharacterEditing.SetTypeAsync(db, reg, type, now, ct);
        var changed = CharacterEditing.Record(db, reg, before, now, staff: null);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);

        if (groupChanged) await PlayerGroupList.RememberAsync(db, reg.CharacterGroup, ct);
        if (needsApplication) await QueueApplicationRequiredAsync(reg, ct);
        return Ok(new { changed, needsApplication });
    }

    // Nach einer abgelehnten Bewerbung lässt sich der Typ auch ohne Freischaltung wechseln (Feld unter "Meine Buchung")
    [HttpPatch("booking/character-type")]
    [EnableRateLimiting("application")]
    public async Task<IActionResult> UpdateCharacterType([FromBody] UpdateCharacterTypeRequest request, CancellationToken ct)
    {
        await using var tx = await BeginAsync(ct);
        var reg = await BookingForUpdate(request.Email, request.Code).Include(r => r.Event).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        if (Inactive(reg) is { } inactive) return inactive;

        var now = CharacterEditing.Now();
        if (CharacterEditing.ClosedReason(reg.Event, reg, now) != null)
            return Conflict(new { error = L.T("portal.booking.closed"), code = "closed" });
        var statuses = await db.CharacterApplications.Where(a => a.RegistrationId == reg.Id).Select(a => a.Status).ToListAsync(ct);
        // Mit einer angenommenen Bewerbung entscheidet die Orga mit der Zulassung über den Charaktertyp
        if (statuses.Contains("Accepted"))
            return Conflict(new { error = L.T("portal.characterType.applicationAccepted") });
        if (!statuses.Contains("Rejected") || statuses.Contains("Pending"))
            return Conflict(new { error = L.T("portal.characterType.onlyAfterRejection") });

        var type = CharacterEditing.Clean(request.CharacterType);
        var offered = await db.CharacterTypeOptions.Where(t => t.ShowInTickets).Select(t => t.Name).ToListAsync(ct);
        if (type?.Length > CharacterEditing.MaxNameLength || (type != null && type != reg.CharacterType && offered.Count > 0 && !offered.Contains(type)))
            return BadRequest(new { error = L.T("portal.character.typeNotOffered") });

        var before = CharacterEditing.Snapshot.Of(reg);
        var needsApplication = await CharacterEditing.SetTypeAsync(db, reg, type, now, ct);
        CharacterEditing.Record(db, reg, before, now, staff: null);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        if (needsApplication) await QueueApplicationRequiredAsync(reg, ct);
        return Ok(new { requiresApplication = needsApplication });
    }

    private async Task QueueApplicationRequiredAsync(Registration reg, CancellationToken ct)
    {
        var rule = await emailConfig.GetRuleAsync("ApplicationRequired", ct);
        if (!rule.Enabled) return;

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        // Die Person löst die Mail selbst aus (Meine Buchung): Sprache ihrer Anfrage
        var content = emailTemplates.ApplicationRequired(EventText.Title(reg.Event), reg.FirstName, L.Content(reg.CharacterType!),
            $"{siteUrl}/bewerbung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}", reg.CryptCode);
        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("portal.mailLabel.applicationRequired", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "ApplicationRequired",
            sendImmediately: rule.SendImmediately, ct: ct);
    }

    // Storno bzw. Übertragung durch die Teilnehmenden, nach der Storno-Staffel (CancellationPolicy): Storno in den Stufen
    // "kostenfrei" und "gegen Gebühr" (Gebühr wird am Ticket vermerkt), Übertragung an eine Ersatzperson bis zum Ende der
    // Stufe "nur Übertragung" (die Orga bekommt eine Mail und legt das Ticket der Ersatzperson an). ExpectedPhase: die
    // Stufe, die "Meine Buchung" angezeigt hat — hat sie inzwischen gewechselt (z. B. über Mitternacht), wird abgelehnt,
    // damit niemand unbemerkt eine Gebühr zahlt.
    [HttpPatch("booking/status")]
    public async Task<IActionResult> UpdateBookingStatus([FromBody] UpdateBookingStatusRequest request, CancellationToken ct)
    {
        if (request.Status is not ("Cancelled" or "Transferred"))
            return BadRequest(L.T("registrations.status.invalid"));

        await using var tx = await BeginAsync(ct);
        var reg = await BookingForUpdate(request.Email, request.Code).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        if (Inactive(reg) is { } inactive) return inactive;

        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstAsync(e => e.Id == reg.EventId, ct);
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var policy = CancellationPolicy.For(settings, ev);
        var schedule = CancellationSchedules.Compute(policy, ev, reg);
        var now = DateTime.UtcNow;
        var phase = schedule.PhaseAt(now);
        if (request.ExpectedPhase != null && request.ExpectedPhase != phase)
            return Conflict(new { error = L.T("portal.cancellation.termsChanged"), code = "phase_changed", phase });

        if (request.Status == "Cancelled")
        {
            if (!schedule.AllowsSelfCancel(now))
                return Conflict(new
                {
                    error = schedule.AllowsTransfer(now)
                        ? L.T("portal.cancellation.closedTransferPossible")
                        : L.T("portal.cancellation.deadlinePassed"),
                    code = "self_cancel_closed",
                });
            decimal? fee = null;
            if (phase == CancellationPhases.Fee && policy != null)
                fee = TicketCancellationFee(policy, reg, (await PriceItemsAsync(reg, ev, markSelfService: false, ct)).Sum(p => p.Price));
            reg.MarkSelfCancelled(phase == CancellationPhases.Free, fee);
            await db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
            return Ok(new
            {
                message = phase == CancellationPhases.Free ? L.T("portal.cancellation.cancelledFree")
                    : fee is > 0 ? L.T("portal.cancellation.cancelledWithFee", ("fee", L.Money(fee.Value))) : L.T("portal.cancellation.cancelled"),
                CancelledFree = reg.CancelledAsWithdrawal,
                reg.CancellationFee,
            });
        }

        // Übertragung an eine Ersatzperson anfragen: Sie bekommt einen einmaligen Link zum Anmeldeformular im Übernahme-Modus.
        // Das Ticket bleibt gültig, bis sie absendet; eine neue Anfrage ersetzt die alte (auch "Link erneut senden").
        if (!schedule.AllowsTransfer(now))
            return Conflict(new { error = L.T("transfer.request.closed"), code = "transfer_closed" });
        var name = request.TransferName?.Trim();
        var email = request.TransferEmail?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
            return BadRequest(L.T("transfer.request.nameRequired"));
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254 || !System.Net.Mail.MailAddress.TryCreate(email, out _))
            return BadRequest(L.T("transfer.request.emailRequired"));
        if (email == reg.Email.Trim().ToLowerInvariant())
            return BadRequest(L.T("transfer.request.sameEmail"));
        if (await db.Registrations.AnyAsync(r => r.TransferredFromId == reg.Id && r.Status == "Pending" && !r.IsDeleted, ct))
            return Conflict(new { error = L.T("transfer.request.pendingApproval"), code = "transfer_pending" });

        reg.TransferRequestName = name;
        reg.TransferRequestEmail = email;
        if (await TicketTransfers.SendLinkAsync(db, emailService, config, reg, ev, settings, ct, tx) != null) return MailFailed.Result();
        return Ok(new
        {
            message = L.T("transfer.request.linkSent", ("name", name)),
            TransferRequest = new { Name = name, Email = email, RequestedAt = now },
        });
    }

    // Angefragte Übertragung zurücknehmen (der Link wird ungültig)
    [HttpPost("my-booking/transfer-request/withdraw")]
    public async Task<IActionResult> WithdrawTransferRequest([FromBody] PaymentDataRequestBody request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code)) return BadRequest();
        await using var tx = await BeginAsync(ct);
        var reg = await BookingForUpdate(request.Email, request.Code).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        if (Inactive(reg) is { } inactive) return inactive;
        reg.ClearTransferRequest();
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return NoContent();
    }

    // Formular der Ersatzperson: Vorbelegung zum Link (Token im Fragment der URL, hier im Body)
    [HttpPost("transfer/info")]
    [EnableRateLimiting("invitation-check")]
    public async Task<IActionResult> GetTransferInfo([FromBody] TransferInfoRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token)) return BadRequest();
        var hash = PersonalDataExport.HashToken(request.Token.Trim());
        var reg = await db.Registrations.FirstOrDefaultAsync(r => r.TransferTokenHash == hash && !r.IsDeleted, ct);
        if (reg == null) return NotFound(new { error = L.T("transfer.link.invalid"), code = "transfer_invalid" });
        var ev = await db.Events.Include(e => e.ParticipantCategories).FirstAsync(e => e.Id == reg.EventId, ct);
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (!TicketTransfers.StillPossible(reg, ev, settings, DateTime.UtcNow))
            return Conflict(new { error = L.T("transfer.link.noLongerPossible"), code = "transfer_closed" });
        var (first, last) = TicketTransfers.SplitName(reg.TransferRequestName);
        var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
        return Ok(new
        {
            ev.Slug,
            EventTitle = ev.Title,
            FirstName = first,
            LastName = last,
            Email = reg.TransferRequestEmail,
            CategoryId = reg.ParticipantCategoryId,
            CategoryName = category?.Name,
            FromName = $"{reg.FirstName} {reg.LastName}",
            NeedsApproval = CancellationPolicy.For(settings, ev)?.TransferNeedsApproval ?? false,
        });
    }

    // ── Addons ────────────────────────────────────────────────────────────

    [HttpGet("my-booking/addons")]
    public async Task<IActionResult> GetAvailableAddons(
        [FromQuery] string email, [FromQuery] string code, CancellationToken ct)
    {
        var reg = await Booking(email, code).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));

        var addons = await db.EventAdditionalBookings
            .Where(a => a.EventId == reg.EventId && a.IsAvailableForSelfService)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .ToListAsync(ct);
        // Zusatzbuchungen der Veranstaltung abgeschaltet: nichts Neues anbieten, schon Gebuchtes bleibt sichtbar (und stornierbar)
        var offered = await AddonsOfferedAsync(reg.EventId, ct);

        var bookedIds = await db.RegistrationAddons
            .Where(ra => ra.RegistrationId == reg.Id)
            .Select(ra => new { ra.AdditionalBookingId, ra.Status, ra.WaitlistPosition })
            .ToListAsync(ct);

        // Addons, die beim Anmelden gewählt wurden (AdditionalBookingIdsJson)
        var initialBookingIds = new HashSet<Guid>();
        if (!string.IsNullOrEmpty(reg.AdditionalBookingIdsJson))
        {
            try
            {
                var ids = JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson) ?? [];
                foreach (var id in ids) initialBookingIds.Add(id);
            }
            catch { }
        }

        var bookedCounts = await db.RegistrationAddons
            .Where(ra => addons.Select(a => a.Id).Contains(ra.AdditionalBookingId) && ra.Status == "Booked"
                      && !ra.Registration.IsDeleted && ra.Registration.Status != "Cancelled" && ra.Registration.Status != "Transferred")
            .GroupBy(ra => ra.AdditionalBookingId)
            .Select(g => new { AddonId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var addonIdList = addons.Select(a => a.Id).ToList();
        var regJsons = await db.Registrations
            .Where(r => r.EventId == reg.EventId
                     && !r.IsDeleted
                     && r.Status != "Cancelled" && r.Status != "Transferred"
                     && r.AdditionalBookingIdsJson != null)
            .Select(r => r.AdditionalBookingIdsJson!)
            .ToListAsync(ct);

        var adminCounts = new Dictionary<Guid, int>();
        foreach (var json in regJsons)
        {
            try
            {
                var ids = JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
                foreach (var id in ids.Where(addonIdList.Contains))
                    adminCounts[id] = (adminCounts.TryGetValue(id, out var c) ? c : 0) + 1;
            }
            catch { }
        }

        // Storno einer gebuchten Zusatzbuchung jetzt: Stufe der Storno-Staffel des Tickets und was davon fällig bliebe
        var ev = await db.Events.FirstAsync(e => e.Id == reg.EventId, ct);
        var policy = CancellationPolicy.For(await db.SiteSettings.FirstOrDefaultAsync(ct), ev);
        var schedule = CancellationSchedules.Compute(policy, ev, reg);
        var now = DateTime.UtcNow;
        var phase = schedule.PhaseAt(now);

        var result = addons.Select(a =>
        {
            var myBooking = bookedIds.FirstOrDefault(b => b.AdditionalBookingId == a.Id);
            var isInitialBooking = initialBookingIds.Contains(a.Id);
            var bookedCount = (bookedCounts.FirstOrDefault(c => c.AddonId == a.Id)?.Count ?? 0)
                            + (adminCounts.TryGetValue(a.Id, out var adminCount) ? adminCount : 0);
            var available = a.TotalCapacity.HasValue ? Math.Max(0, a.TotalCapacity.Value - bookedCount) : (int?)null;

            return new
            {
                a.Id,
                a.Name,
                a.Description,
                a.Price,
                a.TotalCapacity,
                BookedCount = bookedCount,
                Available = available,
                IsBooked = myBooking != null || isInitialBooking,
                MyStatus = myBooking?.Status ?? (isInitialBooking ? "Booked" : null),
                MyWaitlistPosition = myBooking?.WaitlistPosition,
                CancelPhase = phase,
                CancelMode = AddonCancellationModes.Normalize(a.CancellationMode),
                CancelTerms = a.CancellationMode == AddonCancellationModes.Special ? a.CancellationTerms : null,
                // Warteliste hält keinen Platz: Austragen geht immer und ist kostenfrei
                CanCancel = myBooking?.Status == "Waitlisted" || AddonCancellationModes.AllowsSelfCancel(a.CancellationMode),
                CancelFee = myBooking?.Status == "Waitlisted" || (myBooking == null && !isInitialBooking)
                    ? 0m : AddonFee(a, schedule, policy, now),
            };
        });

        return Ok(offered ? result : result.Where(a => a.IsBooked || a.MyStatus != null));
    }

    private async Task<bool> AddonsOfferedAsync(Guid eventId, CancellationToken ct) =>
        EventModules.IsEnabled(await db.Events.Where(e => e.Id == eventId).Select(e => e.ModuleConfigJson).FirstOrDefaultAsync(ct),
            EventModules.AdditionalBookings);

    [HttpPost("my-booking/addons")]
    public async Task<IActionResult> BookAddon(
        [FromBody] BookAddonRequest request, CancellationToken ct)
    {
        await using var tx = await BeginAsync(ct);
        var reg = await BookingForUpdate(request.Email, request.Code).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        if (Inactive(reg) is { } inactive) return inactive;

        var addon = await db.EventAdditionalBookings.FindAsync([request.AddonId], ct);
        if (addon == null || addon.EventId != reg.EventId || !addon.IsAvailableForSelfService || !await AddonsOfferedAsync(reg.EventId, ct))
            return NotFound(L.T("portal.addon.notAvailable"));

        var existing = await db.RegistrationAddons
            .FirstOrDefaultAsync(ra =>
                ra.RegistrationId == reg.Id && ra.AdditionalBookingId == addon.Id, ct);

        if (existing != null)
            return BadRequest(L.T("portal.addon.alreadyBooked"));

        // Auch prüfen ob beim Anmelden bereits gewählt
        if (!string.IsNullOrEmpty(reg.AdditionalBookingIdsJson))
        {
            try
            {
                var initialIds = JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson) ?? [];
                if (initialIds.Contains(addon.Id)) return BadRequest(L.T("portal.addon.alreadyBooked"));
            }
            catch { }
        }

        // Belegt = bei der Anmeldung gewählt + fest nachgebucht. Früher zählten hier nur die Nachbuchungen — dann ließ sich eine
        // Zusatzbuchung über "Meine Buchung" überbuchen, obwohl sie schon voll war.
        var bookedCount = await AddonOccupancy.BookedCountAsync(db, reg.EventId, addon.Id, ct);

        string status;
        int? waitlistPosition = null;

        if (addon.TotalCapacity.HasValue && bookedCount >= addon.TotalCapacity.Value)
        {
            status = "Waitlisted";
            waitlistPosition = await db.RegistrationAddons
                .CountAsync(ra => ra.AdditionalBookingId == addon.Id && ra.Status == "Waitlisted"
                                && !ra.Registration.IsDeleted && ra.Registration.Status != "Cancelled" && ra.Registration.Status != "Transferred", ct) + 1;
        }
        else
        {
            status = "Booked";
        }

        db.RegistrationAddons.Add(new Domain.Entities.RegistrationAddon
        {
            Id = Guid.NewGuid(),
            RegistrationId = reg.Id,
            AdditionalBookingId = addon.Id,
            Status = status,
            WaitlistPosition = waitlistPosition,
            CreatedAt = DateTime.UtcNow,
        });

        await db.SaveChangesAsync(ct);

        // Der Statuswechsel gehört noch zur gesperrten Buchung, sonst überschriebe er ein gleichzeitiges Storno. Die Mail nicht.
        var payment = status == "Booked" ? await ApplyNachbuchungPaymentAsync(reg, ct) : null;
        if (tx != null) await tx.CommitAsync(ct);
        if (payment is { } due)
            await QueueNachbuchungPaymentRequestAsync(reg, due.Event, due.Items, ct);

        return Ok(new { status, waitlistPosition });
    }

    [HttpDelete("my-booking/addons/{addonId:guid}")]
    public async Task<IActionResult> CancelAddon(
        Guid addonId, [FromQuery] string email, [FromQuery] string code, CancellationToken ct, [FromQuery] string? expectedPhase = null)
    {
        await using var tx = await BeginAsync(ct);
        var reg = await BookingForUpdate(email, code).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        // Mit dem Ticket sind auch seine Zusatzbuchungen abgerechnet, eine einzelne Absage änderte die Beträge nachträglich
        if (Inactive(reg) is { } inactive) return inactive;

        // Storno nach der Storno-Staffel des Tickets (erlaubt, aber mit Gebühr bzw. ohne Erstattung). Hat die Stufe seit dem
        // Anzeigen gewechselt, wird abgelehnt, damit niemand unbemerkt eine Gebühr zahlt (wie beim Ticket-Storno).
        var ev = await db.Events.FirstAsync(e => e.Id == reg.EventId, ct);
        var policy = CancellationPolicy.For(await db.SiteSettings.FirstOrDefaultAsync(ct), ev);
        var schedule = CancellationSchedules.Compute(policy, ev, reg);
        var now = DateTime.UtcNow;
        var phase = schedule.PhaseAt(now);
        if (expectedPhase != null && expectedPhase != phase)
            return Conflict(new { error = L.T("portal.cancellation.termsChanged"), code = "phase_changed", phase });

        var booking = await db.RegistrationAddons
            .FirstOrDefaultAsync(ra =>
                ra.RegistrationId == reg.Id && ra.AdditionalBookingId == addonId, ct);

        // Aus AdditionalBookingIdsJson entfernen (Anmeldungs-Buchung)
        bool removedFromJson = false;
        if (!string.IsNullOrEmpty(reg.AdditionalBookingIdsJson))
        {
            try
            {
                var ids = JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson) ?? [];
                if (ids.Remove(addonId))
                {
                    reg.AdditionalBookingIdsJson = ids.Count > 0 ? JsonSerializer.Serialize(ids) : null;
                    removedFromJson = true;
                }
            }
            catch { }
        }

        if (booking == null && !removedFromJson) return NotFound(L.T("portal.booking.notFound"));

        // Nur ein gehaltener Platz kostet etwas bzw. ist gesperrt (Warteliste: immer kostenfrei austragen). Abgelehnt wird vor dem
        // Speichern, die Änderung an AdditionalBookingIdsJson oben verfällt dann.
        var addonDef = await db.EventAdditionalBookings.FindAsync([addonId], ct);
        var holdsPlace = booking?.Status == "Booked" || removedFromJson;
        if (holdsPlace && addonDef != null && !AddonCancellationModes.AllowsSelfCancel(addonDef.CancellationMode))
            return Conflict(new
            {
                error = addonDef.CancellationMode == AddonCancellationModes.Special
                    ? L.T("portal.addon.specialTerms")
                    : L.T("portal.addon.notCancellable"),
                code = "addon_not_cancellable",
            });
        var fee = holdsPlace && addonDef != null ? AddonFee(addonDef, schedule, policy, now) : 0m;
        if (fee > 0) reg.AddonCancellationFee = (reg.AddonCancellationFee ?? 0) + fee;

        if (booking != null) db.RegistrationAddons.Remove(booking);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);

        // Nächsten Wartenden nachrücken lassen — nur, wenn danach wirklich ein Platz frei ist (bei einer überbuchten
        // Zusatzbuchung rückt niemand nach, bis sie wieder unter der Grenze liegt).
        var hasFreePlace = addonDef?.TotalCapacity is not int cap
            || await AddonOccupancy.BookedCountAsync(db, reg.EventId, addonId, ct) < cap;
        if ((booking?.Status == "Booked" || removedFromJson) && hasFreePlace)
        {
            var nextWaiting = await db.RegistrationAddons
                .Where(ra => ra.AdditionalBookingId == addonId && ra.Status == "Waitlisted")
                .OrderBy(ra => ra.WaitlistPosition)
                .FirstOrDefaultAsync(ct);

            if (nextWaiting != null)
            {
                nextWaiting.Status = "Booked";
                nextWaiting.WaitlistPosition = null;
                // Erst speichern, dann die übrigen Wartenden neu durchzählen — sonst zählte die Abfrage den Nachgerückten noch mit.
                await db.SaveChangesAsync(ct);
                await AddonOccupancy.RenumberWaitlistAsync(db, addonId, ct);
                await db.SaveChangesAsync(ct);
            }
        }

        return Ok(new { phase, fee });
    }

    // ─────────────────────────────────────────────────────────────────────

    // Nach einer Nachbuchung: Ist danach etwas offen (Gesamtpreis minus bereits auf den Preis Gezahltes), wird
    // aus "Bezahlt" eine Teilzahlung und eine Zahlungsaufforderung über den Rest geht raus. Bleibt nichts offen
    // (kostenlose Zusatzbuchung, Guthaben), ändert sich weder der Status noch geht eine Mail raus.
    // Erst der Status (in der Transaktion der Buchung), danach die Mail; null = keine Zahlungsaufforderung.
    private async Task<(Event Event, List<PriceItem> Items)?> ApplyNachbuchungPaymentAsync(
        Domain.Entities.Registration reg,
        CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Id == reg.EventId, ct);
        if (ev == null) return null;

        var items = await PriceItemsAsync(reg, ev, markSelfService: true, ct);

        var amountDue = items.Sum(p => p.Price) - (reg.PaidTowardsPrice ?? 0);
        if (amountDue <= 0) return null;
        if (reg.Status == "Paid")
        {
            reg.Status = "PartialPayment";
            reg.StartPaymentPeriod();
            await db.SaveChangesAsync(ct);
        }
        // Noch nicht bestätigt und nie zur Zahlung aufgefordert: keine Zahlungsaufforderung für die Nachbuchung. Die Zusatzbuchung
        // steht in der Zahlungsaufforderung, die mit der Bestätigung rausgeht.
        return reg.PaymentPeriodStartedAt == null ? null : (ev, items);
    }

    private async Task QueueNachbuchungPaymentRequestAsync(Registration reg, Event ev, List<PriceItem> items, CancellationToken ct)
    {
        var rule = await emailConfig.GetRuleAsync("PaymentRequest:AddonBooking", ct);
        if (!rule.Enabled) return;
        var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);
        if (payment == null) return;
        payment = payment.ForEvent(ev);

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var portalUrl = $"{siteUrl}/meine-buchung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}";

        var content = emailTemplates.PaymentRequest(
            EventText.Title(ev), reg.FirstName, reg.LastName, reg.CryptCode,
            portalUrl, items, payment, reg.TicketNumber, reg.PaidTowardsPrice, EventModules.EffectiveVatPercent(ev),
            registrationDate: reg.PaymentPeriodStartedAt, priceStages: PriceStages.ForMail(reg, ev));

        await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("portal.mailLabel.addonPaymentRequest", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "PaymentRequest",
            sendImmediately: rule.SendImmediately, ct: ct);
    }

    // "Code vergessen?" auf "Meine Buchung": schickt alle Buchungen dieser E-Mail-Adresse mit Zugangscode und
    // Direktlink. Antwortet immer gleich (auch ohne Buchung), damit sich nicht abfragen lässt, wer gebucht hat.
    // Gegen Missbrauch als Mail-Schleuder: Rate-Limit pro IP und höchstens eine Mail je Adresse in 10 Minuten.
    [HttpPost("my-booking/resend-code")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResendAccessCode([FromBody] ResendAccessCodeRequest request, CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email) || !email.Contains('@') || email.Length > 320)
            return BadRequest();

        var since = DateTime.UtcNow.AddMinutes(-10);
        if (await db.EmailOutbox.AnyAsync(e => e.To == email && e.EmailType == "AccessCodes" && e.CreatedAt > since
                && e.Status != "Failed" && e.Status != "Unclear", ct))
            return Ok();

        var regs = await db.Registrations
            .Include(r => r.Event)
            .Where(r => r.Email == email && !r.IsDeleted)
            .OrderByDescending(r => r.Event.StartDate)
            .Take(20)
            .ToListAsync(ct);
        if (regs.Count == 0) return Ok();

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var items = regs.Select(r => new AccessCodeItem(
            EventText.Title(r.Event), r.Event.StartDate, r.CryptCode, r.TicketNumber, r.Status,
            $"{siteUrl}/meine-buchung?email={HttpUtility.UrlEncode(r.Email)}&code={r.CryptCode}")).ToList();
        var content = emailTemplates.AccessCodes(regs[0].FirstName, items);

        await emailOutbox.QueueAsync(
            to: email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("portal.mailLabel.accessCodesRequested", ("name", $"{regs[0].FirstName} {regs[0].LastName}")),
            emailType: "AccessCodes", sendImmediately: true, ct: ct);
        return Ok();
    }

    // ── DSGVO-Auskunft ────────────────────────────────────────────────────

    // "Meine Daten anfordern": Der Zugangscode-Link kann weitergegeben worden sein, deshalb geht der Export nicht an den
    // Browser, sondern als einmaliger, 24 h gültiger Download-Link an die Adresse der Anmeldung. Gespeichert wird nur der
    // Hash des Tokens; im Postausgang steht die Mail ohne Link. Höchstens eine Anforderung je Adresse pro Stunde.
    // Geht bewusst auch bei stornierten und übertragenen Buchungen.
    [HttpPost("my-booking/data-export")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> RequestDataExport([FromBody] DataExportRequestBody request,
        [FromServices] ILogger<TicketPortalController> logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest();
        var reg = await Booking(request.Email, request.Code).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));

        var email = reg.Email.Trim().ToLowerInvariant();
        var masked = PersonalDataExport.MaskEmail(email);
        var now = DateTime.UtcNow;
        var cooldownStart = now.AddMinutes(-DataExportRequest.CooldownMinutes);
        if (await db.DataExportRequests.AnyAsync(x => x.Email == email && x.CreatedAt > cooldownStart, ct))
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                error = L.T("portal.dataExport.recentlyRequested"),
                maskedEmail = masked,
            });

        // Alte Anforderungen nach 30 Tagen aufräumen
        var cleanupBefore = now.AddDays(-30);
        db.DataExportRequests.RemoveRange(await db.DataExportRequests.Where(x => x.CreatedAt < cleanupBefore).ToListAsync(ct));

        var token = PersonalDataExport.NewToken();
        var entry = new DataExportRequest
        {
            Email = email,
            RegistrationId = reg.Id,
            TokenHash = PersonalDataExport.HashToken(token),
            CreatedAt = now,
            ExpiresAt = now.AddHours(DataExportRequest.ValidHours),
        };
        db.DataExportRequests.Add(entry);
        await db.SaveChangesAsync(ct);

        // Ab hier ohne das Token der Anfrage: Ein Abbruch vor dem Versand ließe sonst die Wartezeit ohne Mail zurück
        var settings = await db.SiteSettings.FirstOrDefaultAsync(CancellationToken.None);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        // Token im Fragment (#): landet weder in Server-Logs noch im Referer
        var content = emailTemplates.DataExportLink(reg.FirstName, $"{siteUrl}/meine-daten#{token}", entry.ExpiresAt);

        // Direkt verschicken und im Postausgang nur ohne Token protokollieren — dort ist der Text für die Orga lesbar
        var log = new EmailOutbox
        {
            Id = Guid.NewGuid(),
            To = email,
            Subject = content.Subject,
            HtmlBody = content.HtmlBody.Replace(token, L.T("portal.mail.linkOnlyInSentMail")),
            Label = L.T("portal.mailLabel.dataExportRequested", ("name", $"{reg.FirstName} {reg.LastName}")),
            RegistrationId = reg.Id,
            EmailType = "DataExport",
            CreatedAt = now,
        };
        var failure = await EmailOutboxDelivery.SendOnceAsync(emailService, log, content.HtmlBody);
        db.EmailOutbox.Add(log);
        // Nicht verschickt: Die Wartezeit von einer Stunde greift nicht
        if (failure != null) db.DataExportRequests.Remove(entry);
        await db.SaveChangesAsync(CancellationToken.None);
        if (failure != null) return MailFailed.Result();

        logger.LogInformation("DSGVO-Auskunft auf Meine Buchung angefordert: Anmeldung {RegistrationId}, Link an {Email}", reg.Id, email);
        return Ok(new { maskedEmail = masked });
    }

    // "Zahlungsdaten neu anfordern" auf Meine Buchung: schickt die Zahlungsaufforderung (Kontodaten, PayPal-Link, offener
    // Betrag) noch einmal an die Adresse der Anmeldung — nicht in den Browser, falls der Zugangscode weitergegeben wurde.
    // Höchstens eine Zahlungsaufforderung je Buchung in PaymentResendCooldownMinutes; dazu ein eigenes IP-Limit.
    public const int PaymentResendCooldownMinutes = 10;

    [HttpPost("my-booking/payment-request")]
    [EnableRateLimiting("booking-mail")]
    public async Task<IActionResult> RequestPaymentData([FromBody] PaymentDataRequestBody request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest();
        var reg = await Booking(request.Email, request.Code).FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        if (Inactive(reg) is { } inactive) return inactive;
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstAsync(e => e.Id == reg.EventId, ct);

        var items = await PriceItemsAsync(reg, ev, markSelfService: true, ct);
        if (!HasOpenPayment(reg, items))
            return Conflict(new { error = L.T("portal.payment.nothingOpen") });
        var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);
        if (payment == null)
            return Conflict(new { error = L.T("portal.payment.noPaymentData") });
        payment = payment.ForEvent(ev);

        var masked = PersonalDataExport.MaskEmail(reg.Email);
        var since = DateTime.UtcNow.AddMinutes(-PaymentResendCooldownMinutes);
        if (await db.EmailOutbox.AnyAsync(m => m.RegistrationId == reg.Id && m.EmailType == "PaymentRequest" && m.CreatedAt > since
                && m.Status != "Failed" && m.Status != "Unclear", ct))
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                error = L.T("portal.payment.justSent"),
                maskedEmail = masked,
            });

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var portalUrl = $"{siteUrl}/meine-buchung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}";
        var content = emailTemplates.PaymentRequest(
            EventText.Title(ev), reg.FirstName, reg.LastName, reg.CryptCode,
            portalUrl, items, payment, reg.TicketNumber, reg.PaidTowardsPrice, EventModules.EffectiveVatPercent(ev),
            registrationDate: reg.PaymentPeriodStartedAt, priceStages: PriceStages.ForMail(reg, ev));

        var failure = await emailOutbox.QueueAsync(
            to: reg.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: L.T("portal.mailLabel.paymentDataRequested", ("name", $"{reg.FirstName} {reg.LastName}")),
            registrationId: reg.Id, emailType: "PaymentRequest",
            sendImmediately: true, ct: ct, noResend: true);

        return failure == null ? Ok(new { maskedEmail = masked }) : MailFailed.Result();
    }

    // "Aktuelle Zahlungsaufforderung" auf Meine Buchung: offener Betrag zum heutigen Preis (laufende Preisstufe, schon
    // Bezahltes abgezogen), Kontodaten, Verwendungszweck, Zahlungsziel und QR-Code für die Überweisung — direkt im Browser,
    // solange das Ticket nicht bezahlt ist. Die Kontodaten sind die der Orga, nichts davon ist mehr als die Buchung selbst zeigt.
    [HttpPost("my-booking/payment-request/current")]
    public async Task<IActionResult> CurrentPaymentRequest([FromBody] PaymentDataRequestBody request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest();
        var reg = await Booking(request.Email, request.Code).AsNoTracking().FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        if (Inactive(reg) is { } inactive) return inactive;
        var ev = await db.Events.AsNoTracking()
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstAsync(e => e.Id == reg.EventId, ct);

        var items = await PriceItemsAsync(reg, ev, markSelfService: true, ct);
        if (!HasOpenPayment(reg, items))
            return Conflict(new { error = L.T("portal.payment.nothingOpen") });
        var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);
        if (payment == null)
            return Conflict(new { error = L.T("portal.payment.noPaymentData") });
        payment = payment.ForEvent(ev);

        var total = items.Sum(p => p.Price);
        var paid = reg.PaidTowardsPrice ?? 0m;
        var amountDue = Math.Max(0m, total - paid);
        var due = payment.DueDates(reg.PaymentPeriodStartedAt ?? DateTime.UtcNow).Effective;
        var purpose = payment.Purpose(reg.FirstName, reg.LastName, EventText.Title(ev), amountDue,
            due is { } d ? L.Date(d) : null, reg.CryptCode, reg.TicketNumber);

        return Ok(new
        {
            Total = total,
            Paid = paid,
            AmountDue = amountDue,
            Deadline = due,
            BankTransfer = payment.HasBankTransfer
                ? new
                {
                    AccountHolder = payment.Kontoinhaber,
                    Iban = TransferQr.NormalizeIban(payment.Iban),
                    Bic = string.IsNullOrWhiteSpace(payment.Bic) ? null : payment.Bic.Trim(),
                    payment.Bank,
                    Purpose = purpose,
                    // null bei ungültiger IBAN: dann lieber kein QR-Code als einer, der ins Leere überweist
                    QrSvg = TransferQr.Svg(payment, amountDue, purpose),
                }
                : null,
            PayPalUrl = payment.PayPalUrl(amountDue),
            LoadedAt = DateTime.UtcNow,
        });
    }

    // Download über den Link aus der Mail. POST statt GET, damit Link-Vorschauen und Virenscanner der Mailprogramme den
    // einmaligen Link nicht schon beim Öffnen der Mail verbrauchen — die Seite /meine-daten schickt das Token erst auf Klick.
    [HttpPost("data-export/download")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> DownloadDataExport([FromBody] DataExportDownloadBody request,
        [FromServices] ILogger<TicketPortalController> logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 100) return BadRequest();
        var hash = PersonalDataExport.HashToken(request.Token);
        var now = DateTime.UtcNow;
        var entry = await db.DataExportRequests.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (entry == null || entry.DownloadedAt != null || entry.ExpiresAt <= now)
            return NotFound(new { error = L.T("portal.dataExport.linkExpired") });

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var json = await PersonalDataExport.BuildJsonAsync(db, entry.Email, siteUrl, now, ct);
        var zip = PersonalDataExport.Zip(json);

        entry.DownloadedAt = now;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("DSGVO-Auskunft heruntergeladen: Anforderung {RequestId} für {Email}", entry.Id, entry.Email);
        Response.Headers.CacheControl = "no-store";
        return File(zip, "application/zip", PersonalDataExport.FileName(now));
    }

    // Preispositionen einer Buchung: Ticketart, Zusatzbuchungen bei der Anmeldung und nachgebuchte, Rabatt, Spätzahlerzuschlag.
    // markSelfService: nachgebuchte Zusatzbuchungen in Mails als "(nachgebucht)" kennzeichnen.
    private async Task<List<PriceItem>> PriceItemsAsync(Domain.Entities.Registration reg, Event ev, bool markSelfService, CancellationToken ct)
    {
        var items = new List<PriceItem>();
        var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
        if (RegistrationPricing.TicketLine(reg, ev, category, PriceStages.Today()) is { } ticket)
            items.Add(ticket);

        if (!string.IsNullOrEmpty(reg.AdditionalBookingIdsJson))
        {
            try
            {
                var ids = JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson) ?? [];
                foreach (var b in ev.AdditionalBookings.Where(b => ids.Contains(b.Id) && b.Price > 0))
                    items.Add(new PriceItem(L.Content(b.Name), b.Price!.Value));
            }
            catch { }
        }

        var selfServiceIds = await db.RegistrationAddons
            .Where(ra => ra.RegistrationId == reg.Id && ra.Status == "Booked")
            .Select(ra => ra.AdditionalBookingId)
            .ToListAsync(ct);
        foreach (var b in ev.AdditionalBookings.Where(b => selfServiceIds.Contains(b.Id) && b.Price > 0))
            items.Add(new PriceItem(markSelfService ? L.T("portal.addon.bookedLater", ("name", L.Content(b.Name))) : L.Content(b.Name), b.Price!.Value));
        RegistrationPricing.AppendAddonCancellationFee(items, reg);
        RegistrationPricing.AppendDiscount(items, reg);
        RegistrationPricing.AppendLateFee(items, reg);
        return items;
    }

    // "Zahlungsdaten neu anfordern" ist möglich: bestätigt bzw. teilbezahlt, Zahlungsfrist läuft und es ist noch etwas offen
    internal static bool HasOpenPayment(Domain.Entities.Registration reg, IEnumerable<PriceItem> items)
        => reg.PaymentPeriodStartedAt != null
           && reg.Status is "Confirmed" or "PartialPayment"
           && items.Sum(p => p.Price) - (reg.PaidTowardsPrice ?? 0) > 0;

    // Buchung zu E-Mail-Adresse und Zugangscode. Gelöschte Buchungen gelten überall als nicht vorhanden.
    private IQueryable<Registration> Booking(string? email, string? code)
    {
        var (mail, crypt) = Credentials(email, code);
        return db.Registrations.Where(r => r.Email == mail && r.CryptCode == crypt && !r.IsDeleted);
    }

    // Dieselbe Buchung für eine Änderung, in der Transaktion von BeginAsync: Die Zeile bleibt bis zum Commit gesperrt, und der
    // gelesene Stand ist der aktuelle. Ein gleichzeitiges Storno ist hier also schon zu sehen, oder es wartet.
    private IQueryable<Registration> BookingForUpdate(string? email, string? code)
    {
        if (!db.Database.IsRelational()) return Booking(email, code);
        var (mail, crypt) = Credentials(email, code);
        return db.Registrations.FromSqlInterpolated(
            $"SELECT * FROM \"Registrations\" WHERE \"Email\" = {mail} AND \"CryptCode\" = {crypt} AND NOT \"IsDeleted\" FOR UPDATE");
    }

    // Ohne Code (null) passt keine Buchung, auch keine ohne eigenen Zugangscode
    private static (string Mail, string? Crypt) Credentials(string? email, string? code) =>
        ((email ?? "").Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpper());

    private async Task<IDbContextTransaction?> BeginAsync(CancellationToken ct) =>
        db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

    // Stornierte und übertragene Buchungen lassen sich ansehen, aber nicht mehr ändern
    internal static ConflictObjectResult? Inactive(Registration reg) => reg.Status switch
    {
        "Cancelled" => new(new { error = L.T("portal.booking.inactiveCancelled"), code = "booking_inactive" }),
        "Transferred" => new(new { error = L.T("portal.booking.inactiveTransferred"), code = "booking_inactive" }),
        _ => null,
    };

    private async Task<bool> RequiresApplicationAsync(string? characterType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(characterType)) return false;
        var type = await db.CharacterTypeOptions
            .FirstOrDefaultAsync(t => t.Name == characterType, ct);
        return type?.RequiresApplication ?? false;
    }
}

public record UpdateBookingStatusRequest(string Email, string Code, string Status, string? TransferName = null,
    string? TransferEmail = null, string? ExpectedPhase = null);
public record UpdateCharacterTypeRequest(string Email, string Code, string? CharacterType);
public record UpdateCharacterRequest(string? Email, string? Code, string? CharacterType, string? CharacterName,
    string? CharacterGroup, string? CharacterDescription, string? Version);
public record BookAddonRequest(string Email, string Code, Guid AddonId);
public record ResendAccessCodeRequest(string? Email);
public record DataExportRequestBody(string? Email, string? Code);
public record PaymentDataRequestBody(string? Email, string? Code);
public record TransferInfoRequest(string? Token);
public record DataExportDownloadBody(string? Token);
