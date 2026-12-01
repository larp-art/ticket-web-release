using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Zusatzbuchungen über "Meine Buchung" stornieren: nach der Storno-Staffel des Tickets kostenfrei, mit der Gebühr
/// der Stufe "gegen Gebühr" oder ab "nur Übertragung" ohne Erstattung (der Preis bleibt als eigene Preiszeile fällig).</summary>
public class AddonCancellationTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    static CancellationLimit Days(int n) => new() { Value = n, Unit = CancellationUnits.Days };
    static CancellationStage Stage(CancellationLimit? after = null) => new() { Enabled = true, AfterPurchase = after };

    // gekauft vor 3 Tagen: kostenfrei bis Ende des Kauftags, Gebühr bzw. Übertragung danach
    static CancellationPolicy FreeNow => new() { Free = Stage(Days(14)), Fee = Stage(), FeeValue = 50 };
    static CancellationPolicy FeeNow => new() { Free = Stage(Days(0)), Fee = Stage(), Transfer = Stage(), FeeValue = 50 };
    static CancellationPolicy TransferNow => new() { Free = Stage(Days(0)), Fee = Stage(Days(1)), Transfer = Stage(), FeeValue = 50 };

    private TicketPortalController Controller()
    {
        var mail = Substitute.For<IEmailService>();
        return new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, new EmailOutboxService(db, mail),
            Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
    }

    // Ticket 80 €, Zusatzbuchung "Frühstück" 20 € (bei der Anmeldung gewählt oder nachgebucht)
    private async Task<(Registration reg, Event ev, EventAdditionalBooking addon)> SeedAsync(CancellationPolicy? policy,
        string? selfServiceStatus = null, string status = "Paid", string mode = AddonCancellationModes.AsTicket, string? terms = null)
    {
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), CancellationPolicyJson = policy?.ToJson(), EmailFrom = "orga@example.com" });
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true,
            StartDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(60), DateTimeKind.Utc),
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80 };
        var addon = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Frühstück", Price = 20, IsAvailableForSelfService = true,
            CancellationMode = mode, CancellationTerms = terms };
        ev.ParticipantCategories.Add(cat);
        ev.AdditionalBookings.Add(addon);
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = "max@example.com",
            ParticipantCategoryId = cat.Id, CryptCode = "TESTCODE", Status = status, PaidAmount = 100,
            CreatedAt = DateTime.UtcNow.AddDays(-3),
            AdditionalBookingIdsJson = selfServiceStatus == null ? JsonSerializer.Serialize(new List<Guid> { addon.Id }) : null,
        };
        db.Registrations.Add(reg);
        if (selfServiceStatus != null)
            db.RegistrationAddons.Add(new RegistrationAddon
            {
                Id = Guid.NewGuid(), RegistrationId = reg.Id, AdditionalBookingId = addon.Id, Status = selfServiceStatus,
                WaitlistPosition = selfServiceStatus == "Waitlisted" ? 1 : null,
            });
        await db.SaveChangesAsync();
        return (reg, ev, addon);
    }

    private Task<IActionResult> CancelAsync(Guid addonId, string? expectedPhase = null) =>
        Controller().CancelAddon(addonId, "max@example.com", "TESTCODE", CancellationToken.None, expectedPhase);

    private async Task<(Registration reg, decimal total, List<PriceItem> items)> ReloadAsync(Guid regId, Event ev)
    {
        var reg = await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == regId);
        var selfService = await db.RegistrationAddons.Where(a => a.RegistrationId == regId && a.Status == "Booked").Select(a => a.AdditionalBookingId).ToListAsync();
        var items = RegistrationPricing.BuildPriceItems(reg, ev, selfService);
        return (reg, items.Sum(i => i.Price), items);
    }

    static string Json(object? value) => JsonSerializer.Serialize(value);

    [Fact]
    public async Task Free_stage_cancels_without_fee()
    {
        var (reg, ev, addon) = await SeedAsync(FreeNow);
        Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id, CancellationPhases.Free));
        var (after, total, _) = await ReloadAsync(reg.Id, ev);
        Assert.Null(after.AddonCancellationFee);
        Assert.Equal(80, total);
    }

    [Fact]
    public async Task No_policy_cancels_without_fee()
    {
        var (reg, ev, addon) = await SeedAsync(null, selfServiceStatus: "Booked");
        Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id));
        Assert.Equal(80, (await ReloadAsync(reg.Id, ev)).total);
    }

    [Fact]
    public async Task Fee_stage_keeps_the_stage_fee_as_own_price_line()
    {
        var (reg, ev, addon) = await SeedAsync(FeeNow, selfServiceStatus: "Booked");
        var ok = Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id, CancellationPhases.Fee));
        Assert.Contains("\"fee\":10", Json(ok.Value));

        var (after, total, items) = await ReloadAsync(reg.Id, ev);
        Assert.Equal(10, after.AddonCancellationFee);
        Assert.Equal(90, total);
        Assert.Contains(items, i => i.Name == RegistrationPricing.AddonCancellationItemName && i.Price == 10);
        Assert.Empty(db.RegistrationAddons);
    }

    [Fact]
    public async Task Transfer_stage_allows_cancel_but_without_refund()
    {
        var (reg, ev, addon) = await SeedAsync(TransferNow);
        Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id, CancellationPhases.Transfer));

        var (after, total, _) = await ReloadAsync(reg.Id, ev);
        Assert.Null(after.AdditionalBookingIdsJson);   // Platz ist frei
        Assert.Equal(20, after.AddonCancellationFee);
        Assert.Equal(100, total);                      // Endpreis unverändert, also keine Erstattung
    }

    [Fact]
    public async Task Fees_add_up_over_several_addons()
    {
        var (reg, ev, addon) = await SeedAsync(TransferNow);
        var second = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Bettwäsche", Price = 5, IsAvailableForSelfService = true };
        db.EventAdditionalBookings.Add(second);
        db.RegistrationAddons.Add(new RegistrationAddon { Id = Guid.NewGuid(), RegistrationId = reg.Id, AdditionalBookingId = second.Id, Status = "Booked" });
        await db.SaveChangesAsync();

        Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id));
        Assert.IsType<OkObjectResult>(await CancelAsync(second.Id));
        Assert.Equal(25, (await db.Registrations.AsNoTracking().SingleAsync()).AddonCancellationFee);
    }

    [Fact]
    public async Task Waitlist_entry_is_always_free()
    {
        var (reg, _, addon) = await SeedAsync(TransferNow, selfServiceStatus: "Waitlisted");
        Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id));
        Assert.Null((await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == reg.Id)).AddonCancellationFee);
    }

    [Fact]
    public async Task Unconfirmed_ticket_is_always_free()
    {
        var (reg, _, addon) = await SeedAsync(TransferNow, status: "Pending");
        Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id));
        Assert.Null((await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == reg.Id)).AddonCancellationFee);
    }

    [Fact]
    public async Task Changed_phase_is_rejected_and_nothing_changes()
    {
        var (reg, _, addon) = await SeedAsync(TransferNow);
        var conflict = Assert.IsType<ConflictObjectResult>(await CancelAsync(addon.Id, CancellationPhases.Free));
        Assert.Contains("phase_changed", Json(conflict.Value));
        var after = await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == reg.Id);
        Assert.NotNull(after.AdditionalBookingIdsJson);
        Assert.Null(after.AddonCancellationFee);
    }

    [Fact]
    public async Task Addon_list_shows_phase_and_fee_before_cancelling()
    {
        await SeedAsync(FeeNow, selfServiceStatus: "Booked");
        var ok = Assert.IsType<OkObjectResult>(await Controller().GetAvailableAddons("max@example.com", "TESTCODE", CancellationToken.None));
        var json = Json(ok.Value);
        Assert.Contains("\"CancelPhase\":\"Fee\"", json);
        Assert.Contains("\"CancelFee\":10", json);
    }

    [Fact]
    public void Ticket_fee_is_not_charged_twice_on_the_retained_addon_fee()
    {
        var reg = new Registration { AddonCancellationFee = 10 };
        // Ticket 80 € + 10 € fällige Zusatzbuchungs-Gebühr, 50 %: 40 € aufs Ticket, die 10 € bleiben
        Assert.Equal(50, TicketPortalController.TicketCancellationFee(new CancellationPolicy { Fee = Stage(), FeeValue = 50 }, reg, 90));
    }

    [Fact]
    public async Task Transfer_takes_the_retained_fee_along()
    {
        var from = new Registration { Id = Guid.NewGuid(), AddonCancellationFee = 20 };
        var to = new Registration { Id = Guid.NewGuid() };
        await TicketTransfers.MoveAddonsAsync(db, from, to, CancellationToken.None);
        Assert.Equal(20, to.AddonCancellationFee);
    }

    // ── Storno-Art je Zusatzbuchung ──────────────────────────────────────

    [Fact]
    public async Task Always_cancellable_is_free_even_in_transfer_stage()
    {
        var (reg, ev, addon) = await SeedAsync(TransferNow, mode: AddonCancellationModes.Always);
        Assert.IsType<OkObjectResult>(await CancelAsync(addon.Id, CancellationPhases.Transfer));
        var (after, total, _) = await ReloadAsync(reg.Id, ev);
        Assert.Null(after.AddonCancellationFee);
        Assert.Equal(80, total);
    }

    [Theory]
    [InlineData(AddonCancellationModes.Never)]
    [InlineData(AddonCancellationModes.Special)]
    public async Task Never_and_special_cannot_be_cancelled_by_participants(string mode)
    {
        var (reg, _, addon) = await SeedAsync(FreeNow, mode: mode, terms: "Bis 4 Wochen vorher per Mail an die Orga.");
        var conflict = Assert.IsType<ConflictObjectResult>(await CancelAsync(addon.Id));
        Assert.Contains("addon_not_cancellable", Json(conflict.Value));
        var after = await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == reg.Id);
        Assert.NotNull(after.AdditionalBookingIdsJson);   // bleibt gebucht
        Assert.Null(after.AddonCancellationFee);
    }

    [Fact]
    public async Task Waitlist_entry_can_always_be_left_even_if_not_cancellable()
    {
        await SeedAsync(TransferNow, selfServiceStatus: "Waitlisted", mode: AddonCancellationModes.Never);
        Assert.IsType<OkObjectResult>(await CancelAsync(db.EventAdditionalBookings.Single().Id));
        Assert.Empty(db.RegistrationAddons);
    }

    [Fact]
    public async Task Addon_list_shows_mode_terms_and_whether_cancellable()
    {
        await SeedAsync(FreeNow, selfServiceStatus: "Booked", mode: AddonCancellationModes.Special, terms: "Nur bis Juni.");
        var ok = Assert.IsType<OkObjectResult>(await Controller().GetAvailableAddons("max@example.com", "TESTCODE", CancellationToken.None));
        var json = Json(ok.Value);
        Assert.Contains("\"CancelMode\":\"Special\"", json);
        Assert.Contains("\"CancelTerms\":\"Nur bis Juni.\"", json);
        Assert.Contains("\"CanCancel\":false", json);
    }

    [Fact]
    public void Editor_validation_needs_terms_for_special_and_known_modes()
    {
        static UpdateEventDetailRequest With(params AdditionalBookingRequest[] bookings) =>
            JsonSerializer.Deserialize<UpdateEventDetailRequest>(
                """{"title":"Con","slug":"con","minAge":0,"participantCategories":[],"additionalBookings":[],"discountOptions":[]}""",
                new JsonSerializerOptions(JsonSerializerDefaults.Web))! with { AdditionalBookings = [.. bookings] };

        Assert.Null(EventsController.AddonCancellationProblem(With(new AdditionalBookingRequest(null, "Frühstück", 5, null))));
        Assert.Null(EventsController.AddonCancellationProblem(With(new AdditionalBookingRequest(null, "Frühstück", 5, null, CancellationMode: "Never"))));
        Assert.Contains("eintragen", EventsController.AddonCancellationProblem(With(new AdditionalBookingRequest(null, "Frühstück", 5, null, CancellationMode: "Special", CancellationTerms: "  "))));
        Assert.Contains("unbekannte", EventsController.AddonCancellationProblem(With(new AdditionalBookingRequest(null, "Frühstück", 5, null, CancellationMode: "Sometimes"))));
        Assert.Contains("zu lang", EventsController.AddonCancellationProblem(With(new AdditionalBookingRequest(null, "Frühstück", 5, null, CancellationMode: "Special", CancellationTerms: new string('x', 2001)))));
    }
}
