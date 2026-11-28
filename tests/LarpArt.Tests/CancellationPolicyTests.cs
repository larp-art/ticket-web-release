using System.Text.Json;
using LarpArt.Api.Controllers;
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

// Storno-Staffel: kostenfrei → gegen Gebühr → nur Übertragung → nur Orga. Stufenende nach Kauf und/oder vor Veranstaltung
// (das Frühere), Stufen in Reihenfolge, 24-Stunden-Regel, unbestätigte Tickets, Gebühr, Selbst-Storno und Übertragung.
public class CancellationPolicyTests
{
    static DateTime Utc(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    // Event.StartDate: Berliner Ortszeit, nur als UTC markiert (so speichert der Event-Editor)
    static Event Ev(int y, int m, int d, int h = 0) => new() { StartDate = new DateTime(y, m, d, h, 0, 0, DateTimeKind.Utc) };

    static Registration Reg(DateTime created, string status = "Confirmed") => new() { Status = status, CreatedAt = created };

    static CancellationLimit Days(int n) => new() { Value = n, Unit = CancellationUnits.Days };
    static CancellationLimit Weeks(int n) => new() { Value = n, Unit = CancellationUnits.Weeks };
    static CancellationLimit Months(int n) => new() { Value = n, Unit = CancellationUnits.Months };
    static CancellationStage Stage(CancellationLimit? after = null, CancellationLimit? before = null) =>
        new() { Enabled = true, AfterPurchase = after, BeforeEvent = before };
    static CancellationStage Off => new();

    static CancellationPolicy Policy(CancellationStage? free = null, CancellationStage? fee = null, CancellationStage? transfer = null,
        decimal feeValue = 50, string feeType = CancellationFeeTypes.Percent, bool grace = false) => new()
    {
        Free = free ?? Off, Fee = fee ?? Off, Transfer = transfer ?? Off, FeeType = feeType, FeeValue = feeValue, ShortNoticeGrace = grace,
    };

    static CancellationWindow Window(CancellationSchedule s, string phase) => Assert.Single(s.Windows, w => w.Phase == phase);

    // ── Ablauf je Ticket ─────────────────────────────────────────────────

    [Fact]
    public void NoPolicy_SelfCancelAnytime_NoTransfer()
    {
        var s = CancellationSchedules.Compute(null, Ev(2026, 7, 18), Reg(Utc(2026, 1, 1)));

        Assert.False(s.Configured);
        Assert.Equal(CancellationPhases.Open, s.PhaseAt(Utc(2030, 1, 1)));
        Assert.True(s.AllowsSelfCancel(Utc(2030, 1, 1)));
        Assert.False(s.AllowsTransfer(Utc(2026, 2, 1)));
    }

    [Fact]
    public void BeforeEvent_EndsAtEndOfBerlinDay_SummerTime()
    {
        var s = CancellationSchedules.Compute(Policy(free: Stage(before: Weeks(2))), Ev(2026, 7, 18, 18), Reg(Utc(2026, 1, 1)));

        // 04.07. 24:00 Sommerzeit (UTC+2) = 22:00 UTC
        Assert.Equal(Utc(2026, 7, 4, 22), Window(s, CancellationPhases.Free).EndsUtc);
        Assert.Equal(CancellationPhases.Free, s.PhaseAt(Utc(2026, 7, 4, 21, 59)));
        Assert.Equal(CancellationPhases.Closed, s.PhaseAt(Utc(2026, 7, 4, 22)));
    }

    [Fact]
    public void AfterPurchase_UsesBerlinDayOfPurchase_AcrossDstChange()
    {
        // Kauf 28.03. 23:30 UTC = 29.03. 01:30 Berlin (Umstellung auf Sommerzeit), 14 Tage → Ende 12.04. 24:00 = 22:00 UTC
        var s = CancellationSchedules.Compute(Policy(free: Stage(after: Days(14))), Ev(2026, 9, 1), Reg(Utc(2026, 3, 28, 23, 30)));

        Assert.Equal(Utc(2026, 4, 12, 22), Window(s, CancellationPhases.Free).EndsUtc);
    }

    [Theory]
    [InlineData(2027, 3, 31, 2027, 2, 28)]
    [InlineData(2028, 3, 31, 2028, 2, 29)]
    public void Months_AreCalendarBased(int y, int m, int d, int ey, int em, int ed)
    {
        var s = CancellationSchedules.Compute(Policy(free: Stage(before: Months(1))), Ev(y, m, d), Reg(Utc(y - 1, 1, 1)));

        Assert.Equal(CancellationSchedules.EndOfBerlinDayUtc(new DateOnly(ey, em, ed)), Window(s, CancellationPhases.Free).EndsUtc);
    }

    [Fact]
    public void AfterPurchaseAndBeforeEvent_WhicheverComesFirst()
    {
        var policy = Policy(free: Stage(after: Days(14), before: Weeks(8)));
        var ev = Ev(2026, 9, 1);

        // Früher Kauf: 14 Tage nach Kauf kommen zuerst
        var early = CancellationSchedules.Compute(policy, ev, Reg(Utc(2026, 1, 10, 12)));
        Assert.Equal(CancellationSchedules.EndOfBerlinDayUtc(new DateOnly(2026, 1, 24)), Window(early, CancellationPhases.Free).EndsUtc);

        // Später Kauf (01.07.): 8 Wochen vorher (07.07.) kommen vor den 14 Tagen (15.07.)
        var late = CancellationSchedules.Compute(policy, ev, Reg(Utc(2026, 7, 1, 12)));
        Assert.Equal(CancellationSchedules.EndOfBerlinDayUtc(new DateOnly(2026, 7, 7)), Window(late, CancellationPhases.Free).EndsUtc);
    }

    [Fact]
    public void FullStaffel_PhasesFollowEachOther_LastStageRunsUntilEventStart()
    {
        // 14 Tage kostenfrei, gegen Gebühr bis 4 Wochen vorher, Übertragung bis Veranstaltungsbeginn (18:00 Berlin = 16:00 UTC)
        var policy = Policy(free: Stage(after: Days(14)), fee: Stage(before: Weeks(4)), transfer: Stage());
        var s = CancellationSchedules.Compute(policy, Ev(2026, 9, 1, 18), Reg(Utc(2026, 3, 1, 10)));

        Assert.Equal(new[] { CancellationPhases.Free, CancellationPhases.Fee, CancellationPhases.Transfer }, s.Windows.Select(w => w.Phase));
        Assert.Equal(CancellationPhases.Free, s.PhaseAt(Utc(2026, 3, 10)));
        Assert.Equal(CancellationPhases.Fee, s.PhaseAt(Utc(2026, 6, 1)));
        Assert.Equal(CancellationPhases.Transfer, s.PhaseAt(Utc(2026, 8, 10)));
        Assert.Equal(Utc(2026, 9, 1, 16), Window(s, CancellationPhases.Transfer).EndsUtc);
        Assert.Equal(CancellationPhases.Closed, s.PhaseAt(Utc(2026, 9, 1, 16)));

        Assert.True(s.AllowsSelfCancel(Utc(2026, 6, 1)));
        Assert.False(s.AllowsSelfCancel(Utc(2026, 8, 10)));
        Assert.True(s.AllowsTransfer(Utc(2026, 3, 10)));   // Übertragung geht auch schon früher
        Assert.True(s.AllowsTransfer(Utc(2026, 8, 10)));
        Assert.False(s.AllowsTransfer(Utc(2026, 9, 2)));
    }

    [Fact]
    public void LaterStageEndingBeforeEarlier_IsDropped()
    {
        // kostenfrei bis 4 Wochen vorher, "gegen Gebühr" bis 8 Wochen vorher → Gebühr-Stufe entfällt
        var policy = Policy(free: Stage(before: Weeks(4)), fee: Stage(before: Weeks(8)), transfer: Stage(before: Days(1)));
        var s = CancellationSchedules.Compute(policy, Ev(2026, 9, 1), Reg(Utc(2026, 3, 1)));

        Assert.Equal(new[] { CancellationPhases.Free, CancellationPhases.Transfer }, s.Windows.Select(w => w.Phase));
        Assert.Equal(Window(s, CancellationPhases.Free).EndsUtc, Window(s, CancellationPhases.Transfer).StartsUtc);
    }

    [Fact]
    public void LateBooking_StartsDirectlyInLaterStage()
    {
        // Kauf 2 Wochen vor dem Event: kostenfrei (bis 8 Wochen vorher) und Gebühr (bis 4 Wochen vorher) sind schon vorbei
        var policy = Policy(free: Stage(before: Weeks(8)), fee: Stage(before: Weeks(4)), transfer: Stage());
        var s = CancellationSchedules.Compute(policy, Ev(2026, 9, 1), Reg(Utc(2026, 8, 18, 10)));

        Assert.Equal(new[] { CancellationPhases.Transfer }, s.Windows.Select(w => w.Phase));
        Assert.Equal(CancellationPhases.Transfer, s.PhaseAt(Utc(2026, 8, 18, 11)));
    }

    [Fact]
    public void ShortNoticeGrace_GivesLateBookings24HoursFree()
    {
        var policy = Policy(free: Stage(before: Weeks(8)), fee: Stage(before: Weeks(4)), transfer: Stage(), grace: true);
        var purchase = Utc(2026, 8, 18, 10);
        var s = CancellationSchedules.Compute(policy, Ev(2026, 9, 1), Reg(purchase));

        Assert.Equal(purchase.AddHours(24), Window(s, CancellationPhases.Free).EndsUtc);
        Assert.Equal(CancellationPhases.Free, s.PhaseAt(purchase.AddHours(23)));
        Assert.Equal(CancellationPhases.Transfer, s.PhaseAt(purchase.AddHours(25)));
    }

    [Fact]
    public void ShortNoticeGrace_EndsAtEventStart_AndWorksWithoutFreeStage()
    {
        // Kauf 3 Stunden vor Beginn (Event 18:00 Berlin = 16:00 UTC), keine kostenfreie Stufe eingestellt
        var policy = Policy(fee: Stage(), grace: true);
        var s = CancellationSchedules.Compute(policy, Ev(2026, 9, 1, 18), Reg(Utc(2026, 9, 1, 13)));

        Assert.Equal(Utc(2026, 9, 1, 16), Window(s, CancellationPhases.Free).EndsUtc);
        Assert.DoesNotContain(s.Windows, w => w.Phase == CancellationPhases.Fee);
    }

    [Fact]
    public void ShortNoticeGrace_DoesNotShortenLongerFreeStage()
    {
        var policy = Policy(free: Stage(after: Days(14)), grace: true);
        var s = CancellationSchedules.Compute(policy, Ev(2026, 9, 1), Reg(Utc(2026, 3, 1, 10)));

        Assert.Equal(CancellationSchedules.EndOfBerlinDayUtc(new DateOnly(2026, 3, 15)), Window(s, CancellationPhases.Free).EndsUtc);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Waitlisted")]
    public void UnconfirmedTickets_AreAlwaysFree(string status)
    {
        var policy = Policy(free: Stage(before: Weeks(8)), transfer: Stage());
        var s = CancellationSchedules.Compute(policy, Ev(2026, 9, 1), Reg(Utc(2026, 8, 20), status));

        Assert.Equal(CancellationPhases.Free, s.PhaseAt(Utc(2026, 8, 25)));
        Assert.True(s.AllowsSelfCancel(Utc(2026, 8, 25)));
    }

    [Fact]
    public void OnlyTransferStage_NoSelfCancel()
    {
        var s = CancellationSchedules.Compute(Policy(transfer: Stage(before: Days(1))), Ev(2026, 9, 1), Reg(Utc(2026, 3, 1)));

        Assert.False(s.AllowsSelfCancel(Utc(2026, 4, 1)));
        Assert.True(s.AllowsTransfer(Utc(2026, 4, 1)));
        Assert.False(s.AllowsTransfer(Utc(2026, 9, 1)));
    }

    [Fact]
    public void EventStartInDstGap_DoesNotThrow()
    {
        // 29.03.2026 02:30 gibt es in Berlin nicht
        var s = CancellationSchedules.Compute(Policy(transfer: Stage()), Ev(2026, 3, 29, 2), Reg(Utc(2026, 1, 1)));

        Assert.Single(s.Windows);
    }

    // ── Gebühr und Prüfung ───────────────────────────────────────────────

    [Theory]
    [InlineData(CancellationFeeTypes.Percent, 50, 80, 40)]
    [InlineData(CancellationFeeTypes.Percent, 33, 10, 3.30)]
    [InlineData(CancellationFeeTypes.Percent, 12.5, 0.99, 0.12)]
    [InlineData(CancellationFeeTypes.Fixed, 30, 80, 30)]
    [InlineData(CancellationFeeTypes.Fixed, 30, 20, 20)]    // nie mehr als der Preis
    [InlineData(CancellationFeeTypes.Fixed, 30, 0, 0)]
    public void FeeFor(string type, double value, double price, double expected)
    {
        var policy = Policy(feeType: type, feeValue: (decimal)value);

        Assert.Equal((decimal)expected, policy.FeeFor((decimal)price));
    }

    [Fact]
    public void Validate_RejectsBadValues()
    {
        Assert.Null(Policy(free: Stage(after: Days(14))).Validate());
        Assert.NotNull(Policy(feeValue: 101).Validate());
        Assert.NotNull(Policy(feeValue: -1, feeType: CancellationFeeTypes.Fixed).Validate());
        Assert.NotNull(Policy(free: Stage(after: new CancellationLimit { Value = 5, Unit = "Jahre" })).Validate());
        Assert.NotNull(Policy(free: Stage(before: Days(1000))).Validate());
        Assert.NotNull(new CancellationPolicy { FeeType = "Irgendwas" }.Validate());
    }

    [Fact]
    public void Json_RoundTrip_AndEventOverridesInstance()
    {
        var instance = Policy(free: Stage(after: Days(14)));
        var own = Policy(transfer: Stage(), feeValue: 10, feeType: CancellationFeeTypes.Fixed);
        var settings = new SiteSettings { CancellationPolicyJson = instance.ToJson() };

        var forEvent = CancellationPolicy.For(settings, new Event { CancellationPolicyJson = own.ToJson() });
        var fallback = CancellationPolicy.For(settings, new Event());

        Assert.True(forEvent!.Transfer.Enabled);
        Assert.Equal(CancellationFeeTypes.Fixed, forEvent.FeeType);
        Assert.Equal(14, fallback!.Free.AfterPurchase!.Value);
        Assert.Null(CancellationPolicy.Parse("kaputt"));
    }

    // ── Kennzeichen am Ticket ────────────────────────────────────────────

    [Fact]
    public void MarkSelfCancelled_StoresFee_ReactivationClearsMarks()
    {
        var reg = Reg(Utc(2026, 1, 1));
        reg.MarkSelfCancelled(free: false, fee: 40);
        Assert.True(reg.CancelledBySelf);
        Assert.False(reg.CancelledAsWithdrawal);
        Assert.Equal(40, reg.CancellationFee);

        reg.UpdateStatus("Confirmed");
        Assert.Null(reg.CancelledAt);
        Assert.False(reg.CancelledBySelf);
        Assert.Null(reg.CancellationFee);

        reg.MarkSelfCancelled(free: true, fee: 40);
        Assert.True(reg.CancelledAsWithdrawal);
        Assert.Null(reg.CancellationFee);   // kostenfrei: keine Gebühr
    }

    [Fact]
    public void UpdateStatus_SetsConfirmationAndPaymentTimestampsOnce()
    {
        var reg = Reg(Utc(2026, 1, 1), "Pending");
        reg.UpdateStatus("Confirmed");
        var confirmed = reg.ConfirmedAt;
        Assert.NotNull(confirmed);
        Assert.Null(reg.PaidAt);

        reg.UpdateStatus("Paid");
        Assert.Equal(confirmed, reg.ConfirmedAt);
        Assert.NotNull(reg.PaidAt);
    }

    // ── Meine Buchung: Storno und Übertragung ─────────────────────────────

    static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    static (TicketPortalController ctrl, IEmailService mail) Controller(AppDbContext db)
    {
        var mail = Substitute.For<IEmailService>();
        var ctrl = new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, new EmailOutboxService(db, mail),
            Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        return (ctrl, mail);
    }

    // Veranstaltung in 60 Tagen, Ticket 80 €, gekauft vor createdDaysAgo Tagen
    static async Task<Registration> Seed(AppDbContext db, CancellationPolicy? instance, CancellationPolicy? own = null,
        int createdDaysAgo = 1, decimal? paid = null, string status = "Confirmed")
    {
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), CancellationPolicyJson = instance?.ToJson(), EmailFrom = "orga@example.com" });
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true,
            StartDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(60), DateTimeKind.Utc), CancellationPolicyJson = own?.ToJson(),
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80 };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = "max@example.com",
            ParticipantCategoryId = cat.Id, CryptCode = "TESTCODE", Status = status, PaidAmount = paid,
            CreatedAt = DateTime.UtcNow.AddDays(-createdDaysAgo),
        };
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();
        return reg;
    }

    static Task<IActionResult> Cancel(TicketPortalController ctrl, string? expectedPhase = null) =>
        ctrl.UpdateBookingStatus(new UpdateBookingStatusRequest("max@example.com", "TESTCODE", "Cancelled", ExpectedPhase: expectedPhase), default);

    static Task<IActionResult> Transfer(TicketPortalController ctrl, string? name = "Erika Muster", string? email = "erika@example.com") =>
        ctrl.UpdateBookingStatus(new UpdateBookingStatusRequest("max@example.com", "TESTCODE", "Transferred", name, email), default);

    static string Json(object? value) => JsonSerializer.Serialize(value);

    [Fact]
    public async Task SelfCancel_InFreeStage_IsFree()
    {
        using var db = CreateDb();
        var reg = await Seed(db, Policy(free: Stage(after: Days(14)), fee: Stage()));

        Assert.IsType<OkObjectResult>(await Cancel(Controller(db).ctrl, CancellationPhases.Free));
        var updated = (await db.Registrations.FindAsync(reg.Id))!;
        Assert.Equal("Cancelled", updated.Status);
        Assert.True(updated.CancelledAsWithdrawal);
        Assert.Null(updated.CancellationFee);
    }

    [Fact]
    public async Task SelfCancel_InFeeStage_StoresFee()
    {
        using var db = CreateDb();
        var reg = await Seed(db, Policy(free: Stage(after: Days(14)), fee: Stage(), feeValue: 50), createdDaysAgo: 30);

        Assert.IsType<OkObjectResult>(await Cancel(Controller(db).ctrl));
        var updated = (await db.Registrations.FindAsync(reg.Id))!;
        Assert.False(updated.CancelledAsWithdrawal);
        Assert.Equal(40m, updated.CancellationFee);
    }

    [Fact]
    public async Task SelfCancel_InTransferStage_IsRejected_WithTransferHint()
    {
        using var db = CreateDb();
        var reg = await Seed(db, Policy(free: Stage(after: Days(14)), transfer: Stage()), createdDaysAgo: 30);

        var conflict = Assert.IsType<ConflictObjectResult>(await Cancel(Controller(db).ctrl));
        Assert.Contains("self_cancel_closed", Json(conflict.Value));
        Assert.Contains("Ersatzperson", Json(conflict.Value));
        Assert.Equal("Confirmed", (await db.Registrations.FindAsync(reg.Id))!.Status);
    }

    [Fact]
    public async Task SelfCancel_PhaseChangedSincePageLoad_IsRejected()
    {
        using var db = CreateDb();
        var reg = await Seed(db, Policy(free: Stage(after: Days(14)), fee: Stage()), createdDaysAgo: 30);

        var conflict = Assert.IsType<ConflictObjectResult>(await Cancel(Controller(db).ctrl, CancellationPhases.Free));
        Assert.Contains("phase_changed", Json(conflict.Value));
        Assert.Equal("Confirmed", (await db.Registrations.FindAsync(reg.Id))!.Status);
    }

    [Fact]
    public async Task EventPolicy_OverridesInstancePolicy()
    {
        using var db = CreateDb();
        // Instanz: immer kostenfrei; Veranstaltung: nur Übertragung
        var reg = await Seed(db, Policy(free: Stage()), own: Policy(transfer: Stage()));

        Assert.IsType<ConflictObjectResult>(await Cancel(Controller(db).ctrl));
        Assert.IsType<OkObjectResult>(await Transfer(Controller(db).ctrl));
    }

    [Fact]
    public async Task Transfer_Request_SendsLinkToReplacement_TicketStaysValid()
    {
        using var db = CreateDb();
        var reg = await Seed(db, Policy(free: Stage(after: Days(14)), transfer: Stage()), createdDaysAgo: 30);
        var (ctrl, mail) = Controller(db);

        Assert.IsType<OkObjectResult>(await Transfer(ctrl));
        var updated = (await db.Registrations.FindAsync(reg.Id))!;
        Assert.Equal("Confirmed", updated.Status);   // gilt weiter bis zur Übernahme
        Assert.Equal("Erika Muster", updated.TransferRequestName);
        Assert.Equal("erika@example.com", updated.TransferRequestEmail);
        Assert.NotNull(updated.TransferTokenHash);
        await mail.Received(1).SendAsync("erika@example.com", Arg.Any<string>(),
            Arg.Is<string>(html => html.Contains("/events/testcon/uebernahme#")), Arg.Any<CancellationToken>(), Arg.Any<Guid?>());
        // Im Postausgang steht die Mail ohne Link
        var logged = Assert.Single(db.EmailOutbox);
        Assert.Equal("TransferLink", logged.EmailType);
        Assert.DoesNotContain("uebernahme#", logged.HtmlBody);
    }

    [Fact]
    public async Task Transfer_WithoutTransferStage_IsRejected()
    {
        using var db = CreateDb();
        await Seed(db, Policy(free: Stage(), fee: Stage()));

        var conflict = Assert.IsType<ConflictObjectResult>(await Transfer(Controller(db).ctrl));
        Assert.Contains("transfer_closed", Json(conflict.Value));
    }

    [Fact]
    public async Task Transfer_WithoutPolicy_IsRejected()
    {
        using var db = CreateDb();
        await Seed(db, instance: null);

        Assert.IsType<ConflictObjectResult>(await Transfer(Controller(db).ctrl));
    }

    [Theory]
    [InlineData("", "erika@example.com")]
    [InlineData("Erika", "keine-mail")]
    [InlineData("Erika", null)]
    public async Task Transfer_NeedsNameAndValidEmail(string? name, string? email)
    {
        using var db = CreateDb();
        var reg = await Seed(db, Policy(transfer: Stage()));

        Assert.IsType<BadRequestObjectResult>(await Transfer(Controller(db).ctrl, name, email));
        Assert.Equal("Confirmed", (await db.Registrations.FindAsync(reg.Id))!.Status);
    }

    [Fact]
    public async Task MyBooking_ShowsPhaseFeeAndRefund()
    {
        using var db = CreateDb();
        // gekauft vor 30 Tagen, Event in 60 Tagen: kostenfrei vorbei, Gebühr bis 4 Wochen vorher läuft, danach Übertragung
        await Seed(db, Policy(free: Stage(after: Days(14)), fee: Stage(before: Weeks(4)), transfer: Stage(), feeValue: 25), createdDaysAgo: 30, paid: 80);

        var ok = Assert.IsType<OkObjectResult>(await Controller(db).ctrl.GetMyBooking("max@example.com", "TESTCODE", default));
        var c = JsonDocument.Parse(Json(ok.Value)).RootElement.GetProperty("Cancellation");
        Assert.Equal(CancellationPhases.Fee, c.GetProperty("Phase").GetString());
        Assert.True(c.GetProperty("CanSelfCancel").GetBoolean());
        Assert.True(c.GetProperty("CanTransfer").GetBoolean());
        Assert.Equal(20m, c.GetProperty("Fee").GetProperty("Amount").GetDecimal());
        Assert.Equal(60m, c.GetProperty("Fee").GetProperty("Refund").GetDecimal());
        var stages = c.GetProperty("Stages").EnumerateArray().ToList();
        Assert.Equal(3, stages.Count);
        Assert.True(stages[0].GetProperty("Past").GetBoolean());
        Assert.True(stages[1].GetProperty("Current").GetBoolean());
    }

    // ── Einstellungen ────────────────────────────────────────────────────

    [Fact]
    public async Task Settings_RejectsInvalidPolicy_StoresValidOne()
    {
        using var db = CreateDb();
        var ctrl = new SettingsController(db, Substitute.For<IEmailConfigService>(), Substitute.For<IFeatureFlagService>(),
            Substitute.For<IConfiguration>(), Substitute.For<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(),
            Substitute.For<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>());

        Assert.IsType<BadRequestObjectResult>(await ctrl.UpdateCancellationPolicy(new CancellationPolicyDto(Policy(feeValue: 150)), default));
        Assert.IsType<NoContentResult>(await ctrl.UpdateCancellationPolicy(new CancellationPolicyDto(Policy(free: Stage(after: Days(14)))), default));
        Assert.Equal(14, CancellationPolicy.Parse(db.SiteSettings.Single().CancellationPolicyJson)!.Free.AfterPurchase!.Value);

        Assert.IsType<NoContentResult>(await ctrl.UpdateCancellationPolicy(new CancellationPolicyDto(null), default));
        Assert.Null(db.SiteSettings.Single().CancellationPolicyJson);
    }
}
