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
    // Bilder einer Bewerbung: höchstens 15 MB je Bild (die Seite verkleinert Handyfotos vorher auf 1920 px), zusammen
    // höchstens 50 MB (wie client_max_body_size im nginx). Probleme werden je Bild gemeldet ({ code, image, error }),
    // damit die Seite sagen kann, welches Bild zu groß, im falschen Format oder nicht lesbar ist — vorher wurde ein
    // nicht unterstütztes Format still verworfen und alles andere endete in einem allgemeinen Fehler.
    private const long MaxImageBytes = 15 * 1024 * 1024;
    private static readonly HashSet<string> ImageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

    private static IActionResult ImageProblem(string code, int image, string error) =>
        new BadRequestObjectResult(new { code, image, error });

    [HttpPost]
    [RequestSizeLimit(50_000_000)]
    [EnableRateLimiting("application")]
    public async Task<IActionResult> Submit([FromForm] CharacterApplicationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Description))
            return BadRequest("E-Mail und Beschreibung sind Pflichtfelder.");

        var reg = await FindRegistrationAsync(request.Email, request.Code, ct);

        // Eine Anmeldung kann mehrere Bewerbungen haben („wenn nicht das, dann das“). Mit ApplicationId wird eine eigene
        // Bewerbung in Prüfung geändert, ohne kommt eine neue dazu, solange weniger als Event.MaxApplicationsPerRegistration
        // in Prüfung sind. Ist eine angenommen, lässt sich keine mehr ändern oder neu einreichen.
        var own = reg == null ? [] : await db.CharacterApplications.Where(a => a.RegistrationId == reg.Id).ToListAsync(ct);
        if (own.Any(a => a.Status == "Accepted"))
            return Conflict(new { code = "applicationAccepted", error = "Eine deiner Bewerbungen wurde angenommen, weitere Änderungen sind nicht möglich." });

        CharacterApplication? latest = null;
        if (request.ApplicationId is { } applicationId)
        {
            latest = own.FirstOrDefault(a => a.Id == applicationId);
            if (latest == null) return NotFound(new { code = "applicationNotFound", error = "Diese Bewerbung wurde nicht gefunden." });
            if (latest.Status != "Pending")
                return Conflict(new { code = "applicationDecided", error = "Über diese Bewerbung wurde schon entschieden, sie lässt sich nicht mehr ändern." });
        }
        else if (reg != null)
        {
            var max = await db.Events.Where(e => e.Id == reg.EventId).Select(e => e.MaxApplicationsPerRegistration).FirstOrDefaultAsync(ct);
            if (own.Count(a => a.Status == "Pending") >= max)
                return Conflict(new { code = "applicationLimit", max, error = $"Du hast schon {max} Bewerbungen in Prüfung, mehr sind nicht möglich." });
        }
        var title = request.Title?.Trim() is { Length: > 0 } trimmed
            ? trimmed[..Math.Min(trimmed.Length, CharacterApplication.MaxTitleLength)] : null;

        IFormFile?[] files = [request.Image1, request.Image2, request.Image3];
        for (var i = 0; i < files.Length; i++)
        {
            var file = files[i];
            if (file == null || file.Length == 0) continue;
            if (!ImageExtensions.Contains(Path.GetExtension(file.FileName).ToLowerInvariant()))
                return ImageProblem("imageUnsupported", i + 1,
                    $"Bild {i + 1}: Dieses Format wird nicht unterstützt. Erlaubt sind JPG, PNG, GIF und WebP.");
            if (file.Length > MaxImageBytes)
                return ImageProblem("imageTooLarge", i + 1,
                    $"Bild {i + 1} ist zu groß ({file.Length / 1024.0 / 1024.0:0.0} MB). Erlaubt sind höchstens 15 MB pro Bild.");
        }

        var saved = new string?[3];
        try
        {
            for (var i = 0; i < files.Length; i++)
            {
                var file = files[i];
                if (file == null || file.Length == 0) continue;
                try
                {
                    saved[i] = await fileStorage.SaveImageAsync(file.OpenReadStream(), file.FileName, "applications", ct);
                }
                catch (LarpArt.Infrastructure.Services.InvalidImageException)
                {
                    foreach (var url in saved) fileStorage.TryDelete(url);
                    return ImageProblem("imageUnreadable", i + 1,
                        $"Bild {i + 1} konnte nicht gelesen werden – die Datei ist beschädigt oder kein Bild.");
                }
            }
            // Übernommene Bilder einer anderen eigenen Bewerbung (Vorlage, z. B. eine abgelehnte), gewählt wird im Formular
            var template = request.ReuseFromId is { } fromId ? own.FirstOrDefault(a => a.Id == fromId)
                : own.Where(a => a.Status == "Rejected").OrderByDescending(a => a.CreatedAt).FirstOrDefault();
            var (image1, image2, image3) = (
                saved[0] ?? (request.ReuseImage1 ? template?.Image1Url : null),
                saved[1] ?? (request.ReuseImage2 ? template?.Image2Url : null),
                saved[2] ?? (request.ReuseImage3 ? template?.Image3Url : null));

            if (latest != null)
            {
                string?[] previous = [latest.Image1Url, latest.Image2Url, latest.Image3Url];
                bool[] removed = [request.RemoveImage1, request.RemoveImage2, request.RemoveImage3];
                string?[] next = [.. previous.Select((url, i) => saved[i] ?? (removed[i] ? null : url))];
                (latest.Image1Url, latest.Image2Url, latest.Image3Url) = (next[0], next[1], next[2]);
                latest.Name = request.Name?.Trim() ?? latest.Name;
                latest.Title = title;
                latest.Category = request.Category?.Trim() ?? latest.Category;
                latest.CharacterType = request.CharacterType?.Trim() ?? latest.CharacterType;
                latest.Description = ContentSanitizer.SanitizeHtml(request.Description.Trim()) ?? string.Empty;
                await db.SaveChangesAsync(ct);
                // Erst nach dem Speichern: Ersetzte oder entfernte Bilder werden nirgends mehr gebraucht
                // Außer sie gehören noch zu einer früheren Bewerbung, aus der sie übernommen wurden.
                foreach (var (url, i) in previous.Select((url, i) => (url, i)))
                    if (url != null && url != next[i] && !await db.CharacterApplications.AnyAsync(a => a.Image1Url == url || a.Image2Url == url || a.Image3Url == url, ct))
                        fileStorage.TryDelete(url);
                return Ok(new { latest.Id });
            }

            var app = new CharacterApplication
            {
                Id = Guid.NewGuid(),
                RegistrationId = reg?.Id,
                Name = request.Name?.Trim() ?? string.Empty,
                Title = title,
                Email = request.Email.Trim().ToLowerInvariant(),
                Category = request.Category?.Trim() ?? string.Empty,
                CharacterType = request.CharacterType?.Trim() ?? string.Empty,
                Description = ContentSanitizer.SanitizeHtml(request.Description.Trim()) ?? string.Empty,
                Image1Url = image1,
                Image2Url = image2,
                Image3Url = image3,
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
    // Sie wird gelöscht, ihre Bilder auch, außer eine andere Bewerbung hat sie übernommen.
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

        string?[] images = [app.Image1Url, app.Image2Url, app.Image3Url];
        db.CharacterApplications.Remove(app);
        await db.SaveChangesAsync(ct);
        foreach (var url in images.Distinct())
            if (url != null && !await db.CharacterApplications.AnyAsync(a => a.Image1Url == url || a.Image2Url == url || a.Image3Url == url, ct))
                fileStorage.TryDelete(url);
        return NoContent();
    }

    private Task<Registration?> FindRegistrationAsync(string? email, string? code, CancellationToken ct)
    {
        var mail = (email ?? "").Trim().ToLowerInvariant();
        var crypt = (code ?? "").Trim().ToUpper();
        return db.Registrations.FirstOrDefaultAsync(r => r.Email == mail && r.CryptCode == crypt, ct);
    }

    [HttpGet("{id}")]
    [EventAccess(EventRights.Tickets | EventRights.Applications, GlobalRoles = "Admin,Editor,Registrar,Observer,Ticketverwaltung", Route = EventRoute.Any)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var app = await db.CharacterApplications
            .Select(a => new
            {
                a.Id, a.Name, a.Title, a.Email, a.Category, a.CharacterType,
                a.Description, a.Image1Url, a.Image2Url, a.Image3Url,
                a.Status, a.ReviewNote, a.CreatedAt, a.RegistrationId,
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
                a.Description, a.Image1Url, a.Image2Url, a.Image3Url,
                a.Status, a.ReviewNote, a.CreatedAt, a.RegistrationId,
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

    // Bewerbungen ohne RegistrationId (Code/E-Mail passte bei der Einreichung zu keiner
    // Buchung) haben keinen Kategorie-Kontext, gegen den granular geprüft werden könnte —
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

    [HttpPatch("{id}/status")]
    [Authorize]
    public async Task<IActionResult> Review(Guid id, [FromBody] ReviewRequest request, CancellationToken ct)
    {
        if (request.Decision is not ("Accepted" or "Rejected" or "Pending"))
            return BadRequest("Decision muss 'Accepted', 'Rejected' oder 'Pending' sein.");

        var app = await db.CharacterApplications.FindAsync([id], ct);
        if (app == null) return NotFound();

        var reg = app.RegistrationId.HasValue ? await db.Registrations.FindAsync([app.RegistrationId.Value], ct) : null;
        Guid? categoryId = reg?.ParticipantCategoryId;

        if (categoryId.HasValue)
        {
            if (!await permissionService.HasTicketPermissionAsync(User, categoryId.Value, TicketAction.ManageApplications, ct))
                return Forbid();
        }
        else if (!permissionService.IsAdmin(User))
        {
            return Forbid();
        }

        // Je Anmeldung wird höchstens eine Bewerbung angenommen; ihr Charaktertyp gilt dann für die Anmeldung
        if (request.Decision == "Accepted" && reg != null && app.Status != "Accepted"
            && await db.CharacterApplications.AnyAsync(a => a.RegistrationId == reg.Id && a.Id != app.Id && a.Status == "Accepted", ct))
            return Conflict(new { error = "Für diese Anmeldung ist schon eine andere Bewerbung angenommen. Setze sie erst wieder auf offen." });

        var previousStatus = app.Status;
        switch (request.Decision)
        {
            case "Accepted":
                app.Accept(request.Note);
                if (reg != null && !string.IsNullOrWhiteSpace(app.CharacterType))
                {
                    var before = CharacterEditing.Snapshot.Of(reg);
                    reg.CharacterType = app.CharacterType;
                    CharacterEditing.Record(db, reg, before, CharacterEditing.Now(), User?.FindFirstValue(ClaimTypes.Email) ?? "Orga");
                }
                break;
            case "Rejected": app.Reject(request.Note); break;
            default:         app.ResetToPending(); break;
        }
        await db.SaveChangesAsync(ct);

        if (request.Decision != previousStatus && request.Decision is "Accepted" or "Rejected")
            await QueueReviewEmailAsync(app, ct);

        return NoContent();
    }

    private async Task QueueReviewEmailAsync(CharacterApplication app, CancellationToken ct)
    {
        var decisionKey = $"ApplicationDecision:{app.Status}";
        var rule = await emailConfig.GetRuleAsync(decisionKey, ct);
        if (!rule.Enabled) return;

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);

        string? portalUrl = null;
        if (app.RegistrationId.HasValue)
        {
            var reg = await db.Registrations.FindAsync([app.RegistrationId.Value], ct);
            if (reg != null)
                portalUrl = $"{siteUrl}/meine-buchung?email={HttpUtility.UrlEncode(reg.Email)}&code={reg.CryptCode}";
        }

        var content = emailTemplates.ApplicationReview(
            app.Name, app.CharacterType, app.Status == "Accepted", app.ReviewNote, portalUrl);

        var decisionLabel = app.Status == "Accepted" ? "Angenommen" : "Abgelehnt";
        await emailOutbox.QueueAsync(
            to: app.Email, subject: content.Subject, htmlBody: content.HtmlBody,
            label: $"Bewerbung: {decisionLabel} — {app.Name}",
            registrationId: app.RegistrationId, emailType: "ApplicationDecision",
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
    // Bilder (ReuseImage1–3) aus dieser eigenen Bewerbung übernehmen; leer: aus der zuletzt abgelehnten
    [FromForm] public Guid? ReuseFromId { get; set; }
    public IFormFile? Image1 { get; set; }
    public IFormFile? Image2 { get; set; }
    public IFormFile? Image3 { get; set; }
    [FromForm] public bool RemoveImage1 { get; set; }
    [FromForm] public bool RemoveImage2 { get; set; }
    [FromForm] public bool RemoveImage3 { get; set; }
    [FromForm] public bool ReuseImage1 { get; set; }
    [FromForm] public bool ReuseImage2 { get; set; }
    [FromForm] public bool ReuseImage3 { get; set; }
}

public record ReviewRequest(string Decision, string? Note);
public record WithdrawApplicationRequest(string? Email, string? Code);
