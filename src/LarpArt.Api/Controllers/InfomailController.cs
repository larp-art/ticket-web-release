using LarpArt.Api.Authorization;
using LarpArt.Api.Telemetry;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Web;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

// Infomails: eine Infomail ist eine Vorlage aus Textblöcken. Jeder Block ist für alle oder nur für bestimmte Tickettypen
// sichtbar, die ganze Mail geht an alle oder nur an bestimmte Tickettypen. Alles wird auf einer Seite bearbeitet
// (InfomailDesignerPage): Betreff, Empfänger, Blöcke, Vorschau, Testmail, Versand.
//
// Ohne Schemaänderung auf den bestehenden Tabellen abgebildet:
//   InfomailTemplate.Name                → Betreff
//   InfomailTemplate.AssignedTicketTypes → Empfänger (Tickettypen, kommagetrennt; leer = alle)
//   eigene Kategorie "__vorlage:{id}"    → enthält die Blöcke dieser Vorlage (wird in keiner Liste angezeigt)
//   InfomailItem                         → ein Block (Label = Titel, nur intern; DefaultContent = HTML)
//   InfomailTemplatePart                 → Position (SortOrder) und Sichtbarkeit (TicketTypeFilter) eines Blocks
// Alte Vorlagen (Teile mit mehreren Elementen aus gemeinsamen Kategorien) werden beim ersten Öffnen im Editor in eigene
// Blöcke umgewandelt (Elemente kopiert, die Originale bleiben für andere Vorlagen unberührt).
//
// Gemeinsame Blöcke: Ein Block aus einer anderen Infomail ("Block aus anderer Infomail") wird als VERWEIS eingefügt — der Teil zeigt auf
// das Element der anderen Vorlage, Änderungen gelten überall, wo der Block steckt (der Editor zeigt das an und bietet "eigene Kopie" an).
// Wird die Ursprungs-Vorlage gelöscht oder nimmt sie den Block heraus, wandert das Element in die Kategorie "__gemeinsam", statt zu
// verschwinden, solange es noch irgendwo verwendet wird.
//
// Versand: an alle der Zielgruppe (Broadcast) oder an ausgewählte einzelne Personen, immer über den Postausgang.
//
// Rechte: Vorlagen anlegen/bearbeiten und Testmail an sich selbst mit dem Recht "Infomails" (Rollen-Matrix); Löschen und
// Versand an Teilnehmende nur Admin. Die Freigabe "Infomails" einer Veranstaltung erlaubt Vorschau und Versand dort, mit den
// vorhandenen Vorlagen. Echte Teilnehmerdaten (Empfängerliste, Vorschau/Testmail mit einer Anmeldung) nur,
// wer diese Anmeldungen ohnehin sehen darf — sonst arbeitet der Editor mit Beispieldaten.
[ApiController]
[Route("api/infomails")]
[Authorize]
public class InfomailController(AppDbContext db, IEmailOutboxService emailOutbox, IConfiguration config,
    IPermissionService permissions, TelemetryRecorder telemetry) : ControllerBase
{
    private const string OwnCategoryPrefix = "__vorlage:";
    private const string SharedCategoryName = "__gemeinsam";
    private static string OwnCategoryName(Guid templateId) => $"{OwnCategoryPrefix}{templateId}";

    // ---- Tickettypen ----

    [Authorize(Policy = "Infomails")]
    [HttpGet("ticket-types")]
    public async Task<IActionResult> GetTicketTypes(CancellationToken ct)
    {
        var types = await db.EventParticipantCategories
            .Select(c => c.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);
        return Ok(types);
    }

    // ---- Vorlagen ----

    [EventAccess(EventRights.Infomails, GlobalPolicy = "Infomails", Route = EventRoute.Any)]
    [HttpGet("templates")]
    public async Task<IActionResult> GetTemplates(CancellationToken ct)
    {
        var templates = await db.InfomailTemplates
            .OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.AssignedTicketTypes, BlockCount = t.Parts.Count })
            .ToListAsync(ct);
        return Ok(templates);
    }

    [Authorize(Policy = "Infomails")]
    [HttpPost("templates")]
    public async Task<IActionResult> CreateTemplate([FromBody] EditorTemplateRequest req, CancellationToken ct)
    {
        var template = new InfomailTemplate { Name = string.IsNullOrWhiteSpace(req.Subject) ? L.In(Languages.Default, "infomail.template.defaultName") : req.Subject.Trim() };
        db.InfomailTemplates.Add(template);
        await db.SaveChangesAsync(ct);
        await SaveEditorAsync(template, req, ct);
        return StatusCode(StatusCodes.Status201Created, new { template.Id });
    }

    [Authorize(Policy = "Infomails")]
    [HttpGet("templates/{id:guid}/editor")]
    public async Task<IActionResult> GetEditor(Guid id, CancellationToken ct)
    {
        var template = await db.InfomailTemplates.Include(t => t.Parts).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (template == null) return NotFound();
        await EnsureOwnBlocksAsync(template, ct);
        return Ok(await BuildEditorDtoAsync(template, ct));
    }

    [Authorize(Policy = "Infomails")]
    [HttpPut("templates/{id:guid}/editor")]
    public async Task<IActionResult> SaveEditor(Guid id, [FromBody] EditorTemplateRequest req, CancellationToken ct)
    {
        var template = await db.InfomailTemplates.Include(t => t.Parts).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (template == null) return NotFound();
        await SaveEditorAsync(template, req, ct);
        return NoContent();
    }

    [Authorize(Policy = "Infomails")]
    [HttpPost("templates/{id:guid}/duplicate")]
    public async Task<IActionResult> DuplicateTemplate(Guid id, CancellationToken ct)
    {
        var source = await db.InfomailTemplates.Include(t => t.Parts).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (source == null) return NotFound();
        var own = await EnsureOwnBlocksAsync(source, ct);
        var ownItemIds = own.Items.Select(i => i.Id).ToHashSet();
        var dto = await BuildEditorDtoAsync(source, ct);

        // Eigene Blöcke werden kopiert, gemeinsame Blöcke (Verweise auf andere Infomails) bleiben Verweise.
        var copy = new InfomailTemplate { Name = L.T("infomail.template.copyName", ("name", source.Name)) };
        db.InfomailTemplates.Add(copy);
        await db.SaveChangesAsync(ct);
        await SaveEditorAsync(copy, new EditorTemplateRequest(copy.Name, dto.Audience,
            dto.Blocks.Select(b => new EditorBlock(ownItemIds.Contains(b.Id) ? Guid.NewGuid() : b.Id, b.Title, b.Html, b.TicketTypes)).ToList()), ct);
        return StatusCode(StatusCodes.Status201Created, new { copy.Id });
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("templates/{id:guid}")]
    public async Task<IActionResult> DeleteTemplate(Guid id, CancellationToken ct)
    {
        var template = await db.InfomailTemplates.FindAsync([id], ct);
        if (template == null) return NotFound();
        var ownName = OwnCategoryName(id);
        var own = await db.InfomailCategories.Include(c => c.Items).Where(c => c.Name == ownName).ToListAsync(ct);
        // Blöcke, die andere Infomails noch verwenden, nicht mitlöschen
        var usedElsewhere = await ItemIdsUsedByOtherTemplatesAsync(id, ct);
        var keep = own.SelectMany(c => c.Items).Where(i => usedElsewhere.Contains(i.Id)).ToList();
        if (keep.Count > 0)
        {
            var shared = await SharedCategoryAsync(ct);
            // Nur den Fremdschlüssel umhängen (nicht aus der Sammlung entfernen — das wäre für EF ein zu löschendes Waisen-Element)
            foreach (var item in keep) item.CategoryId = shared.Id;
            await db.SaveChangesAsync(ct);
        }
        db.InfomailCategories.RemoveRange(own);
        db.InfomailTemplates.Remove(template);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Blöcke anderer Infomails (und alte, gemeinsam genutzte Elemente) zum Übernehmen — als Verweis (gleiche Id).
    [Authorize(Policy = "Infomails")]
    [HttpGet("block-library")]
    public async Task<IActionResult> GetBlockLibrary([FromQuery] Guid? exceptTemplateId, CancellationToken ct)
    {
        var templateNames = (await db.InfomailTemplates.Select(t => new { t.Id, t.Name }).ToListAsync(ct))
            .ToDictionary(t => OwnCategoryName(t.Id), t => t.Name);
        var exceptName = exceptTemplateId.HasValue ? OwnCategoryName(exceptTemplateId.Value) : null;
        var cats = await db.InfomailCategories
            .Include(c => c.Items)
            .Where(c => c.Name != exceptName)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .ToListAsync(ct);
        var result = cats
            .Where(c => !c.Name.StartsWith(OwnCategoryPrefix) || templateNames.ContainsKey(c.Name))
            .SelectMany(c => c.Items.OrderBy(i => i.SortOrder)
                .Where(i => !string.IsNullOrWhiteSpace(i.DefaultContent))
                .Select(i => new
                {
                    i.Id,
                    Source = c.Name.StartsWith(OwnCategoryPrefix) ? templateNames[c.Name] : c.Name == SharedCategoryName ? L.T("infomail.blocks.shared") : c.Name,
                    Title = i.Label,
                    Html = ContentSanitizer.SanitizeHtml(i.DefaultContent),
                }))
            .ToList();
        return Ok(result);
    }

    // ---- Vorschau, Empfänger, Testmail, Versand ----

    // Vorschau des aktuellen (auch ungespeicherten) Stands: mit Beispieldaten für einen Tickettyp oder mit den Daten
    // einer echten Anmeldung. Liefert die komplette Mail, wie sie verschickt würde.
    [Authorize(Policy = "Infomails")]
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] PreviewRequest req, CancellationToken ct)
    {
        var siteUrl = await GetSiteUrlAsync(ct);
        var blocks = (req.Blocks ?? []).Select(b => new RenderBlock(b.Html, b.TicketTypes ?? [])).ToList();

        string ticketType;
        Func<string, string> substitute;
        Registration? recipient = null;
        if (req.RegistrationId.HasValue)
        {
            var ctx = await LoadRegistrationContextAsync(req.RegistrationId.Value, ct);
            if (ctx == null) return NotFound();
            if (!await CanSeeRegistrationAsync(ctx.Reg, ct)) return Forbid();
            ticketType = ctx.Category?.Name ?? "";
            var showCode = await CryptCodeAccess.CanSeeAsync(User, permissions, ctx.Reg.EventId, ct);
            substitute = html => InfomailRenderer.SubstituteVariables(html, ctx, showCode);
            recipient = ctx.Reg;
        }
        else
        {
            ticketType = req.TicketType ?? "";
            substitute = html => SubstituteSample(html, ticketType, siteUrl);
        }

        // Mit einer echten Anmeldung: so, wie die Person die Mail bekäme, also in ihrer Sprache. Beispieldaten: Sprache der Anfrage.
        var (noSubject, emptyHint) = (L.T("infomail.noSubject"), EmptyBodyHint);
        using var language = recipient != null ? RegistrationMailer.LanguageOf(recipient) : null;
        var subject = string.IsNullOrWhiteSpace(req.Subject) ? noSubject : InfomailRenderer.Subject(req.Subject.Trim(), substitute);
        var body = RenderBlocks(blocks, ticketType, substitute, siteUrl);
        return Ok(new
        {
            html = WrapInfomailHtml(string.IsNullOrEmpty(body) ? emptyHint : body, subject),
            isRecipient = IsRecipient(req.Audience, ticketType),
            ticketType,
        });
    }

    // Empfänger einer Infomail in einer Veranstaltung (gespeicherte Zielgruppe), für Versand-Knöpfe und Vorschau-Auswahl.
    [EventAccess(EventRights.Infomails, GlobalPolicy = "Infomails", Route = EventRoute.Any)]
    [HttpGet("templates/{id:guid}/recipients")]
    public async Task<IActionResult> GetRecipients(Guid id, [FromQuery] string eventSlug, CancellationToken ct)
    {
        var ev = await db.Events.Include(e => e.ParticipantCategories).FirstOrDefaultAsync(e => e.Slug == eventSlug, ct);
        var shared = ev != null && (await permissions.EventRightsAsync(User, ev.Id, ct)).HasFlag(EventRights.Infomails);
        if (!shared && !permissions.IsAdmin(User) && !(await permissions.GetPermissionsAsync(User, ct)).CanViewAll) return Forbid();
        var template = await db.InfomailTemplates.FindAsync([id], ct);
        if (template == null || ev == null) return NotFound();

        var audience = SplitList(template.AssignedTicketTypes);
        var regs = await ActiveRegistrations(ev.Id).ToListAsync(ct);
        var emailType = $"Infomail:{id}";
        var sent = await AlreadySentAsync(emailType, ct);

        var all = regs
            .Select(r => new
            {
                r.Id,
                Name = $"{r.FirstName} {r.LastName}",
                r.Email,
                TicketType = ev.ParticipantCategories.FirstOrDefault(c => c.Id == r.ParticipantCategoryId)?.Name ?? "",
                AlreadySent = sent.Contains(r.Id),
            })
            .OrderBy(r => r.Name)
            .ToList();
        var list = all.Where(r => IsRecipient(audience, r.TicketType)).ToList();
        // others: außerhalb der Zielgruppe — nur für den Versand an einzelne Personen
        return Ok(new { total = list.Count, alreadySent = list.Count(r => r.AlreadySent), recipients = list, others = all.Except(list).ToList() });
    }

    // Testmail an die eigene Adresse — mit den Daten einer Anmeldung oder mit Beispieldaten.
    [Authorize(Policy = "Infomails")]
    [HttpPost("templates/{id:guid}/test-mail")]
    public async Task<IActionResult> SendTestMail(Guid id, [FromBody] TestMailRequest req, CancellationToken ct)
    {
        var to = User.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(to)) return BadRequest(new { error = L.T("infomail.test.noAccountEmail") });
        var template = await db.InfomailTemplates.Include(t => t.Parts).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (template == null) return NotFound();

        var siteUrl = await GetSiteUrlAsync(ct);
        var blocks = await LoadRenderBlocksAsync(template, ct);
        string ticketType;
        Func<string, string> substitute;
        Registration? recipient = null;
        if (req.RegistrationId.HasValue)
        {
            var ctx = await LoadRegistrationContextAsync(req.RegistrationId.Value, ct);
            if (ctx == null) return NotFound();
            if (!await CanSeeRegistrationAsync(ctx.Reg, ct)) return Forbid();
            var showCode = await CryptCodeAccess.CanSeeAsync(User, permissions, ctx.Reg.EventId, ct);
            ticketType = ctx.Category?.Name ?? "";
            substitute = html => InfomailRenderer.SubstituteVariables(html, ctx, showCode);
            recipient = ctx.Reg;
        }
        else
        {
            ticketType = req.TicketType ?? "";
            var sampleType = ticketType;
            substitute = html => SubstituteSample(html, sampleType, siteUrl);
        }
        // Mit einer echten Anmeldung: die Mail in deren Sprache (wie beim Versand). Der Zusatz "Test" und der leere Hinweis
        // sind für die Person, die testet: Sprache der Anfrage.
        var emptyHint = EmptyBodyHint;
        string subject, mailHtml;
        using (recipient != null ? RegistrationMailer.LanguageOf(recipient) : null)
        {
            var body = RenderBlocks(blocks, ticketType, substitute, siteUrl);
            subject = InfomailRenderer.Subject(template.Name, substitute);
            mailHtml = WrapInfomailHtml(string.IsNullOrEmpty(body) ? emptyHint : body, subject);
        }

        var failure = await emailOutbox.QueueAsync(
            to: to, subject: L.T("infomail.test.subject", ("subject", subject)),
            htmlBody: mailHtml,
            label: L.T("infomail.test.label", ("name", template.Name)), emailType: "InfomailTest",
            sendImmediately: true, ct: ct, noResend: true);
        return failure == null ? Ok(new { to }) : MailFailed.Result(failure.Message);
    }

    [EventAccess(EventRights.Infomails, GlobalRoles = "Admin")]
    [HttpPost("~/api/events/{slug}/infomail-broadcast")]
    public async Task<IActionResult> BroadcastInfomail(
        string slug, [FromBody] InfomailBroadcastRequest req, CancellationToken ct)
    {
        var ev = await db.Events
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .Include(e => e.Location)
            .FirstOrDefaultAsync(e => e.Slug == slug, ct);
        if (ev == null) return NotFound();

        var template = await db.InfomailTemplates
            .Include(t => t.Parts)
            .FirstOrDefaultAsync(t => t.Id == req.TemplateId, ct);
        if (template == null) return NotFound(new { error = L.T("infomail.template.notFound") });

        if (req.RegistrationIds is { Count: 0 }) return BadRequest(new { error = L.T("infomail.send.nobodySelected") });

        var siteUrl = await GetSiteUrlAsync(ct);
        var blocks = await LoadRenderBlocksAsync(template, ct);
        var audience = SplitList(template.AssignedTicketTypes);
        var deadlineDays = await LoadPaymentDeadlineDaysAsync(ct);
        // Einzelne Personen: die ausdrückliche Auswahl gilt auch außerhalb der Zielgruppe und bei schon Versendetem
        var selected = req.RegistrationIds?.ToHashSet();
        var registrations = await ActiveRegistrations(ev.Id)
            .Where(r => selected == null || selected.Contains(r.Id))
            .ToListAsync(ct);
        var addons = await LoadBookedAddonsAsync(registrations.Select(r => r.Id).ToList(), ct);

        var emailType = $"Infomail:{req.TemplateId}";
        HashSet<Guid> alreadySent = selected == null && !req.SendToAll ? await AlreadySentAsync(emailType, ct) : [];

        // PayPal-Empfänger kann je Ticketart verschieden sein: einmal je Ticketart auflösen
        var payPalByCategory = new Dictionary<Guid, string?>();
        int queued = 0, skipped = selected == null ? 0 : selected.Count - registrations.Count;
        var noContent = new List<string>();
        foreach (var reg in registrations)
        {
            var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
            var ticketType = category?.Name ?? "";
            if (selected == null && !IsRecipient(audience, ticketType)) { skipped++; continue; }
            if (alreadySent.Contains(reg.Id)) { skipped++; continue; }

            if (!payPalByCategory.TryGetValue(reg.ParticipantCategoryId, out var payPalMeName))
                payPalByCategory[reg.ParticipantCategoryId] = payPalMeName = (await PayPalRecipients.ResolveAsync(db, ev, category, ct))?.PayPalMeName;
            var ctx = new InfomailContext(reg, ev, category, addons.GetValueOrDefault(reg.Id) ?? [], deadlineDays, payPalMeName, siteUrl);
            string Substitute(string html) => InfomailRenderer.SubstituteVariables(html, ctx, showCode: true);
            // Die Mail geht in der Sprache der Anmeldung raus, nicht in der des Absenders
            string body, subject = "", mailHtml = "";
            using (L.Use(reg.Language))
            {
                body = RenderBlocks(blocks, ticketType, Substitute, siteUrl);
                if (!string.IsNullOrEmpty(body))
                {
                    subject = InfomailRenderer.Subject(template.Name, Substitute);
                    mailHtml = WrapInfomailHtml(body, subject);
                }
            }
            if (string.IsNullOrEmpty(body)) { skipped++; noContent.Add($"{reg.FirstName} {reg.LastName}"); continue; }

            await emailOutbox.QueueAsync(
                to: reg.Email, subject: subject,
                htmlBody: mailHtml,
                label: L.T("infomail.send.label", ("firstName", reg.FirstName), ("lastName", reg.LastName)),
                registrationId: reg.Id, emailType: emailType,
                sendImmediately: false, ct: ct);
            queued++;
        }

        if (queued > 0)
        {
            telemetry.Count(TelemetryKeys.InfomailVersand);
            telemetry.Count(TelemetryKeys.InfomailEmpfaenger, queued);
        }
        return Ok(new { queued, skipped, noContent });
    }

    // Vorschau aus der Ticketverwaltung und der Versandseite (gespeicherter Stand, echte Anmeldung). ignoreAudience: so, wie die Mail
    // bei ausdrücklich ausgewählten Personen rausgeht, auch außerhalb der Zielgruppe (BroadcastInfomail mit RegistrationIds).
    [HttpGet("~/api/events/{slug}/registrations/{id:guid}/infomail-preview")]
    [EventAccess(EventRights.Infomails, GlobalPolicy = "Infomails")]
    public async Task<IActionResult> GetInfomailPreview(
        string slug, Guid id, [FromQuery] Guid templateId, CancellationToken ct, [FromQuery] bool ignoreAudience = false)
    {
        var ctx = await LoadRegistrationContextAsync(id, ct);
        if (ctx == null || ctx.Ev.Slug != slug) return NotFound();
        if (!await CanSeeRegistrationAsync(ctx.Reg, ct)) return Forbid();
        var template = await db.InfomailTemplates
            .Include(t => t.Parts)
            .FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (template == null) return NotFound(new { error = L.T("infomail.template.notFound") });

        var ticketType = ctx.Category?.Name ?? "";
        var siteUrl = await GetSiteUrlAsync(ct);
        var blocks = await LoadRenderBlocksAsync(template, ct);
        var showCode = await CryptCodeAccess.CanSeeAsync(User, permissions, ctx.Reg.EventId, ct);
        string Substitute(string html) => InfomailRenderer.SubstituteVariables(html, ctx, showCode);
        var noContent = $"<p style=\"color:#aaa;font-style:italic\">{L.T("infomail.preview.noContent")}</p>";
        // So, wie die Person die Mail bekäme: in der Sprache ihrer Anmeldung
        string body, subject;
        using (RegistrationMailer.LanguageOf(ctx.Reg))
        {
            body = ignoreAudience || IsRecipient(SplitList(template.AssignedTicketTypes), ticketType)
                ? RenderBlocks(blocks, ticketType, Substitute, siteUrl)
                : "";
            subject = InfomailRenderer.Subject(template.Name, Substitute);
        }
        var html = string.IsNullOrEmpty(body) ? noContent : body;

        return Ok(new { html, templateName = template.Name, subject, ticketType });
    }

    // ---- Editor: Laden und Speichern ----

    // Stellt sicher, dass die Vorlage eine eigene Kategorie hat. Gibt es die schon, ist die Vorlage im Block-Format (ein Element je Teil,
    // eigene Elemente oder Verweise auf gemeinsame Blöcke). Alte Vorlagen ohne eigene Kategorie werden einmalig umgewandelt: ihre Elemente
    // werden kopiert (die alten gemeinsamen Elemente bleiben für noch nicht umgewandelte Vorlagen unverändert).
    private async Task<InfomailCategory> EnsureOwnBlocksAsync(InfomailTemplate template, CancellationToken ct)
    {
        var ownName = OwnCategoryName(template.Id);
        var own = await db.InfomailCategories.Include(c => c.Items).FirstOrDefaultAsync(c => c.Name == ownName, ct);
        if (own != null) return own;

        own = new InfomailCategory { Name = ownName, SortOrder = int.MaxValue };
        db.InfomailCategories.Add(own);
        await db.SaveChangesAsync(ct);
        var parts = template.Parts.OrderBy(p => p.SortOrder).ToList();
        if (parts.Count == 0) return own;

        var itemIds = parts.SelectMany(p => SplitIds(p.SelectedItemIds))
            .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
        var items = await db.InfomailItems.Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id.ToString(), ct);

        var newParts = new List<InfomailTemplatePart>();
        var order = 0;
        foreach (var part in parts)
        {
            foreach (var itemId in SplitIds(part.SelectedItemIds))
            {
                if (!items.TryGetValue(itemId, out var item)) continue;
                var blockId = item.Id;
                if (item.CategoryId != own.Id)
                {
                    var copy = new InfomailItem
                    {
                        CategoryId = own.Id, Label = item.Label, Description = item.Description,
                        Type = "block", DefaultContent = item.DefaultContent, SortOrder = order,
                    };
                    db.InfomailItems.Add(copy);
                    own.Items.Add(copy);
                    blockId = copy.Id;
                }
                newParts.Add(new InfomailTemplatePart
                {
                    TemplateId = template.Id, CategoryId = own.Id, SortOrder = order++,
                    SelectedItemIds = blockId.ToString(), TicketTypeFilter = part.TicketTypeFilter,
                });
            }
        }
        db.InfomailTemplateParts.RemoveRange(template.Parts);
        db.InfomailTemplateParts.AddRange(newParts);
        await db.SaveChangesAsync(ct);
        template.Parts = newParts;
        return own;
    }

    private async Task<EditorTemplateDto> BuildEditorDtoAsync(InfomailTemplate template, CancellationToken ct)
    {
        var ids = template.Parts.Select(p => Guid.TryParse(p.SelectedItemIds.Trim(), out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        var items = await db.InfomailItems.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id.ToString(), ct);
        var usedIn = await OtherTemplateNamesByItemAsync(template.Id, ct);
        var blocks = template.Parts.OrderBy(p => p.SortOrder)
            .Select(p => items.GetValueOrDefault(p.SelectedItemIds.Trim()) is { } item
                ? new EditorBlockDto(item.Id, item.Label, ContentSanitizer.SanitizeHtml(item.DefaultContent) ?? "", SplitList(p.TicketTypeFilter), usedIn.GetValueOrDefault(item.Id) ?? [])
                : null)
            .Where(b => b != null).Select(b => b!).ToList();
        return new EditorTemplateDto(template.Id, template.Name, SplitList(template.AssignedTicketTypes), blocks);
    }

    // Für jedes Element: Namen der ANDEREN Vorlagen, die es verwenden (gemeinsamer Block).
    private async Task<Dictionary<Guid, List<string>>> OtherTemplateNamesByItemAsync(Guid templateId, CancellationToken ct)
    {
        var parts = await db.InfomailTemplateParts.Where(p => p.TemplateId != templateId)
            .Select(p => new { p.SelectedItemIds, p.Template.Name }).ToListAsync(ct);
        var map = new Dictionary<Guid, List<string>>();
        foreach (var p in parts)
            foreach (var s in SplitIds(p.SelectedItemIds))
                if (Guid.TryParse(s, out var g))
                {
                    if (!map.TryGetValue(g, out var names)) map[g] = names = [];
                    if (!names.Contains(p.Name)) names.Add(p.Name);
                }
        return map;
    }

    private async Task<HashSet<Guid>> ItemIdsUsedByOtherTemplatesAsync(Guid templateId, CancellationToken ct) =>
        (await OtherTemplateNamesByItemAsync(templateId, ct)).Keys.ToHashSet();

    private async Task<InfomailCategory> SharedCategoryAsync(CancellationToken ct)
    {
        var shared = await db.InfomailCategories.FirstOrDefaultAsync(c => c.Name == SharedCategoryName, ct);
        if (shared != null) return shared;
        shared = new InfomailCategory { Name = SharedCategoryName, SortOrder = int.MaxValue };
        db.InfomailCategories.Add(shared);
        await db.SaveChangesAsync(ct);
        return shared;
    }

    private async Task SaveEditorAsync(InfomailTemplate template, EditorTemplateRequest req, CancellationToken ct)
    {
        var own = await EnsureOwnBlocksAsync(template, ct);
        template.Name = string.IsNullOrWhiteSpace(req.Subject) ? template.Name : req.Subject.Trim();
        template.AssignedTicketTypes = JoinList(req.Audience);

        var existing = own.Items.ToDictionary(i => i.Id);
        var requestedIds = (req.Blocks ?? []).Select(b => b.Id).Where(g => g != Guid.Empty).Distinct().ToList();
        var foreign = await db.InfomailItems.Where(i => requestedIds.Contains(i.Id) && i.CategoryId != own.Id).ToDictionaryAsync(i => i.Id, ct);
        var keep = new HashSet<Guid>();
        var parts = new List<InfomailTemplatePart>();
        var order = 0;
        foreach (var block in req.Blocks ?? [])
        {
            var id = block.Id == Guid.Empty || keep.Contains(block.Id) ? Guid.NewGuid() : block.Id;
            if (existing.TryGetValue(id, out var item))
            {
                item.Label = block.Title?.Trim() ?? "";
                item.DefaultContent = ContentSanitizer.SanitizeHtml(block.Html) ?? "";
                item.SortOrder = order;
            }
            else if (foreign.TryGetValue(id, out var shared))
            {
                // Gemeinsamer Block (Verweis auf eine andere Infomail): Änderungen gelten überall, wo er verwendet wird.
                shared.Label = block.Title?.Trim() ?? "";
                shared.DefaultContent = ContentSanitizer.SanitizeHtml(block.Html) ?? "";
            }
            else
            {
                db.InfomailItems.Add(new InfomailItem
                {
                    Id = id, CategoryId = own.Id, Label = block.Title?.Trim() ?? "", Type = "block",
                    DefaultContent = ContentSanitizer.SanitizeHtml(block.Html) ?? "", SortOrder = order,
                });
            }
            keep.Add(id);
            parts.Add(new InfomailTemplatePart
            {
                TemplateId = template.Id, CategoryId = own.Id, SortOrder = order++,
                SelectedItemIds = id.ToString(), TicketTypeFilter = JoinList(block.TicketTypes),
            });
        }
        // Herausgenommene eigene Blöcke: löschen — außer andere Infomails verwenden sie noch, dann werden sie zu gemeinsamen Blöcken.
        var dropped = existing.Values.Where(i => !keep.Contains(i.Id)).ToList();
        if (dropped.Count > 0)
        {
            var usedElsewhere = await ItemIdsUsedByOtherTemplatesAsync(template.Id, ct);
            var stillUsed = dropped.Where(i => usedElsewhere.Contains(i.Id)).ToList();
            if (stillUsed.Count > 0)
            {
                var sharedCategory = await SharedCategoryAsync(ct);
                foreach (var i in stillUsed) i.CategoryId = sharedCategory.Id;
            }
            db.InfomailItems.RemoveRange(dropped.Except(stillUsed));
        }
        db.InfomailTemplateParts.RemoveRange(template.Parts);
        db.InfomailTemplateParts.AddRange(parts);
        await db.SaveChangesAsync(ct);
        template.Parts = parts;
    }

    // ---- Rendern ----

    // Ein Block der Mail. Der gepflegte Inhalt wird beim Ausgeben in die laufende Sprache übersetzt (eigene Inhalte,
    // L.Content) und bereinigt, je Sprache einmal: ein Versand geht an viele Personen.
    private sealed class RenderBlock(string? content, IReadOnlyList<string> ticketTypes)
    {
        readonly Dictionary<string, string?> byLanguage = [];

        public IReadOnlyList<string> TicketTypes => ticketTypes;

        public string? Html
        {
            get
            {
                if (!byLanguage.TryGetValue(L.Language, out var html))
                    byLanguage[L.Language] = html = ContentSanitizer.SanitizeHtml(content == null ? null : L.Content(content));
                return html;
            }
        }
    }
    private async Task<bool> CanSeeRegistrationAsync(Registration reg, CancellationToken ct) =>
        permissions.IsAdmin(User) || await permissions.HasTicketPermissionAsync(User, reg.ParticipantCategoryId, TicketAction.View, ct)
        || (await permissions.EventRightsAsync(User, reg.EventId, ct)).HasFlag(EventRights.Infomails);

    private static string EmptyBodyHint => $"<p style=\"color:#999;font-style:italic\">{L.T("infomail.preview.emptyBody")}</p>";

    // Blöcke einer gespeicherten Vorlage — funktioniert auch für alte, noch nicht umgewandelte Vorlagen.
    private async Task<List<RenderBlock>> LoadRenderBlocksAsync(InfomailTemplate template, CancellationToken ct)
    {
        var parts = template.Parts.OrderBy(p => p.SortOrder).ToList();
        var ids = parts.SelectMany(p => SplitIds(p.SelectedItemIds))
            .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
        var items = await db.InfomailItems.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id.ToString(), ct);
        return parts
            .SelectMany(p => SplitIds(p.SelectedItemIds)
                .Select(id => items.GetValueOrDefault(id))
                .Where(i => i != null)
                .Select(i => new RenderBlock(i!.DefaultContent, SplitList(p.TicketTypeFilter))))
            .ToList();
    }

    private static string RenderBlocks(IEnumerable<RenderBlock> blocks, string ticketType, Func<string, string> substitute, string siteUrl)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var block in blocks)
        {
            var html = block.Html;
            if (string.IsNullOrWhiteSpace(html) || IsEmptyHtml(html)) continue;
            if (block.TicketTypes.Count > 0 && !block.TicketTypes.Contains(ticketType, StringComparer.OrdinalIgnoreCase)) continue;
            sb.Append($"<div style=\"margin-bottom:12px;\">{AbsolutizeImageUrls(substitute(html), siteUrl)}</div>");
        }
        return sb.ToString();
    }

    private static bool IsEmptyHtml(string html) => Regex.Replace(html, "<p>\\s*</p>", "").Trim().Length == 0;

    private static bool IsRecipient(IReadOnlyCollection<string>? audience, string ticketType) =>
        audience == null || audience.Count == 0 || audience.Contains(ticketType, StringComparer.OrdinalIgnoreCase);

    private IQueryable<Registration> ActiveRegistrations(Guid eventId) =>
        db.Registrations.Where(r => r.EventId == eventId && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred");

    private async Task<Dictionary<Guid, List<Guid>>> LoadBookedAddonsAsync(List<Guid> registrationIds, CancellationToken ct) =>
        (await db.RegistrationAddons
            .Where(a => registrationIds.Contains(a.RegistrationId) && a.Status == "Booked")
            .Select(a => new { a.RegistrationId, a.AdditionalBookingId })
            .ToListAsync(ct))
        .GroupBy(a => a.RegistrationId)
        .ToDictionary(g => g.Key, g => g.Select(a => a.AdditionalBookingId).ToList());

    private async Task<InfomailContext?> LoadRegistrationContextAsync(Guid registrationId, CancellationToken ct)
    {
        var reg = await db.Registrations
            .Include(r => r.Event).ThenInclude(e => e.ParticipantCategories)
            .Include(r => r.Event).ThenInclude(e => e.AdditionalBookings)
            .Include(r => r.Event).ThenInclude(e => e.Location)
            .FirstOrDefaultAsync(r => r.Id == registrationId, ct);
        if (reg == null) return null;
        var category = reg.Event.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
        var addons = await LoadBookedAddonsAsync([reg.Id], ct);
        return new InfomailContext(reg, reg.Event, category, addons.GetValueOrDefault(reg.Id) ?? [], await LoadPaymentDeadlineDaysAsync(ct),
            (await PayPalRecipients.ResolveAsync(db, reg.Event, category, ct))?.PayPalMeName, await GetSiteUrlAsync(ct));
    }

    // Frist aus der Zahlungsvorlage (für {{frist}}, zusammen mit dem festen Zahlungsziel der Veranstaltung).
    private async Task<int?> LoadPaymentDeadlineDaysAsync(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(settings?.PaymentRequestTemplateJson)) return null;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<PaymentRequestTextTemplate>(settings.PaymentRequestTemplateJson,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })?.DeadlineDays;
        }
        catch { return null; }
    }

    // Wer diese Infomail schon bekommen hat oder im Postausgang wartet. Fehlgeschlagene und zurückgezogene Mails zählen nicht,
    // unterbrochene (Unclear) schon, weil sie angekommen sein können.
    private async Task<HashSet<Guid>> AlreadySentAsync(string emailType, CancellationToken ct) =>
        (await db.EmailOutbox
            .Where(e => e.EmailType == emailType && e.RegistrationId != null && e.Status != "Failed" && e.Status != "Superseded")
            .Select(e => e.RegistrationId!.Value)
            .ToListAsync(ct)).ToHashSet();

    private async Task<string> GetSiteUrlAsync(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
    }

    // Der RichTextEditor liefert Bild-URLs relativ zur Mediathek (/uploads/...), da er auch
    // im Admin-UI selbst genutzt wird. Im Mail-Client fehlt der Origin des Servers — ohne
    // diese Absolutierung würden Bilder in der Mail schlicht nicht laden.
    private static readonly Regex RelativeUploadImgSrc = new("(src=[\"'])/uploads/", RegexOptions.Compiled);

    private static string AbsolutizeImageUrls(string html, string siteUrl)
        => RelativeUploadImgSrc.Replace(html, $"$1{siteUrl}/uploads/");

    // Beispieldaten für die Vorschau ohne echte Anmeldung (dieselben wie im Platzhalter-Menü des Editors).
    private static string SubstituteSample(string html, string ticketType, string siteUrl) => InfomailRenderer
        .SubstituteLinks(html, $"{siteUrl}/meine-buchung?preview=1", $"{siteUrl}/meine-buchung?preview=1")
        .Replace("{{vorname}}", L.T("infomail.sample.firstName"))
        .Replace("{{nachname}}", L.T("infomail.sample.lastName"))
        .Replace("{{email}}", "anna@example.com")
        .Replace("{{geburtsdatum}}", L.Date(new DateTime(1990, 3, 15)))
        .Replace("{{adresse}}", L.T("infomail.sample.address"))
        .Replace("{{veranstaltung}}", L.T("infomail.sample.event"))
        .Replace("{{veranstaltung_untertitel}}", L.T("infomail.sample.eventSubtitle"))
        .Replace("{{veranstaltung_start}}", L.Date(new DateTime(2026, 7, 18)))
        .Replace("{{veranstaltung_ende}}", L.Date(new DateTime(2026, 7, 21)))
        .Replace("{{veranstaltung_ort}}", L.T("infomail.sample.eventLocation"))
        .Replace("{{ticketnummer}}", "42")
        .Replace("{{tickettyp}}", HttpUtility.HtmlEncode(string.IsNullOrEmpty(ticketType) ? L.T("infomail.sample.ticketType") : L.Content(ticketType)))
        .Replace("{{status}}", Labels.RegistrationStatus("Confirmed"))
        .Replace("{{code}}", "AB12CD34")
        .Replace("{{charakter_name}}", L.T("infomail.sample.characterName"))
        .Replace("{{charakter_typ}}", L.T("infomail.sample.characterType"))
        .Replace("{{charakter_gruppe}}", L.T("infomail.sample.characterGroup"))
        .Replace("{{zugeteilte_gruppe}}", L.T("infomail.sample.assignedGroup"))
        .Replace("{{zugeteilter_raum}}", L.T("infomail.sample.assignedRoom"))
        .Replace("{{betrag}}", L.Money(45m))
        .Replace("{{bezahlt}}", L.Money(20m))
        .Replace("{{frist}}", L.Date(new DateTime(2026, 8, 31)))
        .Replace("{{paypal_link}}", "https://paypal.me/beispielverein/25.00EUR");

    private static string WrapInfomailHtml(string body, string title)
        => $"""
            <!DOCTYPE html>
            <html lang="{L.Language}">
            <head><meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head>
            <body style="margin:0;padding:0;background:#f2f2f0;">
              <div style="max-width:650px;margin:0 auto;background:#fff;padding:36px 40px;font-family:Georgia,serif;font-size:14px;line-height:1.8;color:#333;">
                <h2 style="font-family:sans-serif;font-size:18px;color:#111;margin:0 0 24px;">{HttpUtility.HtmlEncode(title)}</h2>
                {body}
                <hr style="margin:32px 0;border:none;border-top:1px solid #e0e0e0;">
                <p style="font-size:11px;color:#aaa;margin:0;">{L.T("infomail.autoSentNote")}</p>
              </div>
            </body>
            </html>
            """;

    // ---- Hilfen ----

    private static string[] SplitIds(string? ids) =>
        (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static List<string> SplitList(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    private static string? JoinList(IEnumerable<string>? list)
    {
        var values = (list ?? []).Select(s => s.Trim()).Where(s => s.Length > 0 && !s.Contains(',')).Distinct().ToList();
        return values.Count == 0 ? null : string.Join(",", values);
    }
}

public record InfomailBroadcastRequest(Guid TemplateId, bool SendToAll, List<Guid>? RegistrationIds = null);
public record EditorBlock(Guid Id, string? Title, string? Html, List<string>? TicketTypes);
public record EditorTemplateRequest(string? Subject, List<string>? Audience, List<EditorBlock>? Blocks);
public record EditorBlockDto(Guid Id, string? Title, string? Html, List<string> TicketTypes, List<string> UsedIn);
public record EditorTemplateDto(Guid Id, string Subject, List<string> Audience, List<EditorBlockDto> Blocks);
public record PreviewRequest(string? Subject, List<string>? Audience, List<EditorBlock>? Blocks, string? TicketType, Guid? RegistrationId);
public record TestMailRequest(string? TicketType, Guid? RegistrationId);
