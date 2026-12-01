using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Charakterdaten im Ticket anpassen (Freischaltung, Bewerbung, Verlauf, Markierung), Knöpfe in Infomails,
// Positionen der Inhaltsbereiche beim Kopieren einer Veranstaltung, Seiten duplizieren
public class CharacterEditingTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IEmailOutboxService outbox = Substitute.For<IEmailOutboxService>();
    private readonly IEmailTemplateService templates = Substitute.For<IEmailTemplateService>();
    private readonly IEmailConfigService emailConfig = Substitute.For<IEmailConfigService>();
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:SiteUrl"] = "https://con.example" }).Build();

    public CharacterEditingTests()
    {
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(true, false));
        templates.ApplicationRequired(default!, default!, default!, default!, default!).ReturnsForAnyArgs(new EmailContent("Betreff", "Text"));
        db.CharacterTypeOptions.AddRange(
            new CharacterTypeOption { Id = Guid.NewGuid(), Name = "Krieger", ShowInTickets = true, SortOrder = 1 },
            new CharacterTypeOption { Id = Guid.NewGuid(), Name = "Hexer", ShowInTickets = true, RequiresApplication = true, SortOrder = 2 },
            new CharacterTypeOption { Id = Guid.NewGuid(), Name = "Magier", ShowInTickets = true, RequiresApplication = true, SortOrder = 3 },
            new CharacterTypeOption { Id = Guid.NewGuid(), Name = "Geheim", ShowInTickets = false, SortOrder = 4 });
        db.SaveChanges();
    }

    private (Event ev, Registration reg) Add(bool enabled = true, string? type = "Krieger", Action<Event>? setup = null)
    {
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Con", Slug = $"con-{Guid.NewGuid():N}", IsPublished = true, CharacterEditEnabled = enabled,
            StartDate = DateTime.UtcNow.AddDays(30), EndDate = DateTime.UtcNow.AddDays(32),
        };
        setup?.Invoke(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Mia", LastName = "Muster", Email = "mia@example.com", Address = "Weg 1",
            BirthDate = new DateTime(1990, 1, 1), ParticipantCategoryId = Guid.NewGuid(), Status = "Paid", CryptCode = "CODE" + Guid.NewGuid().ToString("N").ToUpper(),
            CharacterName = "Elara", CharacterType = type, CharacterGroup = "Wölfe", AssignedGroup = "Wölfe", CharacterDescription = "Zeile 1\r\nZeile 2",
        };
        db.Events.Add(ev);
        db.Registrations.Add(reg);
        db.SaveChanges();
        return (ev, reg);
    }

    private CharacterApplication AddApplication(Registration reg, string type, string status, string? note = null, bool admitted = false)
    {
        var app = new CharacterApplication { Id = Guid.NewGuid(), RegistrationId = reg.Id, CharacterType = type, Status = status, IsAdmitted = admitted, ReviewNote = note, Email = reg.Email };
        db.CharacterApplications.Add(app);
        db.SaveChanges();
        return app;
    }

    private TicketPortalController Portal() => new(db, Config, Substitute.For<IEmailService>(), outbox, templates, emailConfig, Substitute.For<IPaymentRecipientService>());

    private RegistrationsController Staff() => new(db, Config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
        Substitute.For<IPermissionService>(), Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
        new RegistrationMailer(db, Config, outbox, templates, emailConfig))
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    private UpdateCharacterRequest Form(Registration reg) => new(reg.Email, reg.CryptCode, reg.CharacterType, reg.CharacterName,
        reg.CharacterGroup, reg.CharacterDescription?.Replace("\r\n", "\n"), CharacterEditing.Version(reg, CharacterEditing.AcceptedAsync(db, reg).Result));

    private static JsonElement Json(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value);

    private int MailCount() => outbox.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IEmailOutboxService.QueueAsync));

    // ── Freischaltung ──

    [Theory]
    [InlineData(false, null, false, "notEnabled")]
    [InlineData(true, null, true, null)]
    [InlineData(true, false, false, "locked")]
    [InlineData(false, true, true, null)]
    public void Ticket_setting_overrides_the_event(bool eventOn, bool? ticket, bool open, string? reason)
    {
        var (ev, reg) = Add(eventOn);
        reg.CharacterEditOverride = ticket;
        var state = CharacterEditing.For(ev, reg, DateTime.UtcNow);
        Assert.Equal((open, reason), (state.Open, state.Reason));
    }

    [Fact]
    public void Deadline_includes_its_day_in_Berlin_and_an_unlocked_ticket_ignores_it()
    {
        var (ev, reg) = Add(setup: e =>
        {
            e.StartDate = new DateTime(2027, 6, 10, 0, 0, 0, DateTimeKind.Utc);
            e.EndDate = new DateTime(2027, 6, 12, 0, 0, 0, DateTimeKind.Utc);
            e.CharacterEditUntil = new DateOnly(2027, 6, 1);
        });
        // Mitternacht nach dem 1. Juni in Berlin ist 22:00 UTC am 1. Juni (Sommerzeit)
        Assert.True(CharacterEditing.For(ev, reg, new DateTime(2027, 6, 1, 21, 59, 0, DateTimeKind.Utc)).Open);
        Assert.Equal("deadline", CharacterEditing.For(ev, reg, new DateTime(2027, 6, 1, 22, 0, 0, DateTimeKind.Utc)).Reason);
        reg.CharacterEditOverride = true;
        Assert.True(CharacterEditing.For(ev, reg, new DateTime(2027, 6, 5, 0, 0, 0, DateTimeKind.Utc)).Open);
        // Nach dem Ende der Veranstaltung nie mehr, auch nicht einzeln freigeschaltet
        Assert.Equal("ended", CharacterEditing.For(ev, reg, new DateTime(2027, 6, 12, 22, 0, 0, DateTimeKind.Utc)).Reason);
    }

    [Theory]
    [InlineData("Cancelled", false)]
    [InlineData("Transferred", false)]
    [InlineData("Paid", true)]
    public async Task Cancelled_transferred_and_deleted_tickets_stay_closed(string status, bool deleted)
    {
        var (_, reg) = Add();
        (reg.Status, reg.IsDeleted, reg.CharacterEditOverride) = (status, deleted, true);
        await db.SaveChangesAsync();
        var result = await Portal().UpdateCharacter(Form(reg) with { CharacterName = "Neu" }, default);
        if (deleted) Assert.IsType<NotFoundObjectResult>(result);
        else Assert.Equal("inactive", Json(Assert.IsType<ConflictObjectResult>(result)).GetProperty("Reason").GetString());
        Assert.Equal("Elara", reg.CharacterName);
    }

    [Fact]
    public async Task Closed_form_does_not_show_the_character_and_wrong_code_finds_nothing()
    {
        var (_, reg) = Add(enabled: false);
        var json = Json(await Portal().GetCharacter(reg.Email, reg.CryptCode, default));
        Assert.False(json.GetProperty("Open").GetBoolean());
        Assert.False(json.TryGetProperty("CharacterName", out _));
        Assert.IsType<NotFoundObjectResult>(await Portal().GetCharacter(reg.Email, "FALSCH", default));
        Assert.IsType<NotFoundObjectResult>(await Portal().UpdateCharacter(Form(reg) with { Code = null }, default));
    }

    // ── Speichern ──

    [Fact]
    public async Task Saves_all_fields_with_history_marker_and_group_list()
    {
        var (_, reg) = Add();
        var result = await Portal().UpdateCharacter(Form(reg) with
        {
            CharacterType = null, CharacterName = "  Lyra ", CharacterGroup = "Nordmänner", CharacterDescription = "Neu\r\nzweite Zeile",
        }, default);
        Assert.True(Json(result).GetProperty("changed").GetBoolean());
        Assert.Equal((null, "Lyra", "Nordmänner", "Neu\nzweite Zeile", "Nordmänner"),
            (reg.CharacterType, reg.CharacterName, reg.CharacterGroup, reg.CharacterDescription, reg.AssignedGroup));
        Assert.Contains(db.PlayerGroups, g => g.Name == "Nordmänner");

        var rows = db.RegistrationCharacterChanges.ToList();
        Assert.Equal(new[] { "assignedGroup", "description", "group", "name", "type" }, rows.Select(r => r.Field).Order());
        Assert.All(rows, r => Assert.True(r.ByParticipant && r.ChangedBy == null && r.ChangedAt == reg.CharacterChangedAt));
        Assert.Equal(("Elara", "Lyra"), rows.Where(r => r.Field == "name").Select(r => (r.OldValue!, r.NewValue!)).Single());
    }

    [Fact]
    public async Task Unchanged_form_leaves_no_trace_despite_different_line_breaks()
    {
        var (_, reg) = Add();
        Assert.False(Json(await Portal().UpdateCharacter(Form(reg), default)).GetProperty("changed").GetBoolean());
        Assert.Equal("Zeile 1\r\nZeile 2", reg.CharacterDescription);
        Assert.Null(reg.CharacterChangedAt);
        Assert.Empty(db.RegistrationCharacterChanges);
    }

    [Fact]
    public async Task Deliberately_different_assigned_group_stays()
    {
        var (_, reg) = Add();
        reg.AssignedGroup = "Orga-Gruppe";
        await db.SaveChangesAsync();
        await Portal().UpdateCharacter(Form(reg) with { CharacterGroup = "Neue" }, default);
        Assert.Equal(("Neue", "Orga-Gruppe"), (reg.CharacterGroup, reg.AssignedGroup));
    }

    [Fact]
    public async Task Outdated_form_does_not_overwrite_a_change_by_the_orga()
    {
        var (_, reg) = Add();
        var stale = Form(reg) with { CharacterName = "Alt" };
        reg.CharacterDescription = "Von der Orga";
        await db.SaveChangesAsync();
        Assert.Equal("changed", Json(Assert.IsType<ConflictObjectResult>(await Portal().UpdateCharacter(stale, default))).GetProperty("code").GetString());
        Assert.Equal(("Elara", "Von der Orga"), (reg.CharacterName, reg.CharacterDescription));
    }

    [Fact]
    public async Task Only_offered_types_required_fields_and_limits()
    {
        var (_, reg) = Add(setup: e =>
        {
            e.CharacterTypesJson = """["Krieger","Hexer"]""";
            e.RequiredFormFieldsJson = """["characterName","characterType"]""";
        });
        foreach (var bad in new[]
        {
            Form(reg) with { CharacterType = "Magier" }, Form(reg) with { CharacterType = "Geheim" }, Form(reg) with { CharacterType = " " },
            Form(reg) with { CharacterName = "" }, Form(reg) with { CharacterName = new string('x', 201) },
            Form(reg) with { CharacterGroup = new string('x', 121) }, Form(reg) with { CharacterDescription = new string('x', 20001) },
        })
            Assert.IsType<BadRequestObjectResult>(await Portal().UpdateCharacter(bad, default));
        Assert.Empty(db.RegistrationCharacterChanges);

        // Ein inzwischen nicht mehr angebotener Typ darf stehen bleiben
        reg.CharacterType = "Magier";
        await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await Portal().UpdateCharacter(Form(reg) with { CharacterName = "Neu" }, default));
        Assert.Equal(("Magier", "Neu"), (reg.CharacterType, reg.CharacterName));
    }

    [Fact]
    public async Task Without_character_types_the_type_stays()
    {
        var (_, reg) = Add(setup: e => e.ModuleConfigJson = """{"characterTypes":false}""");
        Assert.IsType<OkObjectResult>(await Portal().UpdateCharacter(Form(reg) with { CharacterType = "Hexer", CharacterName = "Neu" }, default));
        Assert.Equal(("Krieger", "Neu"), (reg.CharacterType, reg.CharacterName));
    }

    // ── Bewerbung ──

    [Fact]
    public async Task Admitted_application_goes_back_to_review_when_the_type_changes()
    {
        var (_, reg) = Add(type: "Hexer");
        reg.ApplicationRequestedAt = DateTime.UtcNow;
        var app = AddApplication(reg, "Hexer", "Accepted", "Willkommen", admitted: true);
        var open = AddApplication(reg, "Magier", "Accepted", "Auch gut");

        await Portal().UpdateCharacter(Form(reg) with { CharacterName = "Neu" }, default);
        Assert.Equal(("Accepted", true), (app.Status, app.IsAdmitted));

        var result = await Portal().UpdateCharacter(Form(reg) with { CharacterType = "Krieger" }, default);
        Assert.False(Json(result).GetProperty("needsApplication").GetBoolean());
        Assert.Equal(("Pending", false, (string?)null), (app.Status, app.IsAdmitted, app.ReviewNote));
        // Angenommene mit offener Zulassung bleiben
        Assert.Equal(("Accepted", "Auch gut"), (open.Status, open.ReviewNote));
        // Krieger braucht keine Bewerbung, die Aufforderung zum Hexer entfällt
        Assert.Null(reg.ApplicationRequestedAt);
        Assert.Contains(db.RegistrationCharacterChanges, c => c.Field == "application" && c.OldValue == "Admitted" && c.NewValue == "Pending" && c.ChangedAt == reg.CharacterChangedAt);
        Assert.Contains(db.RegistrationCharacterChanges, c => c.Field == "reviewNote" && c.OldValue == "Willkommen");
        Assert.Equal(0, MailCount());
    }

    [Fact]
    public async Task New_type_with_application_requests_one_by_mail()
    {
        var (_, reg) = Add(type: "Hexer");
        var app = AddApplication(reg, "Hexer", "Accepted", admitted: true);
        Assert.True(Json(await Portal().UpdateCharacter(Form(reg) with { CharacterType = "Magier" }, default)).GetProperty("needsApplication").GetBoolean());
        Assert.Equal("Pending", app.Status);
        Assert.NotNull(reg.ApplicationRequestedAt);
        Assert.Equal(1, MailCount());

        // Zurück zum Hexer: dafür liegt schon eine Bewerbung in Prüfung
        Assert.False(Json(await Portal().UpdateCharacter(Form(reg) with { CharacterType = "Hexer" }, default)).GetProperty("needsApplication").GetBoolean());
        Assert.Equal(1, MailCount());
    }

    [Fact]
    public async Task Admission_after_opening_the_page_is_not_lost_silently()
    {
        var (_, reg) = Add(type: "Hexer");
        var app = AddApplication(reg, "Hexer", "Pending");
        var opened = Form(reg) with { CharacterType = "Krieger" };
        app.Accept("Willkommen");
        app.IsAdmitted = true;
        await db.SaveChangesAsync();

        // Die offene Seite kennt die Zulassung nicht und konnte nicht warnen
        Assert.Equal("changed", Json(await Portal().UpdateCharacter(opened, default)).GetProperty("code").GetString());
        Assert.Equal(("Hexer", "Accepted", "Willkommen"), (reg.CharacterType, app.Status, app.ReviewNote));
        Assert.True(app.IsAdmitted);
        Assert.Empty(db.RegistrationCharacterChanges);
        Assert.Equal(["Hexer"], Json(await Portal().GetCharacter(reg.Email, reg.CryptCode, default)).GetProperty("AdmittedTypes").EnumerateArray().Select(x => x.GetString()));

        // Auch eine zurückgenommene Zulassung gilt als neuer Stand, andere Bewerbungen und Zusagen stören nicht
        var withAdmission = Form(reg) with { CharacterName = "Neu" };
        app.IsAdmitted = false;
        await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await Portal().UpdateCharacter(withAdmission, default));
        var current = Form(reg) with { CharacterType = "Krieger" };
        AddApplication(reg, "Magier", "Pending");
        AddApplication(reg, "Magier", "Accepted");
        Assert.IsType<OkObjectResult>(await Portal().UpdateCharacter(current, default));
        // Mit offener Zulassung bleibt die Zusage beim Typwechsel
        Assert.Equal(("Krieger", "Accepted", "Willkommen"), (reg.CharacterType, app.Status, app.ReviewNote));
    }

    [Theory]
    [InlineData("Hexer", "Krieger")]
    [InlineData("Hexer", null)]
    [InlineData(null, "Krieger")]
    public async Task Admitted_application_without_type_counts_for_the_type_of_the_ticket(string? ticketType, string? newType)
    {
        var (_, reg) = Add(type: ticketType);
        var app = AddApplication(reg, "", "Accepted", admitted: true);
        Assert.Equal([ticketType ?? ""], Json(await Portal().GetCharacter(reg.Email, reg.CryptCode, default)).GetProperty("AdmittedTypes").EnumerateArray().Select(x => x.GetString()));
        await Portal().UpdateCharacter(Form(reg) with { CharacterName = "Neu" }, default);
        Assert.Equal("Accepted", app.Status);
        Assert.IsType<OkObjectResult>(await Portal().UpdateCharacter(Form(reg) with { CharacterType = newType }, default));
        Assert.Equal((newType, "Pending"), (reg.CharacterType, app.Status));
    }

    [Fact]
    public async Task Changing_back_to_the_admitted_type_keeps_the_admission()
    {
        var (_, reg) = Add(type: "Krieger");
        var app = AddApplication(reg, "Hexer", "Accepted", admitted: true);
        await Portal().UpdateCharacter(Form(reg) with { CharacterType = "Hexer" }, default);
        Assert.Equal(("Accepted", true), (app.Status, app.IsAdmitted));
        Assert.Equal(0, MailCount());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Pending", false)]
    [InlineData("Accepted", false)]
    [InlineData("Rejected", true)]
    public async Task Type_field_without_unlocking_only_works_after_a_rejection(string? status, bool allowed)
    {
        var (_, reg) = Add(enabled: false, type: "Hexer");
        if (status != null) AddApplication(reg, "Hexer", status);
        Assert.IsType(allowed ? typeof(OkObjectResult) : typeof(ConflictObjectResult),
            await Portal().UpdateCharacterType(new UpdateCharacterTypeRequest(reg.Email, reg.CryptCode, "Krieger"), default));
        Assert.Equal(allowed ? "Krieger" : "Hexer", reg.CharacterType);
        if (allowed)
        {
            Assert.IsType<BadRequestObjectResult>(await Portal().UpdateCharacterType(new UpdateCharacterTypeRequest(reg.Email, reg.CryptCode, "<b>x</b>"), default));
            Assert.Single(db.RegistrationCharacterChanges);
        }
    }

    // ── Ticketverwaltung ──

    [Fact]
    public async Task Marker_is_cleared_only_for_the_change_that_was_seen()
    {
        var (ev, reg) = Add();
        await Portal().UpdateCharacter(Form(reg) with { CharacterName = "Eins" }, default);
        var first = reg.CharacterChangedAt!.Value;
        reg.CharacterChangedAt = first.AddSeconds(5);
        await db.SaveChangesAsync();

        Assert.IsType<ConflictObjectResult>(await Staff().MarkCharacterChangeSeen(ev.Slug, reg.Id, new CharacterSeenRequest(first), default));
        Assert.NotNull(reg.CharacterChangedAt);
        Assert.IsType<NoContentResult>(await Staff().MarkCharacterChangeSeen(ev.Slug, reg.Id, new CharacterSeenRequest(first.AddSeconds(5)), default));
        Assert.Null(reg.CharacterChangedAt);
        Assert.Single(Json(await Staff().GetCharacterHistory(ev.Slug, reg.Id, default)).EnumerateArray());
        Assert.IsType<NotFoundResult>(await Staff().GetCharacterHistory("andere", reg.Id, default));
    }

    [Fact]
    public async Task Changes_by_the_orga_are_in_the_history_without_marker()
    {
        var (ev, reg) = Add();
        await Staff().UpdateCharacterType(ev.Slug, reg.Id, new CharacterTypeRequest("Magier"), default);
        var row = db.RegistrationCharacterChanges.Single();
        Assert.Equal((false, "type", "Krieger", "Magier"), (row.ByParticipant, row.Field, row.OldValue, row.NewValue));
        Assert.False(string.IsNullOrEmpty(row.ChangedBy));
        Assert.Null(reg.CharacterChangedAt);

        await Staff().SetCharacterEdit(ev.Slug, reg.Id, new CharacterEditRequest(false), default);
        Assert.Equal("locked", CharacterEditing.For(ev, reg, DateTime.UtcNow).Reason);
        Assert.IsType<NotFoundResult>(await Staff().SetCharacterEdit("andere", reg.Id, new CharacterEditRequest(true), default));
    }

    // ── Infomails ──

    private string Mail(string html, Event ev, Registration reg, bool showCode = true) =>
        InfomailRenderer.SubstituteVariables(html, new InfomailContext(reg, ev, null, [], null, null, "https://con.example"), showCode);

    [Fact]
    public void Infomail_buttons_link_to_the_ticket_and_only_show_editing_when_open()
    {
        var (ev, reg) = Add();
        (reg.Email, reg.CryptCode) = ("a+b@example.com", "ABC");
        Assert.Contains("href=\"https://con.example/meine-buchung?email=a%2bb%40example.com&amp;code=ABC\"", Mail("{{ticket_button}}", ev, reg));
        Assert.Contains("href=\"https://con.example/charakter-anpassen?email=a%2bb%40example.com&amp;code=ABC\"", Mail("{{charakter_button}}", ev, reg));
        Assert.Equal("https://con.example/meine-buchung?email=a%2bb%40example.com&amp;code=ABC", Mail("{{ticket_link}}", ev, reg));

        reg.CharacterEditOverride = false;
        Assert.Equal("[][]", Mail("[{{charakter_button}}][{{charakter_link}}]", ev, reg));
    }

    [Fact]
    public void Infomail_links_never_leak_the_code_and_are_not_filled_from_names()
    {
        var (ev, reg) = Add();
        reg.CharacterName = "{{ticket_link}}";
        var html = Mail("{{ticket_button}}{{ticket_link}}{{charakter_button}}{{charakter_link}}", ev, reg, showCode: false);
        Assert.DoesNotContain(reg.CryptCode, html);
        Assert.DoesNotContain("mia", html);
        Assert.Equal("{{ticket_link}}", Mail("{{charakter_name}}", ev, reg));
        Assert.Equal("Hallo Mia", InfomailRenderer.Subject("Hallo {{vorname}} {{ticket_button}}", h => Mail(h, ev, reg)));
    }

    // ── Veranstaltung kopieren, Seiten duplizieren ──

    [Fact]
    public async Task Copied_event_keeps_the_position_of_its_content_blocks()
    {
        var content = new EventContent { Id = Guid.NewGuid(), Title = "Hinweis", Body = "<p>x</p>" };
        var (ev, _) = Add(setup: e =>
        {
            e.Contents.Add(content);
            e.CharacterEditUntil = new DateOnly(2027, 1, 1);
            e.PageSectionsJson = $$"""[{"key":"content:{{content.Id}}","sortOrder":0},{"key":"description","sortOrder":1}]""";
        });
        var ctrl = new EventsController(db, outbox, templates, Config, Substitute.For<LarpArt.Application.IPermissionService>())
            { ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } };
        await ctrl.Duplicate(ev.Id, default);

        var copy = await db.Events.Include(e => e.Contents).SingleAsync(e => e.Id != ev.Id);
        Assert.Contains($"content:{copy.Contents.Single().Id}", copy.PageSectionsJson);
        Assert.DoesNotContain(content.Id.ToString(), copy.PageSectionsJson);
        Assert.Equal((true, new DateOnly(2027, 1, 1)), (copy.CharacterEditEnabled, copy.CharacterEditUntil!.Value));
    }

    [Fact]
    public async Task Duplicated_page_is_a_hidden_draft_behind_the_original()
    {
        Page NewPage(string slug, int order, PageClass pageClass = PageClass.Main) => new()
        {
            Id = Guid.NewGuid(), Slug = slug, Title = slug, TitleEn = "en", Content = """[{"id":"1","type":"richtext","content":"<p>Text</p>"}]""", HeroImageUrl = "/uploads/a.jpg",
            PageClass = pageClass, SortOrder = order, IsPublished = true, ShowInNav = true, ShowInFooter = true, NavUrl = "/regeln",
        };
        var (regeln, team, home) = (NewPage("regeln", 0), NewPage("team", 1), NewPage("home", 0, PageClass.Home));
        db.Pages.AddRange(regeln, team, home);
        await db.SaveChangesAsync();
        var ctrl = new PagesController(db);

        var copy = Assert.IsType<Page>(Assert.IsType<OkObjectResult>(await ctrl.Duplicate(regeln.Id, default)).Value);
        Assert.Equal(("regeln-kopie", "regeln (Kopie)", "en (copy)"), (copy.Slug, copy.Title, copy.TitleEn));
        Assert.False(copy.IsPublished || copy.ShowInNav || copy.ShowInFooter);
        Assert.Null(copy.NavUrl);
        Assert.Contains("<p>Text</p>", JsonDocument.Parse(copy.Content!).RootElement[0].GetProperty("content").GetString());
        Assert.Equal("/uploads/a.jpg", copy.HeroImageUrl);
        Assert.Equal((0, 1, 2), (regeln.SortOrder, copy.SortOrder, team.SortOrder));
        Assert.True(regeln.IsPublished && regeln.ShowInNav);

        Assert.Equal("regeln-kopie-2", Assert.IsType<Page>(Assert.IsType<OkObjectResult>(await ctrl.Duplicate(regeln.Id, default)).Value).Slug);

        var homeCopy = Assert.IsType<Page>(Assert.IsType<OkObjectResult>(await ctrl.Duplicate(home.Id, default)).Value);
        Assert.Equal((PageClass.Main, PageClass.Home), (homeCopy.PageClass, home.PageClass));
        Assert.Equal(db.Pages.Where(p => p.PageClass == PageClass.Main).Max(p => p.SortOrder), homeCopy.SortOrder);
        Assert.IsType<NotFoundResult>(await ctrl.Duplicate(Guid.NewGuid(), default));
    }
}
