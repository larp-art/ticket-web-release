using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Rabattcodes: Option nur per Code freischaltbar, Code nie in der öffentlichen Antwort, Einlöse-Grenzen, 100 % Rabatt
public class DiscountCodeTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);

    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (Event ev, EventParticipantCategory sc, EventDiscountOption open, EventDiscountOption helper) Seed(AppDbContext db, int? max = null, DateTime? validUntil = null)
    {
        // Veranstaltung immer in der Zukunft (Anmeldungen nach Veranstaltungsende lehnt der Server ab)
        var ev = new Event { Id = Guid.NewGuid(), Title = "Con", Slug = "con", IsPublished = true,
            StartDate = DateTime.UtcNow.Date.AddDays(30), EndDate = DateTime.UtcNow.Date.AddDays(32) };
        var sc = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 80m };
        var open = new EventDiscountOption { Id = Guid.NewGuid(), EventId = ev.Id, Label = "Verein", Amount = 10m, SortOrder = 0 };
        // Helfer: kostenlos, nur für Ticketart SC (Betrag je Ticketart = Ticketpreis)
        var helper = new EventDiscountOption
        {
            Id = Guid.NewGuid(), EventId = ev.Id, Label = "Helfer", PerCategory = true, SortOrder = 1,
            CategoryAmountsJson = JsonSerializer.Serialize(new Dictionary<Guid, decimal> { [sc.Id] = 80m }),
            Code = "HELFER24", MaxRedemptions = max, CodeValidUntil = validUntil,
        };
        db.Events.Add(ev);
        db.EventParticipantCategories.Add(sc);
        db.EventDiscountOptions.AddRange(open, helper);
        db.SaveChanges();
        return (ev, sc, open, helper);
    }

    private static Registration Redeemed(AppDbContext db, Event ev, EventDiscountOption option, string status = "Confirmed", bool deleted = false)
    {
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "A", LastName = "B", Email = $"{Guid.NewGuid():N}@x.de", Status = status, IsDeleted = deleted,
            CryptCode = Guid.NewGuid().ToString("N"),
        };
        db.Registrations.Add(reg);
        db.RegistrationDiscounts.Add(new RegistrationDiscount { Id = Guid.NewGuid(), RegistrationId = reg.Id, DiscountOptionId = option.Id, Label = option.Label, Amount = 80m, Code = option.Code });
        db.SaveChanges();
        return reg;
    }

    private static EventsController Events(AppDbContext db) =>
        new(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IConfiguration>(), Substitute.For<IPermissionService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static string Json(IActionResult result) => JsonSerializer.Serialize(((ObjectResult)result).Value);

    // ── Code-Prüfung ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("HELFER24")]
    [InlineData("helfer24")]
    [InlineData("  Helfer24 ")]
    public void Code_ignores_case_and_outer_spaces(string input)
    {
        var option = new EventDiscountOption { Code = "HELFER24" };
        Assert.Same(option, DiscountRules.FindByCode([new EventDiscountOption(), option], input));
    }

    [Theory]
    [InlineData("HELFER25")]
    [InlineData("HELFER 24")]
    [InlineData("")]
    [InlineData(null)]
    public void Wrong_or_empty_code_finds_nothing(string? input)
    {
        // Optionen ohne Code dürfen auch mit leerer Eingabe nicht "gefunden" werden
        Assert.Null(DiscountRules.FindByCode([new EventDiscountOption(), new EventDiscountOption { Code = "HELFER24" }], input));
    }

    [Fact]
    public void Code_is_valid_through_the_last_day_in_german_time()
    {
        var option = new EventDiscountOption { Code = "X", CodeValidUntil = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc) };
        Assert.Null(DiscountRules.CodeProblem(option, 0, new DateTime(2026, 6, 15, 21, 0, 0, DateTimeKind.Utc)));   // 23 Uhr in Berlin
        Assert.Equal(DiscountRules.CodeExpired, DiscountRules.CodeProblem(option, 0, new DateTime(2026, 6, 15, 22, 30, 0, DateTimeKind.Utc)));   // 0:30 Uhr am 16.
    }

    [Fact]
    public void Code_is_used_up_at_max_redemptions()
    {
        var option = new EventDiscountOption { Code = "X", MaxRedemptions = 2 };
        Assert.Null(DiscountRules.CodeProblem(option, 1, Now));
        Assert.Equal(DiscountRules.CodeUsedUp, DiscountRules.CodeProblem(option, 2, Now));
        Assert.Null(DiscountRules.CodeProblem(new EventDiscountOption { Code = "X" }, 500, Now));   // ohne Grenze
    }

    [Fact]
    public async Task Redemptions_count_only_active_registrations()
    {
        using var db = CreateDb();
        var (ev, _, open, helper) = Seed(db);
        Redeemed(db, ev, helper);
        Redeemed(db, ev, helper, "Waitlisted");
        Redeemed(db, ev, helper, "Cancelled");
        Redeemed(db, ev, helper, "Transferred");
        Redeemed(db, ev, helper, deleted: true);
        Redeemed(db, ev, open);

        Assert.Equal(2, await DiscountRules.RedemptionCountAsync(db, ev.Id, helper.Id, default));
        var counts = await DiscountRules.RedemptionCountsAsync(db, ev.Id, default);
        Assert.Equal(2, counts[helper.Id]);
        Assert.Equal(1, counts[open.Id]);
    }

    // ── Endpunkte ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Public_event_hides_code_options_and_codes()
    {
        using var db = CreateDb();
        var (_, _, open, helper) = Seed(db);

        var json = Json(await Events(db).GetBySlug("con", Substitute.For<IAuthorizationService>(), null!, default));

        Assert.Contains(open.Id.ToString(), json);
        Assert.DoesNotContain(helper.Id.ToString(), json);
        Assert.DoesNotContain("HELFER24", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"HasDiscountCodes\":true", json);
    }

    // Ort, Inhaltsbereiche und alte Ticketarten verweisen in der Datenbank zurück auf die Veranstaltung. Als ganze Entitäten in der
    // Antwort brächten sie alle Rabattoptionen samt Codes mit. JSON-Optionen wie in Program.cs.
    [Fact]
    public async Task Public_event_with_location_contents_and_ticket_types_hides_codes()
    {
        using var db = CreateDb();
        var (ev, _, _, helper) = Seed(db);
        ev.ModuleConfigJson = """{"additionalContent":true}""";
        ev.CreatedByUserId = Guid.NewGuid();
        var place = new Location { Id = Guid.NewGuid(), Name = "Burg", Address = "Burgweg 1", What3Words = "gelb.haus.baum", PulledSnapshotJson = "INTERN" };
        db.Locations.Add(place);
        ev.LocationId = place.Id;
        db.EventContents.Add(new EventContent { Id = Guid.NewGuid(), EventId = ev.Id, Title = "Anreise", Body = "<p>Mit der Bahn</p>" });
        db.EventContents.Add(new EventContent { Id = Guid.NewGuid(), EventId = ev.Id, Title = "Entwurf", Body = "GEHEIM", IsPublished = false });
        db.TicketTypes.Add(new TicketType { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Alt" });
        db.SaveChanges();
        db.ChangeTracker.Clear();

        var result = (ObjectResult)await Events(db).GetBySlug("con", Substitute.For<IAuthorizationService>(), null!, default);
        var json = JsonSerializer.Serialize(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
        });

        Assert.DoesNotContain("HELFER24", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(helper.Id.ToString(), json);
        Assert.DoesNotContain("INTERN", json);
        Assert.DoesNotContain("GEHEIM", json);
        Assert.DoesNotContain(ev.CreatedByUserId.ToString()!, json);

        // Was die Seite anzeigt, bleibt
        using var doc = JsonDocument.Parse(json);
        var location = doc.RootElement.GetProperty("location");
        Assert.Equal("Burg", location.GetProperty("name").GetString());
        Assert.Equal("Burgweg 1", location.GetProperty("address").GetString());
        Assert.Equal("gelb.haus.baum", location.GetProperty("what3Words").GetString());
        var content = Assert.Single(doc.RootElement.GetProperty("contents").EnumerateArray());
        Assert.Equal("Anreise", content.GetProperty("title").GetString());
        Assert.Equal("<p>Mit der Bahn</p>", content.GetProperty("body").GetString());
    }

    [Fact]
    public async Task Check_unlocks_only_the_matching_option_without_its_code()
    {
        using var db = CreateDb();
        var (_, _, open, helper) = Seed(db);

        var result = await Events(db).CheckDiscountCode("con", new DiscountCodeCheckRequest(" helfer24"), Substitute.For<IAuthorizationService>(), null!, default);

        var json = Json(Assert.IsType<OkObjectResult>(result));
        Assert.Contains(helper.Id.ToString(), json);
        Assert.DoesNotContain(open.Id.ToString(), json);
        Assert.DoesNotContain("HELFER24", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Check_rejects_wrong_expired_and_used_up_codes()
    {
        using var db = CreateDb();
        Seed(db);
        Assert.IsType<NotFoundObjectResult>(await Events(db).CheckDiscountCode("con", new DiscountCodeCheckRequest("FALSCH"), Substitute.For<IAuthorizationService>(), null!, default));

        using var expiredDb = CreateDb();
        Seed(expiredDb, validUntil: DateTime.UtcNow.Date.AddDays(-2));
        var expired = await Events(expiredDb).CheckDiscountCode("con", new DiscountCodeCheckRequest("HELFER24"), Substitute.For<IAuthorizationService>(), null!, default);
        Assert.Contains(DiscountRules.CodeExpired, Json(Assert.IsType<BadRequestObjectResult>(expired)));

        using var usedDb = CreateDb();
        var (ev, _, _, helper) = Seed(usedDb, max: 1);
        Redeemed(usedDb, ev, helper);
        var usedUp = await Events(usedDb).CheckDiscountCode("con", new DiscountCodeCheckRequest("HELFER24"), Substitute.For<IAuthorizationService>(), null!, default);
        Assert.Contains(DiscountRules.CodeUsedUp, Json(Assert.IsType<BadRequestObjectResult>(usedUp)));
    }

    [Fact]
    public void Duplicate_codes_in_one_event_are_rejected()
    {
        var request = JsonSerializer.Deserialize<UpdateEventDetailRequest>(
            """{"title":"Con","slug":"con","participantCategories":[],"additionalBookings":[],"discountOptions":[{"label":"A","code":"helfer"},{"label":"B","code":" HELFER "}]}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Contains("mehrfach", EventsController.DiscountCodeProblem(request));
        Assert.Null(EventsController.DiscountCodeProblem(request with { DiscountOptions = [request.DiscountOptions![0]] }));
    }

    // ── Anmeldung ────────────────────────────────────────────────────────────

    private static RegistrationsController Registrations(AppDbContext db, IPermissionService? permissions = null)
    {
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        return new RegistrationsController(db, config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
            permissions ?? Substitute.For<IPermissionService>(), Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static RegistrationRequest Request(EventParticipantCategory category, EventDiscountOption option, string? code) => new()
    {
        FirstName = "Hanna", LastName = "Helfer", Email = $"{Guid.NewGuid():N}@example.com", Address = "Weg 1",
        BirthDate = new DateTime(1990, 1, 1), ParticipantCategoryId = category.Id, AgbAccepted = true,
        DiscountOptionIds = [option.Id], DiscountCode = code,
    };

    [Fact]
    public async Task Registration_with_helper_code_is_free_and_records_the_code()
    {
        using var db = CreateDb();
        var (ev, sc, _, helper) = Seed(db, max: 1);

        var result = await Registrations(db).Register("con", Request(sc, helper, "helfer24"), null!, default);

        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        var reg = await db.Registrations.Include(r => r.Discounts).SingleAsync();
        Assert.Equal("HELFER24", Assert.Single(reg.Discounts).Code);
        var loaded = await db.Events.Include(e => e.ParticipantCategories).Include(e => e.AdditionalBookings).SingleAsync(e => e.Id == ev.Id);
        var items = RegistrationPricing.BuildPriceItems(reg, loaded);
        Assert.Equal(0m, items.Sum(i => i.Price));   // 100 %: Ticketpreis 80 € minus Rabatt 80 €
        Assert.Equal(-80m, items.Last().Price);
    }

    [Fact]
    public async Task Registration_rechecks_the_code()
    {
        using var db = CreateDb();
        var (ev, sc, _, helper) = Seed(db, max: 1);

        // Option ohne (richtigen) Code mitgeschickt
        Assert.IsType<BadRequestObjectResult>(await Registrations(db).Register("con", Request(sc, helper, null), null!, default));
        Assert.IsType<BadRequestObjectResult>(await Registrations(db).Register("con", Request(sc, helper, "FALSCH"), null!, default));

        // Aufgebraucht, sobald die erste Anmeldung den Code hat
        Redeemed(db, ev, helper);
        var usedUp = await Registrations(db).Register("con", Request(sc, helper, "HELFER24"), null!, default);
        Assert.Contains(DiscountRules.CodeUsedUp, Json(Assert.IsType<BadRequestObjectResult>(usedUp)));
        Assert.Equal(1, await db.Registrations.CountAsync());
    }

    [Fact]
    public async Task Registration_with_a_deleted_ticket_type_explains_what_to_do()
    {
        using var db = CreateDb();
        var (_, _, _, helper) = Seed(db);
        var result = await Registrations(db).Register("con", Request(new EventParticipantCategory { Id = Guid.NewGuid() }, helper, null), null!, default);
        // Das Formular liest nur { error }, ein reiner Text käme dort nicht an
        var body = JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Contains("Ticketart", body.GetProperty("error").GetString());
        Assert.Empty(await db.Registrations.ToListAsync());
    }

    [Theory]
    [InlineData(true, "Paid")]        // Helfer-Code: 0 € → Bestätigen setzt gleich "Bezahlt"
    [InlineData(false, "Confirmed")]  // normaler Preis: bleibt "Bestätigt"
    public async Task Confirming_a_free_ticket_marks_it_paid(bool free, string expected)
    {
        using var db = CreateDb();
        var (ev, sc, open, helper) = Seed(db);
        var reg = Redeemed(db, ev, free ? helper : open, "Pending");
        reg.ParticipantCategoryId = sc.Id;
        if (!free) db.RegistrationDiscounts.RemoveRange(db.RegistrationDiscounts);
        RegistrationPricing.SyncDiscountTotal(reg, free ? [new RegistrationDiscount { Label = "Helfer", Amount = 80m }] : []);
        db.SaveChanges();
        var permissions = Substitute.For<IPermissionService>();
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(true);

        Assert.IsType<NoContentResult>(await Registrations(db, permissions).UpdateStatus("con", reg.Id, new StatusRequest("Confirmed", null), default));

        var saved = await db.Registrations.SingleAsync(r => r.Id == reg.Id);
        Assert.Equal(expected, saved.Status);
        Assert.NotNull(saved.ConfirmedAt);
        Assert.Equal(free ? 0m : null, saved.PaidAmount);
    }

    [Fact]
    public void Discount_above_the_price_is_capped_at_zero()
    {
        // "Für alle Ticketarten" mit großem Betrag: Endpreis 0 €, nie negativ (auch Zusatzbuchungen sind dann frei)
        var category = new EventParticipantCategory { Id = Guid.NewGuid(), Price = 80m };
        var meal = new EventAdditionalBooking { Id = Guid.NewGuid(), Name = "Essen", Price = 20m };
        var ev = new Event { ParticipantCategories = [category], AdditionalBookings = [meal] };
        var reg = new Registration { ParticipantCategoryId = category.Id, AdditionalBookingIdsJson = JsonSerializer.Serialize(new[] { meal.Id }) };
        RegistrationPricing.SyncDiscountTotal(reg, [new RegistrationDiscount { Label = "Helfer", Amount = 9999m }]);

        var items = RegistrationPricing.BuildPriceItems(reg, ev);
        Assert.Equal(0m, items.Sum(i => i.Price));
        Assert.Equal(-100m, items.Last().Price);
    }
}
