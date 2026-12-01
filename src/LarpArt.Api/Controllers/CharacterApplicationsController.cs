using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Web;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/character-applications")]
public class CharacterApplicationsController(
    AppDbContext db,
    IConfiguration config,
    IEmailOutboxService emailOutbox,
    IEmailTemplateService emailTemplates,
    IFileStorageService fileStorage,
    IEmailConfigService emailConfig,
    IPermissionService permissionService) : ControllerBase
{
    // Bilder einer Bewerbung: Anzahl nach SiteSettings.MaxApplicationImages, höchstens 15 MB je Bild (die Seite verkleinert
    // Handyfotos vorher auf 1920 px), je Absenden zusammen höchstens 50 MB (wie client_max_body_size im nginx). Probleme werden je Bild gemeldet ({ code, image, error }),
    // damit die Seite sagen kann, welches Bild zu groß, im falschen Format oder nicht lesbar ist — vorher wurde ein
    // nicht unterstütztes Format still verworfen und alles andere endete in einem allgemeinen Fehler.
    private const long MaxImageBytes = 15 * 1024 * 1024;
    private static readonly HashSet<string> ImageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

    // Felder der früheren Seite mit drei festen Bildern. Eine noch offene alte Seite darf nicht ohne ihre Bilder speichern.
    private static readonly System.Text.RegularExpressions.Regex OldImageField =
        new("^(remove|reuse)?image[123]$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private bool IsOutdatedForm() => HttpContext?.Request is { HasFormContentType: true } request
        && (request.Form.Keys.Any(OldImageField.IsMatch) || request.Form.Files.Any(f => OldImageField.IsMatch(f.Name)));

    private static IActionResult ImageProblem(string code, int image, string error) =>
        new BadRequestObjectResult(new { code, image, error });

    [HttpPost]
    [RequestSizeLimit(50_000_000)]
    [EnableRateLimiting("application")]
    public async Task<IActionResult> Submit([FromForm] CharacterApplicationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Description))
            return BadRequest("E-Mail und Beschreibung sind Pflichtfelder.");
        if (IsOutdatedForm())
            return Conflict(new { code = "pageOutdated", error = "Diese Seite ist veraltet, es wurde nichts gespeichert. Bitte kopiere deinen Text, lade die Seite neu und wähle die Bilder noch einmal aus." });

        // Nur zu einer Buchung, geprüft, bevor Bilder gespeichert werden. Die Meldung lässt offen, ob E-Mail oder Code nicht passt.
        var reg = await FindRegistrationAsync(request.Email, request.Code, ct);
        if (reg == null)
            return NotFound(new { code = "bookingNotFound", error = "Buchung nicht gefunden. Bitte öffne die Bewerbung über den Link aus deiner Bestätigungsmail." });
        if (TicketPortalController.Inactive(reg) is { } inactive) return inactive;

        // Eine Anmeldung kann mehrere Bewerbungen haben („wenn nicht das, dann das“). Mit ApplicationId wird eine eigene
        // Bewerbung in Prüfung geändert, ohne kommt eine neue dazu, solange weniger als Event.MaxApplicationsPerRegistration
        // in Prüfung sind. Angenommen können mehrere sein. Ist eine zugelassen, lässt sich keine mehr ändern oder neu einreichen.
        var own = await db.CharacterApplications.Where(a => a.RegistrationId == reg.Id).ToListAsync(ct);
        if (own.Any(a => a.IsAdmitted))
            return Conflict(new { code = "applicationAdmitted", error = "Eine deiner Bewerbungen ist zugelassen, weitere Änderungen sind nicht möglich." });

        CharacterApplication? latest = null;
        if (request.ApplicationId is { } applicationId)
        {
            latest = own.FirstOrDefault(a => a.Id == applicationId);
            if (latest == null) return NotFound(new { code = "applicationNotFound", error = "Diese Bewerbung wurde nicht gefunden." });
            if (latest.Status != "Pending")
                return Conflict(new { code = "applicationDecided", error = "Über diese Bewerbung wurde schon entschieden, sie lässt sich nicht mehr ändern." });
        }
        else
        {
            var max = await db.Events.Where(e => e.Id == reg.EventId).Select(e => e.MaxApplicationsPerRegistration).FirstOrDefaultAsync(ct);
            if (own.Count(a => a.Status == "Pending") >= max)
                return Conflict(new { code = "applicationLimit", max, error = $"Du hast schon {max} Bewerbungen in Prüfung, mehr sind nicht möglich." });
        }
        var title = request.Title?.Trim() is { Length: > 0 } trimmed
            ? trimmed[..Math.Min(trimmed.Length, CharacterApplication.MaxTitleLength)] : null;

        // Vorhandene Bilder: beim Ändern alle außer den entfernten, sonst die ausgewählten einer anderen eigenen Bewerbung
        // (Vorlage, z. B. eine abgelehnte, gewählt wird im Formular). Andere Adressen aus der Anfrage zählen nie.
        var template = latest != null ? null
            : request.ReuseFromId is { } fromId ? own.FirstOrDefault(a => a.Id == fromId)
            : own.Where(a => a.Status == "Rejected").OrderByDescending(a => a.CreatedAt).FirstOrDefault();
        List<string> kept = latest != null
            ? latest.ImageUrls.Where(u => !request.RemoveImages.Contains(u)).ToList()
            : template?.ImageUrls.Where(request.ReuseImages.Contains).ToList() ?? [];

        // Wurde die Anzahl verringert, darf man beim Ändern seine bisherigen behalten, aber keine neuen dazunehmen
        var files = request.Images.Where(f => f.Length > 0).ToList();
        var maxImages = await db.SiteSettings.Select(s => (int?)s.MaxApplicationImages).FirstOrDefaultAsync(ct) ?? SiteSettings.DefaultMaxApplicationImages;
        if (kept.Count + files.Count > maxImages && (latest == null || files.Count > 0))
            return Conflict(new { code = "imageLimit", max = maxImages, error = $"Eine Bewerbung darf höchstens {maxImages} Bilder haben." });

        // Die Nummer in den Meldungen zählt nur die neuen Bilder
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            if (!ImageExtensions.Contains(Path.GetExtension(file.FileName).ToLowerInvariant()))
                return ImageProblem("imageUnsupported", i + 1,
                    $"Bild {i + 1}: Dieses Format wird nicht unterstützt. Erlaubt sind JPG, PNG, GIF und WebP.");
            if (file.Length > MaxImageBytes)
                return ImageProblem("imageTooLarge", i + 1,
                    $"Bild {i + 1} ist zu groß ({file.Length / 1024.0 / 1024.0:0.0} MB). Erlaubt sind höchstens 15 MB pro Bild.");
        }

        var saved = new List<string>();
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                try
                {
                    saved.Add(await fileStorage.SaveImageAsync(files[i].OpenReadStream(), files[i].FileName, "applications", ct));
                }
                catch (LarpArt.Infrastructure.Services.InvalidImageException ex)
                {
                    foreach (var url in saved) fileStorage.TryDelete(url);
                    if (ex.TooLarge) return ImageProblem("imageTooManyPixels", i + 1, $"Bild {i + 1}: {ex.UserMessage}");
                    return ImageProblem("imageUnreadable", i + 1,
                        $"Bild {i + 1} konnte nicht gelesen werden – die Datei ist beschädigt oder kein Bild.");
                }
            }
            List<string> images = [.. kept, .. saved];

            if (latest != null)
            {
                var previous = latest.ImageUrls;
                latest.ImageUrls = images;
                latest.Name = request.Name?.Trim() ?? latest.Name;
                latest.Title = title;
                latest.Category = request.Category?.Trim() ?? latest.Category;
                latest.CharacterType = request.CharacterType?.Trim() ?? latest.CharacterType;
                latest.Description = ContentSanitizer.SanitizeHtml(request.Description.Trim()) ?? string.Empty;
                await db.SaveChangesAsync(ct);
                // Ab hier gehören die neuen Bilder zur Bewerbung, ein Fehler beim Aufräumen darf sie nicht mehr löschen
                saved.Clear();
                await DeleteUnusedImagesAsync(previous.Except(images), ct);
                return Ok(new { latest.Id });
            }

            var app = new CharacterApplication
            {
                Id = Guid.NewGuid(),
                RegistrationId = reg.Id,
                Name = request.Name?.Trim() ?? string.Empty,
                Title = title,
                Email = request.Email.Trim().ToLowerInvariant(),
                Category = request.Category?.Trim() ?? string.Empty,
                CharacterType = request.CharacterType?.Trim() ?? string.Empty,
                Description = ContentSanitizer.SanitizeHtml(request.Description.Trim()) ?? string.Empty,
                ImageUrls = images,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow,
            };

            db.CharacterApplications.Add(app);
            await db.SaveChangesAsync(ct);

            return StatusCode(StatusCodes.Status201Created, new { app.Id });
        }
        catch
        {
            foreach (var url in saved) fileStorage.TryDelete(url);
            throw;
        }
    }

    // Eigene Bewerbung zurückziehen, solange sie noch geprüft wird (Zugang wie beim Einreichen über E-Mail und Code).
    // Sie wird gelöscht, ihre Bilder auch, außer eine andere Bewerbung hat sie übernommen. Geht auch bei stornierten und
    // übertragenen Buchungen, damit sich die eigenen Angaben löschen lassen.
    [HttpPost("{id:guid}/withdraw")]
    [EnableRateLimiting("application")]
    public async Task<IActionResult> Withdraw(Guid id, [FromBody] WithdrawApplicationRequest request, CancellationToken ct)
    {
        var reg = await FindRegistrationAsync(request.Email, request.Code, ct);
        if (reg == null) return NotFound(new { code = "bookingNotFound", error = "Buchung nicht gefunden." });
        var app = await db.CharacterApplications.FirstOrDefaultAsync(a => a.Id == id && a.RegistrationId == reg.Id, ct);
        if (app == null) return NotFound(new { code = "applicationNotFound", error = "Diese Bewerbung wurde nicht gefunden." });
        if (app.Status != "Pending")
            return Conflict(new { code = "applicationDecided", error = "Über diese Bewerbung wurde schon entschieden, sie lässt sich nicht mehr zurückziehen." });

        var images = app.ImageUrls;
        db.CharacterApplications.Remove(app);
        await db.SaveChangesAsync(ct);
        await DeleteUnusedImagesAsync(images, ct);
        return NoContent();
    }

    // Nicht löschen, was noch zu einer anderen Bewerbung gehört (als Vorlage übernommen)
    private async Task DeleteUnusedImagesAsync(IEnumerable<string> urls, CancellationToken ct)
    {
        foreach (var url in urls.Distinct().ToList())
            if (!await db.CharacterApplications.AnyAsync(a => a.ImageUrls.Contains(url), ct))
                fileStorage.TryDelete(url);
    }

    // Gelöschte Buchungen gelten wie in TicketPortalController als nicht vorhanden
    private Task<Registration?> FindRegistrationAsync(string? email, string? code, CancellationToken ct)
    {
        var mail = (email ?? "").Trim().ToLowerInvariant();
        var crypt = (code ?? "").Trim().ToUpper();
        return db.Registrations.FirstOrDefaultAsync(r => r.Email == mail && r.CryptCode == crypt && !r.IsDeleted, ct);
    }

    [HttpGet("{id}")]
    [EventAccess(EventRights.Tickets | EventRights.Applications, GlobalRoles = "Admin,Editor,Registrar,Observer,Ticketverwaltung", Route = EventRoute.Any)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var app = await db.CharacterApplications
            .Select(a => new
            {
                a.Id, a.Name, a.Title, a.Email, a.Category, a.CharacterType,
                a.Description, a.ImageUrls,
                a.Status, a.IsAdmitted, a.ReviewNote, a.CreatedAt, a.RegistrationId,
                OtherAdmitted = a.RegistrationId != null
                    && db.CharacterApplications.Any(o => o.RegistrationId == a.RegistrationId && o.Id != a.Id && o.IsAdmitted),
            })
            .FirstOrDefaultAsync(a => a.Id == id, ct);
        if (app == null) return NotFound();
        if (!await CanViewApplicationAsync(app.RegistrationId, ct)) return Forbid();
        return Ok(app);
    }

    [HttpGet]
    [EventAccess(EventRights.Tickets | EventRights.Applications, GlobalRoles = "Admin,Editor,Registrar,Observer,Ticketverwaltung", Route = EventRoute.Any)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var apps = await db.CharacterApplications
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new
            {
                a.Id, a.Name, a.Title, a.Email, a.Category, a.CharacterType,
                a.Description, a.ImageUrls,
                a.Status, a.IsAdmitted, a.ReviewNote, a.CreatedAt, a.RegistrationId,
            })
            .ToListAsync(ct);

        // Anders als bei RegistrationsController (pro Event/Slug gescoped) ist dieser
        // Endpunkt global über alle Events — der flache Rollen-Check allein würde einer z.B.
        // auf eine einzelne Ticket-Kategorie beschränkten Registrar-Rolle auch Bewerbungen
        // fremder Events/Kategorien zeigen. Filterung analog zu Review() über das granulare,
        // kategorie-basierte Permission-System.
        if (permissionService.IsAdmin(User)) return Ok(apps);

        var permissions = await permissionService.GetPermissionsAsync(User, ct);

        var registrationIds = apps.Where(a => a.RegistrationId.HasValue).Select(a => a.RegistrationId!.Value).ToList();
        var categoryIdByRegistrationId = await db.Registrations
            .Where(r => registrationIds.Contains(r.Id))
            .Select(r => new { r.Id, r.ParticipantCategoryId })
            .ToDictionaryAsync(r => r.Id, r => r.ParticipantCategoryId, ct);
        var viewableCategoryIds = new HashSet<Guid>();
        foreach (var categoryId in categoryIdByRegistrationId.Values.Distinct())
            if (await permissionService.HasTicketPermissionAsync(User, categoryId, TicketAction.ViewApplications, ct)) viewableCategoryIds.Add(categoryId);

        var visible = apps.Where(a => a.RegistrationId.HasValue
            ? categoryIdByRegistrationId.TryGetValue(a.RegistrationId.Value, out var catId) && viewableCategoryIds.Contains(catId)
            : permissions.CanManageAllApplications);

        return Ok(visible);
    }

    // Ältere Bewerbungen ohne RegistrationId (Code/E-Mail passte bei der Einreichung zu keiner
    // Buchung, heute abgelehnt) haben keinen Kategorie-Kontext, gegen den granular geprüft werden könnte —
    // sichtbar nur für Admin oder Rollen mit globalem CanManageAllApplications.
    private async Task<bool> CanViewApplicationAsync(Guid? registrationId, CancellationToken ct)
    {
        if (permissionService.IsAdmin(User)) return true;

        if (!registrationId.HasValue)
        {
            var permissions = await permissionService.GetPermissionsAsync(User, ct);
            return permissions.CanManageAllApplications;
        }

        var categoryId = await db.Registrations
            .Where(r => r.Id == registrationId.Value)
            .Select(r => (Guid?)r.ParticipantCategoryId)
            .FirstOrDefaultAsync(ct);
        if (categoryId == null) return false;

        return await permissionService.HasTicketPermissionAsync(User, categoryId.Value, TicketAction.ViewApplications, ct);
    }

    /// <summary>
    /// Über eine Bewerbung entscheiden. Angenommen werden können mehrere je Anmeldung, ihre Zulassung ist dann noch offen und der
    /// Charaktertyp der Anmeldung bleibt. Mit Admit wird sie gleich zugelassen (Plätze ohne Losung).
    /// </summary>
    [HttpPatch("{id}/status")]
    [Authorize]
    public async Task<IActionResult> Review(Guid id, [FromBody] ReviewRequest request, CancellationToken ct)
    {
        if (request.Decision is not ("Accepted" or "Rejected" or "Pending"))
            return BadRequest("Decision muss 'Accepted', 'Rejected' oder 'Pending' sein.");
        if (request.Admit && request.Decision != "Accepted")
            return BadRequest("Zulassen geht nur zusammen mit 'Accepted'.");

        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var (app, reg, denied) = await LoadForDecisionAsync(id, ct);
        if (app == null) return denied!;
        if (request.Admit && await AdmissionProblemAsync(app, reg, ct) is { } problem) return problem;

        var (previousStatus, wasAdmitted) = (app.Status, app.IsAdmitted);
        switch (request.Decision)
        {
            case "Accepted":
                app.Accept(request.Note);
                if (request.Admit) Admit(app, reg!);
                break;
            case "Rejected": app.Reject(request.Note); break;
            default:         app.ResetToPending(); break;
        }
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);

        if (app.Status != previousStatus && app.Status is "Accepted" or "Rejected")
            await QueueReviewEmailAsync(app, reg, app.Status, ct);
        else if (app.IsAdmitted && !wasAdmitted)
            await QueueReviewEmailAsync(app, reg, "Admitted", ct);

        return NoContent();
    }

    /// <summary>
    /// Zulassung einer angenommenen Bewerbung setzen oder zurücknehmen. Höchstens eine je Anmeldung ist zugelassen, ihr
    /// Charaktertyp gilt dann für die Anmeldung. Beim Zurücknehmen bleibt er stehen, und es geht keine E-Mail raus.
    /// </summary>
    [HttpPut("{id:guid}/admission")]
    [Authorize]
    public async Task<IActionResult> SetAdmission(Guid id, [FromBody] AdmissionRequest request, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var (app, reg, denied) = await LoadForDecisionAsync(id, ct);
        if (app == null) return denied!;
        if (app.IsAdmitted == request.Admitted) return NoContent();

        if (request.Admitted)
        {
            if (app.Status != "Accepted")
                return Conflict(new { code = "notAccepted", error = "Nur angenommene Bewerbungen lassen sich zulassen." });
            if (await AdmissionProblemAsync(app, reg, ct) is { } problem) return problem;
            Admit(app, reg!);
        }
        else
        {
            app.IsAdmitted = false;
        }
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);

        if (request.Admitted) await QueueReviewEmailAsync(app, reg, "Admitted", ct);
        return NoContent();
    }

    // Bewerbung und Anmeldung für eine Entscheidung, mit Rechteprüfung. In der Transaktion bleibt die Anmeldung gesperrt: Zwei
    // gleichzeitige Zulassungen oder ein Typwechsel der Person (TicketPortalController) warten aufeinander. Die Bewerbung wird
    // erst danach gelesen und ist deshalb aktuell. Ohne App steht der Grund in Denied.
    private async Task<(CharacterApplication? App, Registration? Reg, IActionResult? Denied)> LoadForDecisionAsync(Guid id, CancellationToken ct)
    {
        var registrationId = await db.CharacterApplications.Where(a => a.Id == id).Select(a => a.RegistrationId).FirstOrDefaultAsync(ct);
        var reg = registrationId is not { } regId ? null
            : !db.Database.IsRelational() ? await db.Registrations.FindAsync([regId], ct)
            : await db.Registrations.FromSqlInterpolated($"SELECT * FROM \"Registrations\" WHERE \"Id\" = {regId} FOR UPDATE").FirstOrDefaultAsync(ct);
        var app = await db.CharacterApplications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (app == null) return (null, null, NotFound());

        var allowed = reg != null
            ? await permissionService.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.ManageApplications, ct)
            : permissionService.IsAdmin(User);
        return allowed ? (app, reg, null) : (null, null, Forbid());
    }

    // Warum sich die Bewerbung nicht zulassen lässt (null = geht)
    private async Task<IActionResult?> AdmissionProblemAsync(CharacterApplication app, Registration? reg, CancellationToken ct)
    {
        if (reg == null) return Conflict(new { code = "noBooking", error = "Zu dieser Bewerbung gibt es keine Anmeldung." });
        if (reg.IsDeleted) return Conflict(new { code = "booking_inactive", error = "Diese Buchung ist gelöscht." });
        if (TicketPortalController.Inactive(reg) is { } inactive) return inactive;
        if (await db.CharacterApplications.AnyAsync(a => a.RegistrationId == reg.Id && a.Id != app.Id && a.IsAdmitted, ct))
            return Conflict(new { code = "otherAdmitted", error = "Für diese Anmeldung ist schon eine andere Bewerbung zugelassen. Nimm erst deren Zulassung zurück." });
        return null;
    }

    private void Admit(CharacterApplication app, Registration reg)
    {
        app.IsAdmitted = true;
        if (string.IsNullOrWhiteSpace(app.CharacterType)) return;
        var before = CharacterEditing.Snapshot.Of(reg);
        reg.CharacterType = app.CharacterType;
        CharacterEditing.Record(db, reg, before, CharacterEditing.Now(), User?.FindFirstValue(ClaimTypes.Email) ?? "Orga");
    }

    // decision: "Accepted", "Rejected" oder "Admitted" (Zulassung nach der Zusage)
    private async Task QueueReviewEmailAsync(CharacterApplication app, Registration? reg, string decision, CancellationToken ct)
    {
        var rule = await emailConfig.GetRuleAsync($"ApplicationDecision:{decision}", ct);
        if (!rule.Enabled) return;

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var portalUrl = reg == null ? null : $"{siteUrl}/meine-buchung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}";

        var content = decision == "Admitted"
            ? emailTemplates.ApplicationAdmitted(app.Name, app.Title, app.CharacterType, portalUrl)
            : emailTemplates.ApplicationReview(app.Name, app.CharacterType, decision == "Accepted", app.ReviewNote, portalUrl,
                // Ohne Anmeldung (sehr alte Bewerbungen) gibt es keine Zulassung
                admission: decision != "Accepted" || reg == null ? null : app.IsAdmitted);

        var decisionLabel = decision switch
        {
            "Admitted" => "Zugelassen",
            "Accepted" => app.IsAdmitted ? "Angenommen und zugelassen" : "Angenommen",
            _ => "Abgelehnt",
        };
        await emailOutbox.QueueAsync(
            to: app.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: $"Bewerbung: {decisionLabel} — {app.Name}",
            // Je Bewerbung eigene Art: Sonst würde die Mail zu einer anderen Bewerbung eine fehlgeschlagene ersetzen (EmailOutboxService)
            registrationId: app.RegistrationId, emailType: $"ApplicationDecision:{app.Id}",
            sendImmediately: rule.SendImmediately, ct: ct);
    }
}

