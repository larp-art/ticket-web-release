using System.Security.Claims;
using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class EventsController(AppDbContext db, IEmailOutboxService emailOutbox, IEmailTemplateService emailTemplates, IConfiguration config, IPermissionService permissions) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetPublished(CancellationToken ct)
    {
        var events = await db.Events
            .Where(e => e.IsPublished && !e.IsSecret)
            .OrderBy(e => e.StartDate)
            .Include(e => e.Location)
            .Include(e => e.ParticipantCategories.OrderBy(c => c.SortOrder))
            .ToListAsync(ct);

        // Vergangene nur, wenn die Instanz sie zeigt (Konfiguration → Events); die Liste ordnet sie unter "Vergangene" ein
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings?.ShowPastEvents == false)
        {
            var now = DateTime.UtcNow;
            events = events.Where(e => CancellationSchedules.EventEndUtc(e) > now).ToList();
        }
        // Nur, was Liste, Fußzeile und der Inhaltsblock "Veranstaltungen" zeigen — nicht die ganze Entität (sonst stünden auch
        // abgeschaltete Bereiche, Zahlungs- und Check-In-Einstellungen in der Antwort)
        return Ok(events.Select(e => new
        {
            e.Id, e.Title, e.TitleEn, e.Subtitle, e.SubtitleEn, e.Slug, e.Description, e.DescriptionEn, e.StartDate, e.EndDate, e.HasTime,
            e.IsPublished, e.IsInvitationOnly, e.IsApplicationEvent, e.HeroImageUrl, e.HeroImageOffsetY, e.LocationId,
            Location = e.Location == null ? null : new { e.Location.Id, e.Location.Name, e.Location.Address },
            ParticipantCategories = e.ParticipantCategories.Select(c => new { c.Id, c.Name, c.Price, c.SortOrder }),
        }));
    }

    // Kalender-Abo (iCal) mit denselben Veranstaltungen wie die öffentliche Liste oben
    // (veröffentlicht, nicht geheim) — für Google/Outlook/Apple/Nextcloud-Kalender. Vergangene
    // Veranstaltungen nur bis ein Jahr zurück, damit der Feed klein bleibt.
    [HttpGet("calendar.ics")]
    public async Task<IActionResult> GetCalendar(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var host = Uri.TryCreate(siteUrl, UriKind.Absolute, out var uri) ? uri.Host : "larp-art";
        var since = DateTime.UtcNow.AddYears(-1);

        var events = await db.Events
            .Where(e => e.IsPublished && !e.IsSecret && e.EndDate >= since)
            .OrderBy(e => e.StartDate)
            .Include(e => e.Location)
            .ToListAsync(ct);

        var items = events.Select(e =>
        {
            var url = $"{siteUrl}/events/{e.Slug}";
            var description = string.Join("\n\n", new[] { EventText.Subtitle(e), EventText.Description(e), url }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            var location = string.Join(", ", new[] { e.Location?.Name, e.Location?.Address }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            return new IcsEvent($"{e.Id}@{host}", EventText.Title(e), e.StartDate, e.EndDate, e.HasTime,
                description, location, url);
        });

        var calendarName = string.IsNullOrWhiteSpace(settings?.SiteName) ? L.T("events.calendar.name") : settings.SiteName!;
        var ics = IcsCalendarWriter.Write(calendarName, items, DateTime.UtcNow);
        Response.Headers.CacheControl = "public, max-age=900";
        Response.Headers.Vary = RequestLanguageMiddleware.Header;
        return File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", L.T("events.calendar.fileName"));
    }

    // RSS-Feed der kommenden Veranstaltungen — dieselbe Auswahl wie die öffentliche Liste und das Kalender-Abo (veröffentlicht,
    // nicht geheim), aber nur, was noch nicht vorbei ist: Feedreader und LARP-Kalender sollen neue Termine mitbekommen.
    // Neueste zuerst nach Veröffentlichung (es gibt keinen eigenen Zeitpunkt dafür, deshalb die Erstellzeit).
    [HttpGet("feed.rss")]
    public async Task<IActionResult> GetRssFeed(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var today = DateTime.UtcNow.Date;

        var events = await db.Events
            .Where(e => e.IsPublished && !e.IsSecret && e.EndDate >= today)
            .OrderByDescending(e => e.CreatedAt)
            .Include(e => e.Location)
            .ToListAsync(ct);

        var items = events.Select(e =>
        {
            var when = RssFeedWriter.DateRange(e.StartDate, e.EndDate, e.HasTime);
            var where = string.Join(", ", new[] { e.Location?.Name, e.Location?.Address }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var text = string.Join(" ", new[] { EventText.Subtitle(e).Trim(), RssFeedWriter.PlainText(EventText.Description(e)) }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var description = string.Join("\n\n", new[] { string.IsNullOrEmpty(where) ? when : $"{when} · {where}", text }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            return new RssItem($"urn:uuid:{e.Id}", EventText.Title(e), $"{siteUrl}/events/{e.Slug}", description, e.CreatedAt);
        });

        var siteName = string.IsNullOrWhiteSpace(settings?.SiteName) ? null : settings.SiteName!.Trim();
        var xml = RssFeedWriter.Write(
            siteName == null ? L.T("events.feed.title") : L.T("events.feed.titleWithSite", ("site", siteName)),
            $"{siteUrl}/events", $"{siteUrl}/api/events/feed.rss",
            siteName == null ? L.T("events.feed.description") : L.T("events.feed.descriptionWithSite", ("site", siteName)),
            items, DateTime.UtcNow);
        Response.Headers.CacheControl = "public, max-age=900";
        Response.Headers.Vary = RequestLanguageMiddleware.Header;
        return File(xml, "application/rss+xml; charset=utf-8");
    }

    // Wer mit einer Rolle für alle Veranstaltungen den Editor sehen darf (sonst per Freigabe, siehe EventAccess)
    private const string Staff = "Admin,Editor,Registrar,Observer,Kassenwart,EventManager,Ticketverwaltung";

    // Vorschau nicht veröffentlichter Veranstaltungen
    private async Task<bool> CanPreviewAsync(Event ev, IAuthorizationService auth, CancellationToken ct) =>
        (await auth.AuthorizeAsync(User, "EditEvents")).Succeeded
        || await permissions.EventRightsAsync(User, ev.Id, ct) != EventRights.None;

    [HttpGet("{slug}")]
    public async Task<IActionResult> GetBySlug(string slug, [FromServices] IAuthorizationService auth,
        [FromServices] Microsoft.AspNetCore.Identity.UserManager<ApplicationUser> userManager, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.DiscountOptions)
            .Include(e => e.Contents.Where(c => c.IsPublished).OrderBy(c => c.SortOrder))
            .Include(e => e.Location)
            .Include(e => e.ParticipantCategories.OrderBy(c => c.SortOrder))
            .Include(e => e.AdditionalBookings.OrderBy(b => b.SortOrder))
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);

        if (ev == null) return NotFound();
        // Noch nicht veröffentlicht: Vorschau nur mit Bearbeiten-Recht oder Freigabe, für alle anderen wie nicht vorhanden
        if (!ev.IsPublished && !await CanPreviewAsync(ev, auth, ct)) return NotFound();

        // Bewerbungsveranstaltung: Eingegangene Anmeldungen belegen noch keinen Platz (ApplicationEvents)
        var categoryBookingCounts = await db.Registrations
            .Where(r => r.EventId == ev.Id).Where(ApplicationEvents.OccupiesPlace(ev.IsApplicationEvent))
            .GroupBy(r => r.ParticipantCategoryId)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.CategoryId, g => g.Count, ct);

        // Preisstufen: je Ticketart die Staffel (Stufenende, Preis) und der heute gültige Preis
        var priceStages = PriceStages.For(ev);
        var stageToday = PriceStages.Today();
        var currentStage = PriceStages.StageOn(priceStages, stageToday);
        var categoriesWithSlots = ev.ParticipantCategories.OrderBy(c => c.SortOrder).Select(c => new {
            c.Id, c.Name, c.Count, c.Price, c.SortOrder, c.InfoPrompt,
            CurrentPrice = priceStages.Count == 0 ? c.Price : PriceStages.PriceIn(currentStage, c),
            StagePrices = priceStages.Select(s => new { s.Id, Price = PriceStages.PriceIn(s, c) }).ToList(),
            FreeSlots = c.Count.HasValue
                ? (int?)(c.Count.Value - (categoryBookingCounts.TryGetValue(c.Id, out var n) ? n : 0))
                : (int?)null
        }).ToList();

        var totalCapacity = categoriesWithSlots.Sum(c => c.Count ?? 0);

        // Belegungszähler für Zusatzbuchungen (Self-Service + beim Anmelden)
        var addonIds = ev.AdditionalBookings.Select(b => b.Id).ToList();
        var selfServiceCounts = addonIds.Count == 0 ? [] : await db.RegistrationAddons
            .Where(ra => addonIds.Contains(ra.AdditionalBookingId) && ra.Status == "Booked" && !ra.Registration.IsDeleted
                      && ra.Registration.Status != "Cancelled" && ra.Registration.Status != "Transferred")
            .GroupBy(ra => ra.AdditionalBookingId)
            .Select(g => new { AddonId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.AddonId, g => g.Count, ct);

        var regJsons = addonIds.Count == 0 ? [] : await db.Registrations
            .Where(r => r.EventId == ev.Id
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
                foreach (var id in ids.Where(addonIds.Contains))
                    adminCounts[id] = (adminCounts.TryGetValue(id, out var c) ? c : 0) + 1;
            }
            catch { }
        }

        var additionalBookingsWithAvailability = ev.AdditionalBookings.Select(b =>
        {
            var booked = (selfServiceCounts.TryGetValue(b.Id, out var s) ? s : 0)
                       + (adminCounts.TryGetValue(b.Id, out var a) ? a : 0);
            return new
            {
                b.Id, b.Name, b.Price, b.Description, b.SortOrder,
                b.TotalCapacity, b.IsAvailableForSelfService, b.CancellationMode, b.CancellationTerms,
                Available = b.TotalCapacity.HasValue ? (int?)Math.Max(0, b.TotalCapacity.Value - booked) : null,
            };
        }).ToList();

        // Rabattoptionen für das Anmeldeformular: Restriction "login" = nur mit Konto (wird mit Hinweis angezeigt);
        // eingeloggt, aber ohne passende Rolle = gar nicht anzeigen. Rollennamen bleiben auf dem Server.
        // Optionen mit Rabattcode fehlen hier ganz (samt Code), sie gibt erst CheckDiscountCode heraus.
        // Abgeschaltete Bereiche (EventModules) liefert die Seite nicht aus; ihre Daten bleiben in der Veranstaltung
        bool On(string key) => EventModules.On(ev, key);
        var offeredDiscounts = On(EventModules.Discounts) ? ev.DiscountOptions.ToList() : [];
        var account = offeredDiscounts.Count == 0 ? DiscountRules.Account.Anonymous : await DiscountRules.LoadAccountAsync(User, userManager);
        var discountOptions = offeredDiscounts.Where(o => o.Code == null).OrderBy(o => o.SortOrder)
            .Select(o => new { Option = o, Restriction = DiscountRules.Restriction(o, account) })
            .Where(x => x.Restriction != DiscountRules.MissingRole)
            .Select(x => PublicDiscountOption(x.Option, x.Restriction)).ToList();

        var registrationFields = await db.RegistrationFields
            .Where(f => f.EventId == ev.Id)
            .OrderBy(f => f.SortOrder)
            .Select(f => new { f.Id, f.Label, f.FieldType, f.OptionsJson, f.Placeholder, f.IsRequired, f.SortOrder })
            .ToListAsync(ct);

        // Nie ganze Entitäten ausgeben: Ort und Inhalte verweisen zurück auf die Veranstaltung und brächten alle Rabattoptionen
        // samt Codes mit (IgnoreCycles hilft nicht, die Antwort selbst ist nicht die Veranstaltung).
        return Ok(new { ev.Id, ev.Title, ev.TitleEn, ev.Subtitle, ev.SubtitleEn, ev.Slug, ev.Description, ev.DescriptionEn, ev.StartDate, ev.EndDate,
            ev.HasTime, ev.IsPublished, ev.IsSecret, ev.IsInvitationOnly, ev.IsApplicationEvent, ev.LocationId,
            Location = ev.Location == null ? null : new
            {
                ev.Location.Id, ev.Location.Name, ev.Location.Address, ev.Location.GoogleMapsUrl,
                // Koordinaten notfalls aus dem Google-Maps-Link, damit OpenStreetMap und HERE auch alte Locations finden
                Latitude = LocationGeo.Of(ev.Location)?.Lat, Longitude = LocationGeo.Of(ev.Location)?.Lng,
                ev.Location.What3Words,
            },
            ev.LocationNotes, ev.LocationNotesEn,
            // Wortlaut der Einwilligung für Gesundheitsangaben im Anmeldeformular; null = der Betreiber verlangt keine
            HealthConsentText = await db.SiteSettings.Select(s => s.HealthConsentEnabled).FirstOrDefaultAsync(ct) ? HealthConsent.Text() : null,
            TotalCapacity = totalCapacity, ev.ShowFreeSlots, ev.HideCapacity,
            WaitlistWhenFull = EventModules.WaitlistWhenFull(ev.ModuleConfigJson),
            PaymentPolicy = priceStages.Count > 0 ? PaymentPolicies.Stages : PaymentPolicies.Deadline,
            PriceStages = priceStages.Select(s => new
            {
                s.Id, s.EndsOn, s.Label, Current = currentStage?.Id == s.Id, Past = s.EndsOn < stageToday,
            }).ToList(),
            DiscountOptions = discountOptions,
            HasDiscountCodes = offeredDiscounts.Any(o => o.Code != null),
            MinAge = EventModules.EffectiveMinAge(ev),
            TargetAudience = On(EventModules.TargetAudience) ? ev.TargetAudience : null,
            TargetAudienceEn = On(EventModules.TargetAudience) ? ev.TargetAudienceEn : null,
            Accommodation = On(EventModules.Accommodation) ? ev.Accommodation : null,
            AccommodationEn = On(EventModules.Accommodation) ? ev.AccommodationEn : null,
            Catering = On(EventModules.CateringTavern) ? ev.Catering : null,
            CateringEn = On(EventModules.CateringTavern) ? ev.CateringEn : null,
            Tavern = On(EventModules.CateringTavern) ? ev.Tavern : null,
            TavernEn = On(EventModules.CateringTavern) ? ev.TavernEn : null,
            Note = On(EventModules.Notices) ? ev.Note : null,
            NoteEn = On(EventModules.Notices) ? ev.NoteEn : null,
            RegistrationInfo = On(EventModules.Notices) ? ev.RegistrationInfo : null,
            RegistrationInfoEn = On(EventModules.Notices) ? ev.RegistrationInfoEn : null,
            ev.AgbUrl, ev.AgbFileName,
            // Ohne den Bereich fragt das Formular keinen Charaktertyp ab (leere Liste hieße sonst "alle Typen")
            CharacterTypesEnabled = On(EventModules.CharacterTypes),
            CharacterTypesJson = On(EventModules.CharacterTypes) ? ev.CharacterTypesJson : null,
            VatPercent = EventModules.EffectiveVatPercent(ev), ev.HeroImageUrl, ev.HeroImageOffsetY,
            ev.PageSectionsJson, ev.FormSectionsJson, ev.RequiredFormFieldsJson,
            Contents = (On(EventModules.AdditionalContent) ? ev.Contents : [])
                .Select(c => new { c.Id, c.Title, c.TitleEn, c.ContentType, c.Body, c.BodyEn, c.SortOrder, c.IsPublished }),
            ParticipantCategories = categoriesWithSlots,
            AdditionalBookings = On(EventModules.AdditionalBookings) ? additionalBookingsWithAvailability : [],
            RegistrationFields = registrationFields });
    }

    /// <summary>
    /// Dauerhafte Kennung eines Events (für Partner die Adresse <c>/e/&lt;Id&gt;</c>, siehe LdxEvents.EventId) auf den heutigen
    /// Slug der Eventseite auflösen: Der Slug lässt sich im Editor ändern, die Id nicht. Nur veröffentlichte, nicht geheime Events.
    /// </summary>
    [HttpGet("by-id/{id:guid}")]
    public async Task<IActionResult> SlugById(Guid id, CancellationToken ct)
    {
        var slug = await db.Events.Where(e => e.Id == id && e.IsPublished && !e.IsSecret).Select(e => e.Slug).FirstOrDefaultAsync(ct);
        return slug == null ? NotFound() : Ok(new { slug });
    }

    [HttpGet("{slug}/invitation-check")]
    [EnableRateLimiting("invitation-check")]
    public async Task<IActionResult> CheckInvitation(string slug, [FromQuery] string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return BadRequest();

        var ev = await db.Events.FirstOrDefaultAsync(e => e.Slug == slug && e.IsPublished, ct);
        if (ev == null) return NotFound();

        if (!ev.IsInvitationOnly) return Ok(new { invited = true });

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var invited = await db.EventInvitations.AnyAsync(i => i.EventId == ev.Id && i.Email == normalizedEmail, ct);
        return Ok(new { invited });
    }

    // Rabattcode prüfen: liefert nur die damit freigeschaltete Option (wie im Anmeldeformular, ohne Code). Gegen Durchprobieren
    // pro IP begrenzt; bei der Anmeldung prüft RegistrationsController.Register den Code erneut.
    [HttpPost("{slug}/discount-code/check")]
    [EnableRateLimiting("discount-code")]
    public async Task<IActionResult> CheckDiscountCode(string slug, [FromBody] DiscountCodeCheckRequest request, [FromServices] IAuthorizationService auth,
        [FromServices] Microsoft.AspNetCore.Identity.UserManager<ApplicationUser> userManager, CancellationToken ct)
    {
        var ev = await db.Events.Include(e => e.DiscountOptions).FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null || (!ev.IsPublished && !await CanPreviewAsync(ev, auth, ct))) return NotFound();

        // Rabatte der Veranstaltung abgeschaltet: kein Code gilt
        var option = EventModules.On(ev, EventModules.Discounts) ? DiscountRules.FindByCode(ev.DiscountOptions, request.Code) : null;
        if (option == null) return NotFound(new { error = L.T("pricing.discount.codeUnknown"), code = "invalid" });
        var restriction = DiscountRules.Restriction(option, await DiscountRules.LoadAccountAsync(User, userManager));
        if (restriction == DiscountRules.MissingRole)
            return BadRequest(new { error = L.T("pricing.discount.codeNotForAccount"), code = DiscountRules.MissingRole });
        if (DiscountRules.CodeProblem(option, await DiscountRules.RedemptionCountAsync(db, ev.Id, option.Id, ct), DateTime.UtcNow) is string problem)
            return BadRequest(new { error = DiscountRules.CodeProblemMessage(problem), code = problem });
        return Ok(PublicDiscountOption(option, restriction));
    }

    // Eine Rabattoption, wie das Anmeldeformular sie sieht: ohne Code, Rollen und Einlöse-Grenzen
    public static object PublicDiscountOption(EventDiscountOption o, string? restriction) => new
    {
        o.Id, o.Label, o.Amount, o.PerCategory, o.RequiresReason,
        CategoryAmounts = DiscountRules.CategoryAmounts(o).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        Restriction = restriction,
    };

    /// <summary>Wer anlegt, wird Eventadmin. Bei Rollen mit der Zuständigkeit "Veranstaltungen der Rolle" bekommt auch die Rolle Zugriff.</summary>
    [Authorize(Policy = "CreateEvents")]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateEventRequest request, CancellationToken ct)
    {
        var slug = GenerateSlug(request.Title);
        if (await db.Events.AnyAsync(e => e.Slug == slug, ct))
            return Conflict(new { error = L.T("events.slugTaken") });

        var ev = new Event
        {
            Id = Guid.NewGuid(),
            Title = request.Title,
            Slug = slug,
            Description = request.Description,
            StartDate = DateTime.SpecifyKind(request.StartDate, DateTimeKind.Utc),
            EndDate = DateTime.SpecifyKind(request.EndDate, DateTimeKind.Utc),
            HasTime = request.HasTime,
            LocationId = request.LocationId
        };
        if (await GrantCreatorAsync(ev, request.OwnerRole, sourceId: null, ct) is { } ownerError) return ownerError;
        // Abschaltbare Bereiche nach der Vorlage der Instanz (Konfiguration → Events), im Editor je Veranstaltung änderbar
        EventModuleDefaults.Apply(ev, await db.SiteSettings.FirstOrDefaultAsync(ct));

        db.Events.Add(ev);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetBySlug), new { slug = ev.Slug }, new { ev.Id, ev.Slug });
    }

    // Neue Veranstaltung: Ersteller als Eventadmin eintragen, dazu höchstens eine Rolle, für die die Person Veranstaltungen anlegt.
    // Ohne Angabe die einzige mögliche Rolle (beim Duplizieren die der Vorlage). Bei mehreren nur der Ersteller, damit keine Rolle
    // versehentlich Zugriff bekommt. Speichert nicht.
    private async Task<IActionResult?> GrantCreatorAsync(Event ev, string? ownerRole, Guid? sourceId, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return null;
        var roles = await permissions.EventOwnerRolesAsync(User, ct) ?? [];
        if (sourceId != null && roles.Count > 1)
        {
            var sourceRoles = await db.EventAccesses.Where(a => a.EventId == sourceId && a.RoleName != null && roles.Contains(a.RoleName))
                .Select(a => a.RoleName!).ToListAsync(ct);
            if (sourceRoles.Count == 1) ownerRole = sourceRoles[0];
        }
        // Leerer Text heißt ausdrücklich "nur ich", fehlt die Angabe, gilt die einzige Rolle
        ownerRole = ownerRole == null && roles.Count == 1 ? roles[0] : string.IsNullOrWhiteSpace(ownerRole) ? null : ownerRole;
        if (ownerRole != null && !roles.Contains(ownerRole))
            return BadRequest(new { error = L.T("events.roleNotAllowed") });

        ev.CreatedByUserId = userId;
        db.EventAccesses.Add(new EventAccess { EventId = ev.Id, UserId = userId, Rights = EventRights.All, GrantedByUserId = userId });
        if (ownerRole != null)
            db.EventAccesses.Add(new EventAccess { EventId = ev.Id, RoleName = ownerRole, Rights = EventRights.All & ~EventRights.Admin, GrantedByUserId = userId });
        return null;
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateEventRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FindAsync([id], ct);
        if (ev == null) return NotFound();

        ev.Title = request.Title;
        ev.Description = request.Description;
        ev.StartDate = DateTime.SpecifyKind(request.StartDate, DateTimeKind.Utc);
        ev.EndDate = DateTime.SpecifyKind(request.EndDate, DateTimeKind.Utc);
        ev.HasTime = request.HasTime;
        ev.IsPublished = request.IsPublished;
        // Andere Location: ausgeblendeter Hinweis galt der alten
        if (ev.LocationId != request.LocationId) ev.LocationNewsHiddenAt = null;
        ev.LocationId = request.LocationId;

        await db.SaveChangesAsync(ct);
        WakePartnerCalendars();
        return NoContent();
    }

    // Partner-Kalender gleich abgleichen statt erst beim nächsten Minutenlauf (ohne laufenden Dienst, z.B. in Tests, nichts tun)
    private void WakePartnerCalendars() => HttpContext?.RequestServices?.GetService<PartnerCalendarSignal>()?.Wake();

    [Authorize(Roles = "Admin")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var ev = await db.Events.FindAsync([id], ct);
        if (ev == null) return NotFound();

        db.Events.Remove(ev);
        await db.SaveChangesAsync(ct);
        WakePartnerCalendars();
        return NoContent();
    }

    // ── Admin-Event-Verwaltung ────────────────────────────────────────────────

    // Wer anlegen darf, sieht die (anfangs leere) Liste der eigenen und freigegebenen Veranstaltungen
    [EventAccess(EventRights.View, GlobalRoles = Staff, GlobalPolicy = "CreateEvents", Route = EventRoute.Any)]
    [HttpGet("~/api/admin/events")]
    public async Task<IActionResult> GetAllAdmin(CancellationToken ct)
    {
        var visible = await EventVisibility.IdsAsync(permissions, User, EventRights.View, Staff, ct);
        var events = await db.Events
            .Where(e => visible == null || visible.Contains(e.Id))
            .OrderBy(e => e.StartDate)
            .Select(e => new
            {
                e.Id, e.Title, e.Slug, e.Description,
                e.StartDate, e.EndDate, e.HasTime,
                e.IsPublished, e.IsSecret, e.IsInvitationOnly, e.LocationId,
                RegistrationCount = db.Registrations.Count(r => r.EventId == e.Id)
            })
            .ToListAsync(ct);

        return Ok(events);
    }

    [EventAccess(EventRights.View, GlobalRoles = Staff, Route = EventRoute.Id)]
    [HttpGet("~/api/admin/events/{id:guid}")]
    public async Task<IActionResult> GetDetailAdmin(Guid id, [FromServices] IAuthorizationService auth, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.Location)
            .Include(e => e.ParticipantCategories.OrderBy(c => c.SortOrder))
            .Include(e => e.AdditionalBookings.OrderBy(b => b.SortOrder))
            .Include(e => e.Contents.OrderBy(c => c.SortOrder))
            .Include(e => e.Invitations.OrderBy(i => i.InvitedAt))
            .Include(e => e.RegistrationFields.OrderBy(f => f.SortOrder))
            .Include(e => e.DiscountOptions.OrderBy(o => o.SortOrder))
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id, ct);
        if (ev == null) return NotFound();

        // Ohne Recht zum Bearbeiten und ohne Rolle für alle Veranstaltungen: ohne Adressen der Einladungen und ohne Rabattcodes
        if (!Staff.Split(',').Any(User.IsInRole) && !(await permissions.EventRightsAsync(User, id, ct)).HasFlag(EventRights.Edit)
            && !(await auth.AuthorizeAsync(User, "EditEvents")).Succeeded)
        {
            ev.Invitations = [];
            foreach (var option in ev.DiscountOptions) option.Code = null;
        }
        return Ok(ev);
    }

    /// <summary>Locations zur Auswahl im Editor (nur Name und ob inaktiv), auch ohne das Recht für den Bereich Locations.</summary>
    [EventAccess(EventRights.View, GlobalRoles = Staff, Route = EventRoute.Any)]
    [HttpGet("~/api/admin/events/locations")]
    public async Task<IActionResult> GetLocationChoices(CancellationToken ct) =>
        Ok(await db.Locations.OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, l.Inactive }).ToListAsync(ct));

    /// <summary>Welche Konten für die Veranstaltung gelten, nur zur Anzeige: Name und bei der IBAN die letzten vier Stellen.</summary>
    [EventAccess(EventRights.View, GlobalRoles = Staff, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpGet("~/api/admin/events/{id:guid}/payment-accounts")]
    public async Task<IActionResult> GetPaymentAccounts(Guid id, [FromServices] IPaymentRecipientService recipients, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking().Include(e => e.ParticipantCategories.OrderBy(c => c.SortOrder)).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (ev == null) return NotFound();
        var result = new List<object>();
        foreach (var category in ev.ParticipantCategories)
        {
            var data = await recipients.BuildPaymentRequestDataAsync(category.Id, ct);
            var iban = data?.Iban.Replace(" ", "") ?? "";
            result.Add(new
            {
                CategoryId = category.Id, category.Name,
                Bank = data == null || iban.Length == 0 ? null : $"{data.Kontoinhaber} (…{(iban.Length > 4 ? iban[^4..] : iban)})",
                PayPal = data?.PayPalMeName,
            });
        }
        return Ok(result);
    }

    // Für die Warnung bei den Erinnerungen der Preisstufen: so viele Tickets sind bestätigt bzw. teilbezahlt und könnten je Stufe
    // eine Mail bekommen (obere Grenze; wer bezahlt hat oder dessen Preis nicht steigt, bekommt keine)
    [EventAccess(EventRights.View, GlobalRoles = Staff, Route = EventRoute.Id)]
    [HttpGet("~/api/admin/events/{id:guid}/open-payments")]
    public async Task<IActionResult> OpenPayments(Guid id, CancellationToken ct) => Ok(new
    {
        Count = await db.Registrations.CountAsync(r => r.EventId == id && !r.IsDeleted
            && (r.Status == "Confirmed" || r.Status == "PartialPayment" || r.Status == "Pending"), ct),
    });

    // Einlösungen je Rabattoption ({"<Options-Id>": Anzahl}) für "bisher eingelöst x/y" im Event-Editor (wer ihn sehen darf, wie GetDetailAdmin)
    [EventAccess(EventRights.View, GlobalRoles = Staff, Route = EventRoute.Id)]
    [HttpGet("~/api/admin/events/{id:guid}/discount-redemptions")]
    public async Task<IActionResult> GetDiscountRedemptions(Guid id, CancellationToken ct) =>
        Ok(await DiscountRules.RedemptionCountsAsync(db, id, ct));

    // Rollen für "Rabatt nur für Rollen" im Event-Editor (die Rollenverwaltung selbst ist nur für Admins)
    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Any)]
    [HttpGet("~/api/admin/events/discount-roles")]
    public async Task<IActionResult> GetDiscountRoles(CancellationToken ct)
    {
        var roles = await db.Roles.Where(r => r.Name != null).Select(r => r.Name!).OrderBy(n => n).ToListAsync(ct);
        return Ok(roles);
    }

    // Vollständige Kopie einer Veranstaltung (neue Id, ansonsten identisch) samt aller
    // Definitionsdaten (Ticketkategorien, Teilnehmerkategorien, Zusatzbuchungen, Inhaltsbereiche,
    // Einladungen, Anmeldeformularfelder) — bewusst NICHT kopiert: Anmeldungen/Registrierungen,
    // Zimmerplanung (DistributionRoom/-Position), da das operative Daten einer konkreten
    // Durchführung sind, kein Teil der Veranstaltungs-"Vorlage". Startet immer unveröffentlicht,
    // selbst wenn das Original veröffentlicht ist — verhindert, dass versehentlich zwei
    // identische Events gleichzeitig öffentlich sichtbar sind.
    // Braucht beides: anlegen dürfen und die Vorlage bearbeiten dürfen. Die Freigabeliste wird nicht kopiert.
    [Authorize(Policy = "CreateEvents")]
    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPost("~/api/admin/events/{id:guid}/duplicate")]
    public async Task<IActionResult> Duplicate(Guid id, CancellationToken ct)
    {
        var source = await db.Events
            .Include(e => e.Contents)
            .Include(e => e.Invitations)
            .Include(e => e.RegistrationFields)
            .Include(e => e.TicketTypes)
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .Include(e => e.DiscountOptions)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

        if (source == null) return NotFound();

        var newEventId = Guid.NewGuid();
        var slug = await NextAvailableSlugAsync(source.Slug, ct);

        var copy = new Event
        {
            Id = newEventId,
            Title = L.T("events.copy.title", ("title", source.Title)),
            TitleEn = string.IsNullOrEmpty(source.TitleEn) ? source.TitleEn : L.T("events.copy.title", ("title", source.TitleEn)),
            Subtitle = source.Subtitle,
            SubtitleEn = source.SubtitleEn,
            Slug = slug,
            Description = source.Description,
            DescriptionEn = source.DescriptionEn,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            HasTime = source.HasTime,
            IsPublished = false,
            CreatedAt = DateTime.UtcNow,
            LocationId = source.LocationId,
            LocationNotes = source.LocationNotes,
            LocationNotesEn = source.LocationNotesEn,
            TotalCapacity = source.TotalCapacity,
            ShowFreeSlots = source.ShowFreeSlots,
            HideCapacity = source.HideCapacity,
            PaymentDeadlineMode = source.PaymentDeadlineMode,
            PaymentDeadlineDays = source.PaymentDeadlineDays,
            PaymentDeadlineDate = source.PaymentDeadlineDate,
            PaymentDeadlineAlwaysShowDate = source.PaymentDeadlineAlwaysShowDate,
            LateFeeEnabled = source.LateFeeEnabled,
            LateFeeTrigger = source.LateFeeTrigger,
            LateFeePerCategory = source.LateFeePerCategory,
            LateFeeAmount = source.LateFeeAmount,
            PaymentPolicy = source.PaymentPolicy,
            StageReminderMode = source.StageReminderMode,
            StageReminderDays = source.StageReminderDays,
            MinAge = source.MinAge,
            HeroImageUrl = source.HeroImageUrl,
            HeroImageOffsetY = source.HeroImageOffsetY,
            CancellationPolicyJson = source.CancellationPolicyJson,
            TargetAudience = source.TargetAudience,
            TargetAudienceEn = source.TargetAudienceEn,
            Accommodation = source.Accommodation,
            AccommodationEn = source.AccommodationEn,
            Catering = source.Catering,
            CateringEn = source.CateringEn,
            Tavern = source.Tavern,
            TavernEn = source.TavernEn,
            Note = source.Note,
            NoteEn = source.NoteEn,
            RegistrationInfo = source.RegistrationInfo,
            RegistrationInfoEn = source.RegistrationInfoEn,
            AgbUrl = source.AgbUrl,
            AgbFileName = source.AgbFileName,
            CharacterTypesJson = source.CharacterTypesJson,
            MaxApplicationsPerRegistration = source.MaxApplicationsPerRegistration,
            VatPercent = source.VatPercent,
            IsSecret = source.IsSecret,
            IsInvitationOnly = source.IsInvitationOnly,
            IsApplicationEvent = source.IsApplicationEvent,
            InPartnerCalendars = source.InPartnerCalendars,
            PartnerCalendarCharta = source.PartnerCalendarCharta,
            HasDeposit = source.HasDeposit,
            UniformDepositAmount = source.UniformDepositAmount,
            CheckInCanCreateTickets = source.CheckInCanCreateTickets,
            CheckInCanEditTickets = source.CheckInCanEditTickets,
            CheckInMapWeb = source.CheckInMapWeb,
            CheckInMapApp = source.CheckInMapApp,
            TicketCodeFormat = source.TicketCodeFormat,
            TicketCodeInEmail = source.TicketCodeInEmail,
            CharacterEditEnabled = source.CharacterEditEnabled,
            CharacterEditUntil = source.CharacterEditUntil,
            PageSectionsJson = source.PageSectionsJson,
            FormSectionsJson = source.FormSectionsJson,
            RequiredFormFieldsJson = source.RequiredFormFieldsJson,
            ModuleConfigJson = source.ModuleConfigJson,
            PaymentRecipientId = source.PaymentRecipientId,
            AllowBankTransfer = source.AllowBankTransfer,
            AllowPayPal = source.AllowPayPal,
            AllowStripe = source.AllowStripe,
            PayPalRecipientId = source.PayPalRecipientId,
        };
        if (await GrantCreatorAsync(copy, ownerRole: null, sourceId: id, ct) is { } ownerError) return ownerError;
        db.Events.Add(copy);

        foreach (var c in source.Contents)
        {
            var contentId = Guid.NewGuid();
            // Die Position auf der Seite steht unter der Id des Inhaltsbereichs, die Kopie bekommt eine neue
            copy.PageSectionsJson = copy.PageSectionsJson?.Replace($"content:{c.Id}", $"content:{contentId}", StringComparison.OrdinalIgnoreCase);
            db.EventContents.Add(new EventContent
            {
                Id = contentId,
                EventId = newEventId,
                Title = c.Title,
                TitleEn = c.TitleEn,
                ContentType = c.ContentType,
                Body = c.Body,
                BodyEn = c.BodyEn,
                SortOrder = c.SortOrder,
                IsPublished = c.IsPublished,
                UpdatedAt = DateTime.UtcNow,
            });
        }

        foreach (var i in source.Invitations)
            db.EventInvitations.Add(new EventInvitation
            {
                Id = Guid.NewGuid(),
                EventId = newEventId,
                Email = i.Email,
                InvitedAt = DateTime.UtcNow,
                InvitationSent = false,
                SentAt = null,
            });

        foreach (var f in source.RegistrationFields)
            db.RegistrationFields.Add(new RegistrationField
            {
                Id = Guid.NewGuid(),
                EventId = newEventId,
                Label = f.Label,
                FieldType = f.FieldType,
                OptionsJson = f.OptionsJson,
                Placeholder = f.Placeholder,
                IsRequired = f.IsRequired,
                SortOrder = f.SortOrder,
            });

        foreach (var t in source.TicketTypes)
            db.TicketTypes.Add(new TicketType
            {
                Id = Guid.NewGuid(),
                EventId = newEventId,
                Name = t.Name,
                Description = t.Description,
                Price = t.Price,
                TotalCapacity = t.TotalCapacity,
                MaxPerUser = t.MaxPerUser,
                RequiresApplication = t.RequiresApplication,
                HasPrimarySecondaryChoice = t.HasPrimarySecondaryChoice,
                IsActive = t.IsActive,
            });

        var newCategoryIds = source.ParticipantCategories.ToDictionary(p => p.Id, _ => Guid.NewGuid());
        foreach (var p in source.ParticipantCategories)
            db.EventParticipantCategories.Add(new EventParticipantCategory
            {
                Id = newCategoryIds[p.Id],
                EventId = newEventId,
                Name = p.Name,
                Count = p.Count,
                Price = p.Price,
                SortOrder = p.SortOrder,
                HasOnSitePaymentSurcharge = p.HasOnSitePaymentSurcharge,
                OnSitePaymentSurchargeAmount = p.OnSitePaymentSurchargeAmount,
                DepositAmount = p.DepositAmount,
                InfoPrompt = p.InfoPrompt,
                PaymentRecipientId = p.PaymentRecipientId,
                PayPalRecipientId = p.PayPalRecipientId,
                NoBankTransfer = p.NoBankTransfer,
                NoPayPal = p.NoPayPal,
                LateFeeAmount = p.LateFeeAmount,
            });

        // Preisstufen mit Preisen je Ticketart auf die neuen Ticketart-IDs umgeschrieben (Daten wie beim Zahlungsziel übernommen)
        copy.PriceStagesJson = PriceStages.ToJson(PriceStages.Parse(source.PriceStagesJson).Select(s => new PriceStage
        {
            EndsOn = s.EndsOn, Label = s.Label,
            Prices = s.Prices.Where(kv => newCategoryIds.ContainsKey(kv.Key)).ToDictionary(kv => newCategoryIds[kv.Key], kv => kv.Value),
        }).ToList());

        // Rabattoptionen mit Beträgen je Ticketart auf die neuen Ticketart-IDs umgeschrieben
        foreach (var o in source.DiscountOptions)
            db.EventDiscountOptions.Add(new EventDiscountOption
            {
                Id = Guid.NewGuid(), EventId = newEventId, Label = o.Label, Amount = o.Amount, PerCategory = o.PerCategory,
                CategoryAmountsJson = JsonSerializer.Serialize(DiscountRules.CategoryAmounts(o)
                    .Where(kv => newCategoryIds.ContainsKey(kv.Key)).ToDictionary(kv => newCategoryIds[kv.Key], kv => kv.Value)),
                RequiresReason = o.RequiresReason, RequiresLogin = o.RequiresLogin, AllowedRolesJson = o.AllowedRolesJson, SortOrder = o.SortOrder,
                Code = o.Code, MaxRedemptions = o.MaxRedemptions, CodeValidUntil = o.CodeValidUntil,
            });

        foreach (var b in source.AdditionalBookings)
            db.EventAdditionalBookings.Add(new EventAdditionalBooking
            {
                Id = Guid.NewGuid(),
                EventId = newEventId,
                Name = b.Name,
                Price = b.Price,
                Description = b.Description,
                SortOrder = b.SortOrder,
                TotalCapacity = b.TotalCapacity,
                IsAvailableForSelfService = b.IsAvailableForSelfService,
                CancellationMode = b.CancellationMode,
                CancellationTerms = b.CancellationTerms,
            });

        await db.SaveChangesAsync(ct);
        return Ok(new { copy.Id, copy.Slug });
    }

    // Hängt bei Bedarf "-kopie", "-kopie-2", "-kopie-3", ... an, bis ein freier Slug gefunden
    // ist — Slug ist die öffentliche URL-Kennung (/events/{slug}) und muss eindeutig sein,
    // kann bei einem Duplikat also nie 1:1 identisch mit dem Original bleiben.
    private async Task<string> NextAvailableSlugAsync(string baseSlug, CancellationToken ct)
    {
        var candidate = $"{baseSlug}-kopie";
        var n = 2;
        while (await db.Events.AnyAsync(e => e.Slug == candidate, ct))
        {
            candidate = $"{baseSlug}-kopie-{n}";
            n++;
        }
        return candidate;
    }

    // ── Inhaltsbereiche ──────────────────────────────────────────────────────

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPost("~/api/admin/events/{id:guid}/contents")]
    public async Task<IActionResult> AddContent(Guid id, [FromBody] ContentRequest request, CancellationToken ct)
    {
        if (!await db.Events.AnyAsync(e => e.Id == id, ct)) return NotFound();

        var maxSort = await db.EventContents
            .Where(c => c.EventId == id)
            .Select(c => (int?)c.SortOrder)
            .MaxAsync(ct) ?? -1;

        var content = new EventContent
        {
            Id = Guid.NewGuid(),
            EventId = id,
            Title = request.Title,
            TitleEn = request.TitleEn,
            Body = ContentSanitizer.SanitizeHtml(request.Body) ?? "",
            BodyEn = ContentSanitizer.SanitizeHtml(request.BodyEn),
            ContentType = LarpArt.Domain.Enums.ContentType.Html,
            IsPublished = request.IsPublished,
            SortOrder = maxSort + 1,
            UpdatedAt = DateTime.UtcNow,
        };

        db.EventContents.Add(content);
        await db.SaveChangesAsync(ct);
        return Ok(new { content.Id, content.Title, content.TitleEn, content.Body, content.BodyEn, ContentType = content.ContentType.ToString(), content.IsPublished, content.SortOrder });
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPut("~/api/admin/events/{id:guid}/contents/{contentId:guid}")]
    public async Task<IActionResult> UpdateContent(Guid id, Guid contentId, [FromBody] ContentRequest request, CancellationToken ct)
    {
        var content = await db.EventContents.FirstOrDefaultAsync(c => c.Id == contentId && c.EventId == id, ct);
        if (content == null) return NotFound();

        content.Title = request.Title;
        content.TitleEn = request.TitleEn;
        content.Body = ContentSanitizer.SanitizeHtml(request.Body) ?? "";
        content.BodyEn = ContentSanitizer.SanitizeHtml(request.BodyEn);
        content.IsPublished = request.IsPublished;
        content.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpDelete("~/api/admin/events/{id:guid}/contents/{contentId:guid}")]
    public async Task<IActionResult> DeleteContent(Guid id, Guid contentId, CancellationToken ct)
    {
        var content = await db.EventContents.FirstOrDefaultAsync(c => c.Id == contentId && c.EventId == id, ct);
        if (content == null) return NotFound();

        db.EventContents.Remove(content);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPatch("~/api/admin/events/{id:guid}/contents/reorder")]
    public async Task<IActionResult> ReorderContents(Guid id, [FromBody] List<Guid> orderedIds, CancellationToken ct)
    {
        var contents = await db.EventContents.Where(c => c.EventId == id).ToListAsync(ct);
        for (var i = 0; i < orderedIds.Count; i++)
        {
            var c = contents.FirstOrDefault(x => x.Id == orderedIds[i]);
            if (c != null) c.SortOrder = i;
        }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPut("~/api/admin/events/{id:guid}")]
    public async Task<IActionResult> UpdateDetail(Guid id, [FromBody] UpdateEventDetailRequest request, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

        if (ev == null) return NotFound();

        if (FirstNegativeValue(request) is string negative)
            return BadRequest(new { error = L.T("events.negativeValues", ("where", negative)) });
        if (DiscountCodeProblem(request) is string codeProblem)
            return BadRequest(new { error = codeProblem });
        if (AddonCancellationProblem(request) is string addonProblem)
            return BadRequest(new { error = addonProblem });

        var slug = GenerateSlug(request.Slug);
        if (string.IsNullOrWhiteSpace(slug))
            return BadRequest(new { error = L.T("events.slugEmpty") });
        if (slug != ev.Slug && await db.Events.AnyAsync(e => e.Slug == slug && e.Id != id, ct))
            return Conflict(new { error = L.T("events.slugTaken") });
        ev.Slug = slug;

        ev.Title = request.Title;
        ev.TitleEn = request.TitleEn;
        ev.Subtitle = request.Subtitle;
        ev.SubtitleEn = request.SubtitleEn;
        ev.Description = request.Description;
        ev.DescriptionEn = request.DescriptionEn;
        ev.StartDate = DateTime.SpecifyKind(request.StartDate, DateTimeKind.Utc);
        ev.EndDate = DateTime.SpecifyKind(request.EndDate, DateTimeKind.Utc);
        ev.HasTime = request.HasTime;
        ev.IsPublished = request.IsPublished;
        if (ev.LocationId != request.LocationId) ev.LocationNewsHiddenAt = null;
        ev.LocationId = request.LocationId;
        ev.LocationNotes = request.LocationNotes;
        ev.LocationNotesEn = request.LocationNotesEn;
        ev.ShowFreeSlots = request.ShowFreeSlots;
        ev.HideCapacity = request.HideCapacity;
        var lateFeeTrigger = request.LateFeeTrigger ?? LateFees.AfterDue;
        if (!LateFees.IsValidTrigger(lateFeeTrigger))
            return BadRequest(new { error = L.T("events.lateFee.unknownTrigger") });
        if (request.LateFeeEnabled && lateFeeTrigger == LateFees.AfterDeadline
            && (request.PaymentDeadlineMode ?? PaymentDeadlineModes.Days) == PaymentDeadlineModes.Days)
            return BadRequest(new { error = L.T("events.lateFee.deadlineDateNeeded") });
        var paymentPolicy = request.PaymentPolicy ?? ev.PaymentPolicy;
        if (!PaymentPolicies.IsValid(paymentPolicy))
            return BadRequest(new { error = L.T("events.unknownPaymentPolicy") });
        var reminderMode = request.StageReminderMode ?? ev.StageReminderMode;
        if (!StageReminderModes.IsValid(reminderMode))
            return BadRequest(new { error = L.T("events.reminder.unknownMode") });
        if (request.StageReminderDays is < 1 or > 60)
            return BadRequest(new { error = L.T("events.reminder.daysRange") });
        // Preisstaffel ohne Stufen (gerade umgeschaltet) wirkt wie bisher; der Editor weist darauf hin
        ev.PaymentPolicy = paymentPolicy;
        ev.StageReminderMode = reminderMode;
        if (request.StageReminderDays is { } reminderDays) ev.StageReminderDays = reminderDays;
        ev.LateFeeEnabled = request.LateFeeEnabled;
        ev.LateFeeTrigger = lateFeeTrigger;
        ev.LateFeePerCategory = request.LateFeePerCategory;
        ev.LateFeeAmount = PositiveMoney(request.LateFeeAmount);
        var deadlineMode = request.PaymentDeadlineMode ?? PaymentDeadlineModes.Days;
        if (!PaymentDeadlineModes.IsValid(deadlineMode))
            return BadRequest(new { error = L.T("events.paymentDue.unknownMode") });
        if (deadlineMode != PaymentDeadlineModes.Days && request.PaymentDeadlineDate == null)
            return BadRequest(new { error = L.T("events.paymentDue.dateNeeded") });
        if (request.PaymentDeadlineDays is < 0)
            return BadRequest(new { error = L.T("events.paymentDue.negativeDays") });
        ev.PaymentDeadlineMode = deadlineMode;
        ev.PaymentDeadlineDays = request.PaymentDeadlineDays;
        ev.PaymentDeadlineAlwaysShowDate = request.PaymentDeadlineAlwaysShowDate;
        ev.PaymentDeadlineDate = request.PaymentDeadlineDate.HasValue
            ? DateTime.SpecifyKind(request.PaymentDeadlineDate.Value.Date, DateTimeKind.Utc) : null;
        ev.MinAge = request.MinAge;
        ev.HeroImageUrl = NormalizeHeroImageUrl(request.HeroImageUrl);
        // Eigene Storno-Staffel (null = die der Instanz aus den Zahlungsdaten)
        if (string.IsNullOrWhiteSpace(request.CancellationPolicyJson)) ev.CancellationPolicyJson = null;
        else if (CancellationPolicy.Parse(request.CancellationPolicyJson) is not { } policy)
            return BadRequest(new { error = L.T("events.cancellationPolicyInvalid") });
        else if (policy.Validate() is { } policyError) return BadRequest(new { error = policyError });
        else ev.CancellationPolicyJson = policy.ToJson();
        ev.HeroImageOffsetY = Math.Clamp(request.HeroImageOffsetY ?? 0, -300, 300);
        ev.TargetAudience = request.TargetAudience;
        ev.TargetAudienceEn = request.TargetAudienceEn;
        ev.Accommodation = request.Accommodation;
        ev.AccommodationEn = request.AccommodationEn;
        ev.Catering = request.Catering;
        ev.CateringEn = request.CateringEn;
        ev.Tavern = request.Tavern;
        ev.TavernEn = request.TavernEn;
        ev.Note = request.Note;
        ev.NoteEn = request.NoteEn;
        ev.RegistrationInfo = request.RegistrationInfo;
        ev.RegistrationInfoEn = request.RegistrationInfoEn;
        ev.AgbUrl = request.AgbUrl;
        ev.AgbFileName = request.AgbFileName;
        ev.CharacterTypesJson = request.CharacterTypesJson;
        ev.VatPercent = request.VatPercent;
        ev.IsSecret = request.IsSecret;
        ev.IsInvitationOnly = request.IsInvitationOnly;
        // Ältere Clients schicken den Schalter nicht, dann bleibt er, wie er ist
        if (request.IsApplicationEvent is { } applicationEvent) ev.IsApplicationEvent = applicationEvent;
        // Partner-Kalender: ältere Clients schicken die Haken nicht, dann bleiben sie
        if (request.InPartnerCalendars is { } inPartner) ev.InPartnerCalendars = inPartner;
        if (request.PartnerCalendarCharta is { } partnerCharta) ev.PartnerCalendarCharta = partnerCharta;
        // Ältere Clients schicken den Schalter nicht, dann bleiben Freischaltung und Frist wie bisher
        if (request.CharacterEditEnabled is { } characterEdit)
        {
            ev.CharacterEditEnabled = characterEdit;
            ev.CharacterEditUntil = request.CharacterEditUntil;
        }
        ev.PageSectionsJson = request.PageSectionsJson;
        ev.FormSectionsJson = request.FormSectionsJson;
        ev.RequiredFormFieldsJson = request.RequiredFormFieldsJson;
        ev.HasDeposit = request.HasDeposit;
        ev.UniformDepositAmount = request.UniformDepositAmount;
        ev.CheckInCanCreateTickets = request.CheckInCanCreateTickets;
        ev.CheckInCanEditTickets = request.CheckInCanEditTickets;
        if (request.CheckInMapWeb.HasValue) ev.CheckInMapWeb = request.CheckInMapWeb.Value;
        if (request.CheckInMapApp.HasValue) ev.CheckInMapApp = request.CheckInMapApp.Value;
        // Ältere Clients schicken das Feld nicht — dann bleibt die bisherige Einstellung
        if (request.TicketCodeFormat != null)
        {
            if (!TicketCode.Formats.Contains(request.TicketCodeFormat))
                return BadRequest(new { error = L.T("events.unknownTicketCodeFormat") });
            ev.TicketCodeFormat = request.TicketCodeFormat;
        }
        if (request.TicketCodeInEmail.HasValue) ev.TicketCodeInEmail = request.TicketCodeInEmail.Value;
        if (request.MaxApplicationsPerRegistration is { } maxApps)
        {
            if (maxApps < 1 || maxApps > CharacterApplication.MaxApplicationsLimit)
                return BadRequest(new { error = L.T("events.applicationsLimit", ("max", CharacterApplication.MaxApplicationsLimit)) });
            ev.MaxApplicationsPerRegistration = maxApps;
        }
        // Zielkonten ändert nur, wer das Recht "Zahlungsempfänger" hat. Sonst bleiben sie stehen, auch wenn die Anfrage andere nennt,
        // ebenso die Schalter, die bestimmen, ob das Konto der Veranstaltung bzw. der Ticketart oder das Standardkonto gilt.
        var canSetAccounts = permissions.IsAdmin(User) || await permissions.HasModuleAsync(User, ModulePermission.PaymentRecipients, ct);
        ev.ModuleConfigJson = canSetAccounts ? request.ModuleConfigJson : KeepAccountSwitches(ev.ModuleConfigJson, request.ModuleConfigJson);
        if (canSetAccounts) ev.PaymentRecipientId = request.PaymentRecipientId;
        // Zahlungsarten — ältere Clients schicken sie nicht, dann bleibt die bisherige Einstellung
        if (request.AllowBankTransfer.HasValue || request.AllowPayPal.HasValue)
        {
            var bank = request.AllowBankTransfer ?? ev.AllowBankTransfer;
            var payPal = request.AllowPayPal ?? ev.AllowPayPal;
            if (!bank && !payPal)
                return BadRequest(new { error = L.T("events.paymentMethod.oneNeeded") });
            ev.AllowBankTransfer = bank;
            ev.AllowPayPal = payPal;
            if (canSetAccounts) ev.PayPalRecipientId = request.PayPalRecipientId;
        }
        // Online-Zahlung (Stripe) kommt zu Überweisung/PayPal dazu und ersetzt sie nicht: Zahlungsaufforderungen nennen weiter diese beiden
        if (request.AllowStripe.HasValue) ev.AllowStripe = request.AllowStripe.Value;
        // "Nur PayPal" und "kein PayPal" zugleich ließe die Ticketart ohne Zahlungsart (der Editor lässt das nicht zu).
        // Bietet die Veranstaltung nur eine Zahlungsart an, wirken die Schalter ohnehin nicht (PaymentRecipientService).
        if (request.ParticipantCategories.FirstOrDefault(c => c.NoBankTransfer && c.NoPayPal) is { } noMethod)
            return BadRequest(new { error = L.T("events.paymentMethod.noneLeftForCategory", ("category", noMethod.Name)) });

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var existingCats = ev.ParticipantCategories.ToList();
        var keepCatIds = request.ParticipantCategories.Where(c => c.Id.HasValue).Select(c => c.Id!.Value).ToHashSet();
        db.EventParticipantCategories.RemoveRange(existingCats.Where(c => !keepCatIds.Contains(c.Id)));
        // IDs in Reihenfolge der Anfrage zurückgeben: Die Bearbeitungsseite speichert automatisch und muss neue Zeilen beim nächsten Mal wiedererkennen
        var categoryIds = new List<Guid>();
        var bookingIds = new List<Guid>();
        for (var i = 0; i < request.ParticipantCategories.Count; i++)
        {
            var r = request.ParticipantCategories[i];
            var existing = r.Id.HasValue ? existingCats.FirstOrDefault(c => c.Id == r.Id.Value) : null;
            categoryIds.Add(existing?.Id ?? Guid.NewGuid());
            if (existing != null) { existing.LateFeeAmount = PositiveMoney(r.LateFeeAmount); existing.Name = r.Name; existing.Count = r.Count; existing.Price = r.Price; existing.SortOrder = i; existing.HasOnSitePaymentSurcharge = r.HasOnSitePaymentSurcharge; existing.OnSitePaymentSurchargeAmount = r.OnSitePaymentSurchargeAmount; existing.DepositAmount = r.DepositAmount; existing.InfoPrompt = r.InfoPrompt; if (canSetAccounts) { existing.PaymentRecipientId = r.PaymentRecipientId; existing.PayPalRecipientId = r.PayPalRecipientId; } existing.NoBankTransfer = r.NoBankTransfer; existing.NoPayPal = r.NoPayPal; }
            else db.EventParticipantCategories.Add(new EventParticipantCategory { LateFeeAmount = PositiveMoney(r.LateFeeAmount), Id = categoryIds[i], EventId = id, Name = r.Name, Count = r.Count, Price = r.Price, SortOrder = i, HasOnSitePaymentSurcharge = r.HasOnSitePaymentSurcharge, OnSitePaymentSurchargeAmount = r.OnSitePaymentSurchargeAmount, DepositAmount = r.DepositAmount, InfoPrompt = r.InfoPrompt, PaymentRecipientId = canSetAccounts ? r.PaymentRecipientId : null, PayPalRecipientId = canSetAccounts ? r.PayPalRecipientId : null, NoBankTransfer = r.NoBankTransfer, NoPayPal = r.NoPayPal });
        }

        var existingBookings = ev.AdditionalBookings.ToList();
        var keepBookingIds = request.AdditionalBookings.Where(b => b.Id.HasValue).Select(b => b.Id!.Value).ToHashSet();
        db.EventAdditionalBookings.RemoveRange(existingBookings.Where(b => !keepBookingIds.Contains(b.Id)));
        for (var i = 0; i < request.AdditionalBookings.Count; i++)
        {
            var r = request.AdditionalBookings[i];
            var existing = r.Id.HasValue ? existingBookings.FirstOrDefault(b => b.Id == r.Id.Value) : null;
            bookingIds.Add(existing?.Id ?? Guid.NewGuid());
            // Storno-Art: ohne Angabe bleibt die bisherige (neue: wie Ticket); Freitext nur getrimmt, leer = keiner
            var mode = r.CancellationMode == null ? existing?.CancellationMode ?? AddonCancellationModes.AsTicket : AddonCancellationModes.Normalize(r.CancellationMode);
            var terms = r.CancellationMode == null ? existing?.CancellationTerms : string.IsNullOrWhiteSpace(r.CancellationTerms) ? null : r.CancellationTerms.Trim();
            if (existing != null) { existing.Name = r.Name; existing.Price = r.Price; existing.Description = r.Description; existing.SortOrder = i; existing.TotalCapacity = r.TotalCapacity; existing.IsAvailableForSelfService = r.IsAvailableForSelfService; existing.CancellationMode = mode; existing.CancellationTerms = terms; }
            else db.EventAdditionalBookings.Add(new EventAdditionalBooking { Id = bookingIds[i], EventId = id, Name = r.Name, Price = r.Price, Description = r.Description, SortOrder = i, TotalCapacity = r.TotalCapacity, IsAvailableForSelfService = r.IsAvailableForSelfService, CancellationMode = mode, CancellationTerms = terms });
        }

        // Preisstufen (null = unverändert). Preise je Ticketart in der Reihenfolge der Ticketarten dieser Anfrage (wie bei den
        // Rabattoptionen), leer = normaler Preis. Bestehende Stufen behalten ihre Id (Erinnerungsprotokoll).
        if (request.PriceStages != null)
        {
            var stages = request.PriceStages.Select(s =>
            {
                var prices = new Dictionary<Guid, decimal>();
                for (var j = 0; j < Math.Min(s.Prices?.Count ?? 0, categoryIds.Count); j++)
                    if (s.Prices![j] is { } price) prices[categoryIds[j]] = Math.Round(price, 2);
                return new PriceStage
                {
                    Id = s.Id ?? Guid.NewGuid(),
                    EndsOn = DateOnly.FromDateTime(s.EndsOn),
                    Label = string.IsNullOrWhiteSpace(s.Label) ? null : s.Label.Trim(),
                    Prices = prices,
                };
            }).OrderBy(s => s.EndsOn).ToList();
            if (PriceStages.Validate(stages, DateOnly.FromDateTime(ev.StartDate)) is { } stageError)
                return BadRequest(new { error = stageError });
            ev.PriceStagesJson = PriceStages.ToJson(stages);
        }

        // Rabattoptionen (null = unverändert). Beträge je Ticketart kommen in der Reihenfolge der Ticketarten dieser Anfrage,
        // damit auch gerade neu angelegte Ticketarten ihren Betrag bekommen.
        var discountOptionIds = new List<Guid>();
        if (request.DiscountOptions != null)
        {
            var existingOptions = await db.EventDiscountOptions.Where(o => o.EventId == id).ToListAsync(ct);
            var keepOptionIds = request.DiscountOptions.Where(o => o.Id.HasValue).Select(o => o.Id!.Value).ToHashSet();
            db.EventDiscountOptions.RemoveRange(existingOptions.Where(o => !keepOptionIds.Contains(o.Id)));
            for (var i = 0; i < request.DiscountOptions.Count; i++)
            {
                var r = request.DiscountOptions[i];
                var option = r.Id.HasValue ? existingOptions.FirstOrDefault(o => o.Id == r.Id.Value) : null;
                if (option == null)
                {
                    option = new EventDiscountOption { Id = Guid.NewGuid(), EventId = id };
                    db.EventDiscountOptions.Add(option);
                }
                discountOptionIds.Add(option.Id);
                var amounts = new Dictionary<Guid, decimal>();
                for (var j = 0; j < Math.Min(r.CategoryAmounts?.Count ?? 0, categoryIds.Count); j++)
                    if (PositiveMoney(r.CategoryAmounts![j]) is decimal a) amounts[categoryIds[j]] = a;
                var roles = r.AllowedRoles?.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList() ?? [];
                var label = (r.Label ?? "").Trim();
                option.Label = label.Length > 200 ? label[..200] : label;
                option.Amount = PositiveMoney(r.Amount);
                option.PerCategory = r.PerCategory;
                option.CategoryAmountsJson = amounts.Count == 0 ? null : JsonSerializer.Serialize(amounts);
                option.RequiresReason = r.RequiresReason;
                option.RequiresLogin = r.RequiresLogin;
                option.AllowedRolesJson = roles.Count == 0 ? null : JsonSerializer.Serialize(roles);
                // Einlöse-Grenzen gelten nur mit Code
                option.Code = DiscountRules.NormalizeCode(r.Code);
                option.MaxRedemptions = option.Code == null ? null : r.MaxRedemptions;
                option.CodeValidUntil = option.Code == null || r.CodeValidUntil is not { } until ? null : DateTime.SpecifyKind(until.Date, DateTimeKind.Utc);
                option.SortOrder = i;
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        WakePartnerCalendars();
        return Ok(new { categoryIds, bookingIds, discountOptionIds });
    }

    // ── Einladungen ──────────────────────────────────────────────────────────

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpGet("~/api/admin/events/{id:guid}/invitations")]
    public async Task<IActionResult> GetInvitations(Guid id, CancellationToken ct)
    {
        if (!await db.Events.AnyAsync(e => e.Id == id, ct)) return NotFound();
        var list = await db.EventInvitations
            .Where(i => i.EventId == id)
            .OrderBy(i => i.InvitedAt)
            .Select(i => new { i.Id, i.Email, i.InvitedAt, i.InvitationSent, i.SentAt })
            .ToListAsync(ct);
        return Ok(list);
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPost("~/api/admin/events/{id:guid}/invitations")]
    public async Task<IActionResult> AddInvitations(Guid id, [FromBody] AddInvitationsRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FindAsync([id], ct);
        if (ev == null) return NotFound();

        var existing = await db.EventInvitations
            .Where(i => i.EventId == id)
            .Select(i => i.Email)
            .ToListAsync(ct);

        var newEmails = request.Emails
            .Select(e => e.Trim().ToLowerInvariant())
            .Where(e => !string.IsNullOrWhiteSpace(e) && !existing.Contains(e))
            .Distinct()
            .ToList();

        foreach (var email in newEmails)
            db.EventInvitations.Add(new EventInvitation { Id = Guid.NewGuid(), EventId = id, Email = email });

        await db.SaveChangesAsync(ct);
        return Ok(new { added = newEmails.Count, skipped = request.Emails.Count - newEmails.Count });
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpDelete("~/api/admin/events/{id:guid}/invitations/{invitationId:guid}")]
    public async Task<IActionResult> DeleteInvitation(Guid id, Guid invitationId, CancellationToken ct)
    {
        var inv = await db.EventInvitations.FirstOrDefaultAsync(i => i.Id == invitationId && i.EventId == id, ct);
        if (inv == null) return NotFound();
        db.EventInvitations.Remove(inv);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPost("~/api/admin/events/{id:guid}/invitations/send")]
    public async Task<IActionResult> SendInvitations(Guid id, [FromBody] SendInvitationsRequest request, CancellationToken ct)
    {
        var ev = await db.Events.FindAsync([id], ct);
        if (ev == null) return NotFound();

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);

        var query = db.EventInvitations.Where(i => i.EventId == id);
        if (request.OnlyUnsent) query = query.Where(i => !i.InvitationSent);
        if (request.InvitationIds?.Count > 0) query = query.Where(i => request.InvitationIds.Contains(i.Id));

        var invitations = await query.ToListAsync(ct);
        int sent = 0, failed = 0;
        string? error = null;
        foreach (var inv in invitations)
        {
            // Bricht der Browser ab, endet der Versand nach der laufenden Mail; was raus ist, bleibt als versendet vermerkt
            if (ct.IsCancellationRequested) break;
            // Von den Eingeladenen ist nur die Adresse bekannt: Standardsprache der Instanz
            EmailContent emailContent;
            using (L.Use(Languages.Default))
                emailContent = emailTemplates.EventInvitationEmail(EventText.Title(ev), ev.Slug, siteUrl, request.CustomMessage);
            if (await emailOutbox.QueueAsync(inv.Email, emailContent.Subject, emailContent.HtmlBody, L.T("events.invitation.mailLabel"),
                sendImmediately: true, ct: CancellationToken.None, noResend: true) is { } failure)
            {
                failed++;
                error = failure.Message;
                if (failure.Kind == EmailFailure.Server) break;
                continue;
            }
            inv.InvitationSent = true;
            inv.SentAt = DateTime.UtcNow;
            sent++;
            await db.SaveChangesAsync(CancellationToken.None);
        }

        return Ok(new { sent, failed, error });
    }

    // ── Anmeldeformular-Felder ───────────────────────────────────────────────

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPost("~/api/admin/events/{id:guid}/fields")]
    public async Task<IActionResult> AddField(Guid id, [FromBody] FieldRequest request, CancellationToken ct)
    {
        if (!await db.Events.AnyAsync(e => e.Id == id, ct)) return NotFound();

        var maxSort = await db.RegistrationFields
            .Where(f => f.EventId == id)
            .Select(f => (int?)f.SortOrder)
            .MaxAsync(ct) ?? -1;

        var field = new RegistrationField
        {
            Id = Guid.NewGuid(),
            EventId = id,
            Label = request.Label,
            FieldType = request.FieldType,
            OptionsJson = request.OptionsJson,
            Placeholder = request.Placeholder,
            IsRequired = request.IsRequired,
            SortOrder = maxSort + 1,
        };

        db.RegistrationFields.Add(field);
        await db.SaveChangesAsync(ct);
        return Ok(new { field.Id, field.Label, field.FieldType, field.OptionsJson, field.Placeholder, field.IsRequired, field.SortOrder });
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPut("~/api/admin/events/{id:guid}/fields/{fieldId:guid}")]
    public async Task<IActionResult> UpdateField(Guid id, Guid fieldId, [FromBody] FieldRequest request, CancellationToken ct)
    {
        var field = await db.RegistrationFields.FirstOrDefaultAsync(f => f.Id == fieldId && f.EventId == id, ct);
        if (field == null) return NotFound();

        field.Label = request.Label;
        field.FieldType = request.FieldType;
        field.OptionsJson = request.OptionsJson;
        field.Placeholder = request.Placeholder;
        field.IsRequired = request.IsRequired;

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpDelete("~/api/admin/events/{id:guid}/fields/{fieldId:guid}")]
    public async Task<IActionResult> DeleteField(Guid id, Guid fieldId, CancellationToken ct)
    {
        var field = await db.RegistrationFields.FirstOrDefaultAsync(f => f.Id == fieldId && f.EventId == id, ct);
        if (field == null) return NotFound();
        db.RegistrationFields.Remove(field);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [EventAccess(EventRights.Edit, GlobalPolicy = "EditEvents", Route = EventRoute.Id)]
    [HttpPatch("~/api/admin/events/{id:guid}/fields/reorder")]
    public async Task<IActionResult> ReorderFields(Guid id, [FromBody] List<Guid> orderedIds, CancellationToken ct)
    {
        var fields = await db.RegistrationFields.Where(f => f.EventId == id).ToListAsync(ct);
        for (var i = 0; i < orderedIds.Count; i++)
        {
            var f = fields.FirstOrDefault(x => x.Id == orderedIds[i]);
            if (f != null) f.SortOrder = i;
        }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static string GenerateSlug(string title)
        => System.Text.RegularExpressions.Regex
            .Replace(title.ToLowerInvariant().Replace(" ", "-"), @"[^a-z0-9\-]", "")
            .Trim('-');

    private static string KeepAccountSwitches(string? current, string? requested)
    {
        var before = EventModules.Parse(current);
        var result = EventModules.Parse(requested);
        foreach (var key in new[] { EventModules.PaymentRecipients, EventModules.PerCategoryPaymentRecipients })
        {
            if (before.TryGetValue(key, out var on)) result[key] = on;
            else result.Remove(key);
        }
        return EventModules.Serialize(result);
    }

    private static decimal? PositiveMoney(decimal? value) => value is > 0 ? Math.Round(value.Value, 2) : null;

    // Titelbild: nur eigene Pfade (/uploads/...) oder http(s)-Links, sonst leer — auch unfertige Eingaben, die der
    // Editor beim automatischen Speichern schon schickt
    public static string? NormalizeHeroImageUrl(string? url)
    {
        var u = url?.Trim();
        if (u is not { Length: > 0 and <= 1000 }) return null;
        var ownPath = u.StartsWith('/') && !u.StartsWith("//") && !u.StartsWith("/\\");
        var web = u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        return ownPath || web ? u : null;
    }

    // Storno-Art der Zusatzbuchungen: bekannte Art, bei "besondere Stornokonditionen" ein Text (nicht zu lang)
    public static string? AddonCancellationProblem(UpdateEventDetailRequest r)
    {
        foreach (var b in r.AdditionalBookings)
        {
            var name = string.IsNullOrWhiteSpace(b.Name) ? L.T("events.addonCancellation.unnamed") : L.T("events.addonCancellation.named", ("name", b.Name.Trim()));
            if (b.CancellationMode != null && !AddonCancellationModes.IsValid(b.CancellationMode))
                return L.T("events.addonCancellation.unknownMode", ("name", name));
            if (b.CancellationMode == AddonCancellationModes.Special && string.IsNullOrWhiteSpace(b.CancellationTerms))
                return L.T("events.addonCancellation.termsNeeded", ("name", name));
            if (b.CancellationTerms?.Trim().Length > AddonCancellationModes.MaxTermsLength)
                return L.T("events.addonCancellation.termsTooLong", ("name", name), ("max", AddonCancellationModes.MaxTermsLength));
        }
        return null;
    }

    // Preise, Mengen, Zuschläge, Kautionen und Rabatte einer Veranstaltung dürfen nicht negativ sein (Rabatte sind eigene
    // Rabattoptionen, keine negativen Preise). Liefert die Stelle für die Fehlermeldung, sonst null.
    public static string? FirstNegativeValue(UpdateEventDetailRequest r)
    {
        if (r.MinAge < 0) return L.T("events.negative.minAge");
        if (r.VatPercent is < 0) return L.T("events.negative.vat");
        if (r.LateFeeAmount is < 0) return L.T("events.negative.lateFee");
        if (r.UniformDepositAmount is < 0) return L.T("events.negative.deposit");
        foreach (var c in r.ParticipantCategories)
        {
            var name = string.IsNullOrWhiteSpace(c.Name) ? L.T("events.negative.category") : L.T("events.negative.categoryNamed", ("name", c.Name));
            if (c.Price is < 0) return L.T("events.negative.price", ("name", name));
            if (c.Count is < 0) return L.T("events.negative.places", ("name", name));
            if (c.OnSitePaymentSurchargeAmount is < 0) return L.T("events.negative.cashSurcharge", ("name", name));
            if (c.DepositAmount is < 0) return L.T("events.negative.depositOf", ("name", name));
            if (c.LateFeeAmount is < 0) return L.T("events.negative.lateFeeOf", ("name", name));
        }
        foreach (var b in r.AdditionalBookings)
        {
            var name = string.IsNullOrWhiteSpace(b.Name) ? L.T("events.negative.addon") : L.T("events.negative.addonNamed", ("name", b.Name));
            if (b.Price is < 0) return L.T("events.negative.price", ("name", name));
            if (b.TotalCapacity is < 0) return L.T("events.negative.places", ("name", name));
        }
        foreach (var o in r.DiscountOptions ?? [])
        {
            if (o.Amount is < 0 || o.CategoryAmounts?.Any(a => a is < 0) == true)
                return L.T("events.negative.discount", ("label", string.IsNullOrWhiteSpace(o.Label) ? L.T("pricing.discount.defaultLabel") : o.Label));
            if (o.MaxRedemptions is < 0)
                return L.T("events.negative.discountRedemptions", ("label", string.IsNullOrWhiteSpace(o.Label) ? L.T("pricing.discount.defaultLabel") : o.Label));
        }
        return null;
    }

    // Rabattcodes: höchstens MaxCodeLength Zeichen und je Veranstaltung eindeutig (Groß-/Kleinschreibung egal).
    // Liefert die Fehlermeldung, sonst null.
    public static string? DiscountCodeProblem(UpdateEventDetailRequest r)
    {
        var seen = new HashSet<string>();
        foreach (var o in r.DiscountOptions ?? [])
        {
            if (DiscountRules.NormalizeCode(o.Code) is not string code) continue;
            if (code.Length > DiscountRules.MaxCodeLength)
                return L.T("pricing.discount.codeTooLong", ("label", string.IsNullOrWhiteSpace(o.Label) ? L.T("pricing.discount.defaultLabel") : o.Label), ("max", DiscountRules.MaxCodeLength));
            if (!seen.Add(code))
                return L.T("pricing.discount.codeDuplicate", ("code", code));
        }
        return null;
    }
}

public record CreateEventRequest(
    string Title,
    string? Description,
    DateTime StartDate,
    DateTime EndDate,
    bool HasTime,
    Guid? LocationId,
    // Rolle, die mit Zugriff bekommt; leer = nur ich, ohne Angabe die einzige mögliche (siehe GrantCreatorAsync)
    string? OwnerRole = null
);

public record UpdateEventRequest(
    string Title,
    string? Description,
    DateTime StartDate,
    DateTime EndDate,
    bool HasTime,
    bool IsPublished,
    Guid? LocationId
);

public record UpdateEventDetailRequest(
    string Title,
    string Slug,
    string? Subtitle,
    string? Description,
    DateTime StartDate,
    DateTime EndDate,
    bool HasTime,
    bool IsPublished,
    Guid? LocationId,
    string? LocationNotes,
    bool ShowFreeSlots,
    bool HideCapacity,
    string? PaymentDeadlineMode,
    int? PaymentDeadlineDays,
    DateTime? PaymentDeadlineDate,
    bool PaymentDeadlineAlwaysShowDate,
    bool LateFeeEnabled,
    string? LateFeeTrigger,
    bool LateFeePerCategory,
    decimal? LateFeeAmount,
    int MinAge,
    string? TargetAudience,
    string? Accommodation,
    string? Catering,
    string? Tavern,
    string? Note,
    string? RegistrationInfo,
    string? AgbUrl,
    string? AgbFileName,
    string? CharacterTypesJson,
    decimal? VatPercent,
    bool IsSecret,
    bool IsInvitationOnly,
    string? PageSectionsJson,
    string? FormSectionsJson,
    string? RequiredFormFieldsJson,
    bool HasDeposit,
    decimal? UniformDepositAmount,
    bool CheckInCanCreateTickets,
    bool CheckInCanEditTickets,
    List<ParticipantCategoryRequest> ParticipantCategories,
    List<AdditionalBookingRequest> AdditionalBookings,
    string? TitleEn = null,
    string? SubtitleEn = null,
    string? DescriptionEn = null,
    string? LocationNotesEn = null,
    string? TargetAudienceEn = null,
    string? AccommodationEn = null,
    string? CateringEn = null,
    string? TavernEn = null,
    string? NoteEn = null,
    string? RegistrationInfoEn = null,
    string? ModuleConfigJson = null,
    Guid? PaymentRecipientId = null,
    string? TicketCodeFormat = null,
    bool? TicketCodeInEmail = null,
    List<DiscountOptionRequest>? DiscountOptions = null,
    int? MaxApplicationsPerRegistration = null,
    bool? AllowBankTransfer = null,
    bool? AllowPayPal = null,
    Guid? PayPalRecipientId = null,
    string? HeroImageUrl = null,
    int? HeroImageOffsetY = null,
    string? CancellationPolicyJson = null,
    string? PaymentPolicy = null,
    List<PriceStageRequest>? PriceStages = null,
    string? StageReminderMode = null,
    int? StageReminderDays = null,
    bool? CharacterEditEnabled = null,
    DateOnly? CharacterEditUntil = null,
    bool? IsApplicationEvent = null,
    bool? CheckInMapWeb = null,
    bool? CheckInMapApp = null,
    bool? InPartnerCalendars = null,
    bool? PartnerCalendarCharta = null,
    bool? AllowStripe = null
);

// Preisstufe aus dem Editor: Prices je Ticketart in der Reihenfolge von ParticipantCategories derselben Anfrage (null = normaler Preis)
public record PriceStageRequest(Guid? Id, DateTime EndsOn, string? Label, List<decimal?>? Prices);

// CategoryAmounts: Beträge je Ticketart in der Reihenfolge von ParticipantCategories derselben Anfrage
// Code optional (leer = Option für alle sichtbar); MaxRedemptions und CodeValidUntil wirken nur mit Code
public record DiscountOptionRequest(Guid? Id, string? Label, decimal? Amount, bool PerCategory, List<decimal?>? CategoryAmounts,
    bool RequiresReason, bool RequiresLogin, List<string>? AllowedRoles,
    string? Code = null, int? MaxRedemptions = null, DateTime? CodeValidUntil = null);

public record DiscountCodeCheckRequest(string? Code);

public record ParticipantCategoryRequest(Guid? Id, string Name, int? Count, decimal? Price, bool HasOnSitePaymentSurcharge = false, decimal? OnSitePaymentSurchargeAmount = null, decimal? DepositAmount = null, string? InfoPrompt = null, Guid? PaymentRecipientId = null, decimal? LateFeeAmount = null, Guid? PayPalRecipientId = null, bool NoBankTransfer = false, bool NoPayPal = false);
public record AdditionalBookingRequest(Guid? Id, string Name, decimal? Price, string? Description, int? TotalCapacity = null, bool IsAvailableForSelfService = false,
    string? CancellationMode = null, string? CancellationTerms = null);
public record ContentRequest(string Title, string? Body, bool IsPublished = true, string? TitleEn = null, string? BodyEn = null);
public record AddInvitationsRequest(List<string> Emails);
public record SendInvitationsRequest(bool OnlyUnsent = true, string? CustomMessage = null, List<Guid>? InvitationIds = null);
public record FieldRequest(string Label, string FieldType, string? OptionsJson, string? Placeholder, bool IsRequired);