public class CharacterApplicationRequest
{
    [FromForm] public string? Name { get; set; }
    [FromForm] public string Email { get; set; } = string.Empty;
    [FromForm] public string? Code { get; set; }
    [FromForm] public string? Category { get; set; }
    [FromForm] public string? CharacterType { get; set; }
    [FromForm] public string? Title { get; set; }
    [FromForm] public string Description { get; set; } = string.Empty;
    // Gesetzt: diese eigene Bewerbung (noch in Prüfung) ändern; leer: neue Bewerbung
    [FromForm] public Guid? ApplicationId { get; set; }
    // ReuseImages: Bilder aus dieser eigenen Bewerbung übernehmen; ReuseFromId leer = aus der zuletzt abgelehnten
    [FromForm] public Guid? ReuseFromId { get; set; }
    [FromForm] public List<string> ReuseImages { get; set; } = [];
    // Beim Ändern: diese vorhandenen Bilder entfernen, alle anderen bleiben
    [FromForm] public List<string> RemoveImages { get; set; } = [];
    // Neue Bilder, sie kommen hinter die vorhandenen
    public List<IFormFile> Images { get; set; } = [];
}

public record ReviewRequest(string Decision, string? Note, bool Admit = false);
public record AdmissionRequest(bool Admitted);
public record WithdrawApplicationRequest(string? Email, string? Code);
