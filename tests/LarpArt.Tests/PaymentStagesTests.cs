using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Preisstufen nach Zahlungseingang (Frühzahler): Preis je Stufe und Ticketart, festgeschrieben mit der vollständigen Zahlung
// innerhalb einer Stufe; Teilzahlungen sichern nichts; nach der letzten Stufe gilt der normale Preis.
public class PaymentStagesTests
{
    static readonly DateOnly Today = PriceStages.Today();

    // Veranstaltung in 90 Tagen; Ticketart "Spieler" normal 80 €, Stufen: bis heute+10 60 €, bis heute+40 70 €.
    // early: Verschiebung der ersten Stufe (negativ = schon vorbei).
    static (Event ev, EventParticipantCategory cat, EventParticipantCategory npc, PriceStage s1, PriceStage s2) MakeEvent(int firstEnds = 10)
    {
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true, PaymentPolicy = PaymentPolicies.Stages,
            StartDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(90), DateTimeKind.Utc), EndDate = DateTime.UtcNow.Date.AddDays(92),
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80 };
        var npc = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "NSC", Price = 30 };
        ev.ParticipantCategories.Add(cat);
        ev.ParticipantCategories.Add(npc);
        var s1 = new PriceStage { EndsOn = Today.AddDays(firstEnds), Label = "Frühbucher", Prices = { [cat.Id] = 60 } };
        var s2 = new PriceStage { EndsOn = Today.AddDays(40), Prices = { [cat.Id] = 70 } };
        ev.PriceStagesJson = PriceStages.ToJson([s1, s2]);
        return (ev, cat, npc, s1, s2);
    }

    static Registration Reg(Event ev, EventParticipantCategory cat, string status = "Confirmed", decimal? paid = null) => new()
    {
        Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = "max@example.com", CryptCode = "CODE1234",
        ParticipantCategoryId = cat.Id, Status = status, PaidAmount = paid, CreatedAt = DateTime.UtcNow.AddDays(-3),
        PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-3),
    };

    // ── Stufenwahl ───────────────────────────────────────────────────────────

    [Fact]
    public void Price_follows_the_running_stage_and_falls_back_to_the_normal_price()
    {
        var (ev, cat, npc, s1, s2) = MakeEvent();
        var reg = Reg(ev, cat);
        Assert.Equal(60, PriceStages.TicketPrice(reg, ev, cat, Today).Price);
        Assert.Equal(60, PriceStages.TicketPrice(reg, ev, cat, s1.EndsOn).Price);              // Enddatum zählt noch mit
        Assert.Equal(70, PriceStages.TicketPrice(reg, ev, cat, s1.EndsOn.AddDays(1)).Price);
        Assert.Equal(80, PriceStages.TicketPrice(reg, ev, cat, s2.EndsOn.AddDays(1)).Price);   // nach der letzten Stufe
        Assert.Equal(30, PriceStages.TicketPrice(Reg(ev, npc), ev, npc, Today).Price);          // ohne Stufenpreis: normal
        Assert.Equal(70, PriceStages.TicketPrice(reg, ev, cat, Today).NextPrice);
    }

    [Fact]
    public void Without_stage_policy_the_normal_price_applies()
    {
        var (ev, cat, _, _, _) = MakeEvent();
        ev.PaymentPolicy = PaymentPolicies.Deadline;
        Assert.Equal(80, RegistrationPricing.BuildPriceItems(Reg(ev, cat), ev).Sum(p => p.Price));
        Assert.False(EventModules.PriceStagesOn(ev));
    }

    [Fact]
    public void Price_line_names_the_stage()
    {
        var (ev, cat, _, s1, _) = MakeEvent();
        var item = Assert.Single(RegistrationPricing.BuildPriceItems(Reg(ev, cat), ev));
        Assert.Equal(60, item.Price);
        Assert.Contains("Frühbucher", item.Name);
        Assert.Contains(s1.EndsOn.ToString("dd.MM.yyyy"), item.Name);
    }

    // ── Festschreiben ────────────────────────────────────────────────────────

    [Fact]
    public void Full_payment_within_a_stage_locks_the_price()
    {
        var (ev, cat, _, s1, s2) = MakeEvent();
        var reg = Reg(ev, cat, paid: 60);
        PaymentStageLock.Apply(reg, ev, null, Today);
        Assert.Equal(60, reg.StagePriceLocked);
        Assert.Equal(s1.Id, reg.StageLockedId);
        Assert.Equal("Frühbucher", reg.StageLockedLabel);
        // Später bleibt der Preis
        Assert.Equal(60, PriceStages.TicketPrice(reg, ev, cat, s2.EndsOn.AddDays(5)).Price);
    }

    [Fact]
    public void Partial_payment_does_not_lock()
    {
        var (ev, cat, _, _, _) = MakeEvent();
        var reg = Reg(ev, cat, "PartialPayment", paid: 30);
        PaymentStageLock.Apply(reg, ev, null, Today);
        Assert.Null(reg.StagePriceLocked);
    }

    [Fact]
    public void Received_day_decides_even_when_recorded_later()
    {
        var (ev, cat, _, s1, _) = MakeEvent(firstEnds: -5);   // Frühbucher endete vor 5 Tagen
        var reg = Reg(ev, cat, paid: 60);
        PaymentStageLock.Apply(reg, ev, null, Today);        // heute 70 fällig: 60 reichen nicht
        Assert.Null(reg.StagePriceLocked);
        PaymentStageLock.Apply(reg, ev, null, s1.EndsOn);     // eingegangen am letzten Frühbucher-Tag
        Assert.Equal(60, reg.StagePriceLocked);
    }

    [Fact]
    public void Lowered_payment_releases_the_lock()
    {
        var (ev, cat, _, _, _) = MakeEvent();
        var reg = Reg(ev, cat, paid: 60);
        PaymentStageLock.Apply(reg, ev, null, Today);
        reg.PaidAmount = 20;
        PaymentStageLock.Apply(reg, ev, null, Today, decreased: true);
        Assert.Null(reg.StagePriceLocked);
    }

    [Fact]
    public void Received_day_is_never_in_the_future()
    {
        Assert.Equal(Today, PaymentStageLock.ReceivedOn(Today.AddDays(3)));
        Assert.Equal(Today.AddDays(-2), PaymentStageLock.ReceivedOn(Today.AddDays(-2)));
        Assert.Equal(Today, PaymentStageLock.ReceivedOn(null));
    }

    // ── Zahlung erfassen (Controller) ────────────────────────────────────────

    static async Task<(AppDbContext db, RegistrationsController ctrl, Registration reg)> SeedController(int firstEnds = 10, decimal? paid = null, string status = "Confirmed")
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var (ev, cat, _, _, _) = MakeEvent(firstEnds);
        db.Events.Add(ev);
        var reg = Reg(ev, cat, status, paid);
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        var permissions = Substitute.For<IPermissionService>();
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(true);
        var ctrl = new RegistrationsController(db, config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
            permissions, Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        return (db, ctrl, reg);
    }

    [Fact]
    public async Task Recording_the_stage_price_marks_paid_and_locks()
    {
        var (db, ctrl, reg) = await SeedController();
        Assert.IsType<OkObjectResult>(await ctrl.RecordPayment("testcon", reg.Id, new RecordPaymentRequest(60), default));
        var after = await db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal("Paid", after.Status);
        Assert.Equal(60, after.StagePriceLocked);
    }

    [Fact]
    public async Task Late_recorded_payment_with_received_day_gets_the_early_price()
    {
        var (db, ctrl, reg) = await SeedController(firstEnds: -5);
        Assert.IsType<NoContentResult>(await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(60, Today.AddDays(-6)), default));
        var after = await db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal("Paid", after.Status);
        Assert.Equal(60, after.StagePriceLocked);

        // ohne Eingangstag (heute) hätte es nicht gereicht
        var (db2, ctrl2, reg2) = await SeedController(firstEnds: -5);
        await ctrl2.UpdatePaidAmount("testcon", reg2.Id, new PaidAmountRequest(60), default);
        Assert.Equal("PartialPayment", (await db2.Registrations.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Correcting_only_the_received_day_rechecks_the_stage()
    {
        // Betrag zuerst mit heute erfasst (Stufe 1 vorbei: 70 € fällig, 60 € reichen nicht), danach nur den Eingangstag korrigiert
        var (db, ctrl, reg) = await SeedController(firstEnds: -5);
        await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(60), default);
        Assert.Equal("PartialPayment", (await db.Registrations.AsNoTracking().SingleAsync()).Status);

        await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(60, Today.AddDays(-6)), default);
        var locked = await db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal("Paid", locked.Status);
        Assert.Equal(60, locked.StagePriceLocked);
        Assert.Equal(Today.AddDays(-6), locked.StageLockedOn);

        // zurück auf heute: Festschreibung fällt weg, wieder Teilzahlung
        await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(60, Today), default);
        var unlocked = await db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal("PartialPayment", unlocked.Status);
        Assert.Null(unlocked.StagePriceLocked);
    }

    [Fact]
    public async Task Further_payment_keeps_an_existing_lock()
    {
        // Gesichert in Stufe 1; eine spätere zusätzliche Zahlung (anderer Betrag, heute) darf die Festschreibung nicht lösen
        var (db, ctrl, reg) = await SeedController(firstEnds: -5);
        await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(60, Today.AddDays(-6)), default);
        await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(65, Today), default);
        var after = await db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal(60, after.StagePriceLocked);
        Assert.Equal(Today.AddDays(-6), after.StageLockedOn);
    }

    [Fact]
    public void Locked_price_survives_switching_back_to_deadline()
    {
        var (ev, cat, _, s1, _) = MakeEvent();
        var reg = Reg(ev, cat, "Paid", paid: 60);
        reg.StagePriceLocked = 60; reg.StageLockedId = s1.Id; reg.StageLockedLabel = "Frühbucher"; reg.StageLockedOn = Today;
        ev.PaymentPolicy = PaymentPolicies.Deadline;

        var sp = PriceStages.TicketPrice(reg, ev, cat, Today);
        Assert.True(sp.Locked);
        Assert.Equal(60, sp.Price);
        Assert.Equal(60, RegistrationPricing.BuildPriceItems(reg, ev).Sum(p => p.Price));
        // ohne Festschreibung gilt nach dem Zurückstellen der normale Preis
        Assert.Equal(80, RegistrationPricing.BuildPriceItems(Reg(ev, cat), ev).Sum(p => p.Price));
    }

    [Fact]
    public async Task Lowered_payment_after_switching_back_releases_the_lock()
    {
        var (db, ctrl, reg) = await SeedController();
        await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(60, Today), default);
        var ev = await db.Events.SingleAsync();
        ev.PaymentPolicy = PaymentPolicies.Deadline;
        await db.SaveChangesAsync();

        // weiter voll bezahlt (gesicherter Preis): bleibt Bezahlt
        Assert.Equal("Paid", (await db.Registrations.AsNoTracking().SingleAsync()).Status);
        await ctrl.UpdatePaidAmount("testcon", reg.Id, new PaidAmountRequest(50), default);
        var after = await db.Registrations.AsNoTracking().SingleAsync();
        Assert.Null(after.StagePriceLocked);
        Assert.Equal("PartialPayment", after.Status);
    }

    // ── Übertragung, Storno-Gebühr, Zahlungsziel ─────────────────────────────

    [Fact]
    public async Task Transfer_keeps_locked_price_only_for_the_same_ticket_type()
    {
        var (ev, cat, npc, _, _) = MakeEvent();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var from = Reg(ev, cat, paid: 60);
        PaymentStageLock.Apply(from, ev, null, Today);
        var same = Reg(ev, cat);
        await TicketTransfers.MoveAddonsAsync(db, from, same, default);
        Assert.Equal(60, same.StagePriceLocked);
        var other = Reg(ev, npc);
        await TicketTransfers.MoveAddonsAsync(db, from, other, default);
        Assert.Null(other.StagePriceLocked);
    }

    [Fact]
    public void Cancellation_fee_uses_the_valid_stage_price()
    {
        var (ev, cat, _, _, _) = MakeEvent();
        var price = RegistrationPricing.BuildPriceItems(Reg(ev, cat), ev).Sum(p => p.Price);
        var policy = new CancellationPolicy { Fee = new CancellationStage { Enabled = true }, FeeValue = 50 };
        Assert.Equal(30, TicketPortalController.TicketCancellationFee(policy, Reg(ev, cat), price));
    }

    [Fact]
    public void Stages_replace_deadline_and_late_fee()
    {
        var (ev, cat, _, _, _) = MakeEvent();
        ev.LateFeeEnabled = true;
        ev.LateFeeAmount = 10;
        ev.LateFeeTrigger = LateFees.AtEventStart;
        var due = PaymentDue.ForEvent(ev, DateTime.UtcNow, 14);
        Assert.Equal(ev.StartDate.Date.AddDays(-1), due.Effective);
        Assert.Null(LateFees.DueAmount(ev, cat, DateTime.UtcNow.AddDays(-100), 14, ev.StartDate.AddDays(1)));
    }

    // ── Validierung ──────────────────────────────────────────────────────────

    [Fact]
    public void Validation_rejects_bad_stages()
    {
        var start = Today.AddDays(30);
        Assert.Null(PriceStages.Validate([new PriceStage { EndsOn = Today.AddDays(5) }], start));
        Assert.Contains("selben Tag", PriceStages.Validate([new PriceStage { EndsOn = Today }, new PriceStage { EndsOn = Today }], start));
        Assert.Contains("vor dem Veranstaltungsbeginn", PriceStages.Validate([new PriceStage { EndsOn = start }], start));
        Assert.Contains("zwischen 0", PriceStages.Validate([new PriceStage { EndsOn = Today, Prices = { [Guid.NewGuid()] = -1 } }], start));
    }

    // ── Erinnerungen ─────────────────────────────────────────────────────────

    static async Task<(AppDbContext db, PaymentStageReminders svc, IEmailOutboxService outbox, Event ev, EventParticipantCategory cat)> SeedReminders(string mode = StageReminderModes.EachStage)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var (ev, cat, npc, _, _) = MakeEvent(firstEnds: 3);   // erste Stufe endet in 3 Tagen, Erinnerung 7 Tage vorher
        ev.StageReminderMode = mode;
        ev.StageReminderDays = 7;
        db.Events.Add(ev);
        db.Registrations.Add(Reg(ev, cat));                                   // bekommt eine Erinnerung
        var paid = Reg(ev, cat, "Paid", 60); paid.StagePriceLocked = 60; db.Registrations.Add(paid);   // festgeschrieben: keine
        var pending = Reg(ev, cat, "Pending"); db.Registrations.Add(pending); // unbestätigt: keine
        var noRise = Reg(ev, npc); db.Registrations.Add(noRise);             // NSC: Preis steigt nicht → keine
        await db.SaveChangesAsync();
        var outbox = Substitute.For<IEmailOutboxService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(PaymentStageReminders.RuleKey, Arg.Any<CancellationToken>()).Returns(new EmailRule(true, false));
        return (db, new PaymentStageReminders(db, outbox, emailConfig, Substitute.For<IConfiguration>()), outbox, ev, cat);
    }

    [Fact]
    public async Task Reminder_goes_once_to_unpaid_confirmed_tickets_whose_price_rises()
    {
        var (db, svc, outbox, _, _) = await SeedReminders();
        Assert.Equal(1, await svc.RunAsync(DateTime.UtcNow));
        await outbox.Received(1).QueueAsync("max@example.com", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<Guid?>(), PaymentStageReminders.RuleKey, false, Arg.Any<CancellationToken>());
        Assert.Equal(0, await svc.RunAsync(DateTime.UtcNow));               // kein Doppelversand
        Assert.Single(db.PaymentStageReminderLogs);
    }

    [Fact]
    public async Task No_reminder_when_off_or_outside_the_window()
    {
        var (_, svc, _, _, _) = await SeedReminders(StageReminderModes.Off);
        Assert.Equal(0, await svc.RunAsync(DateTime.UtcNow));

        var (ev, _, _, s1, s2) = MakeEvent(firstEnds: 20);   // erste Stufe endet erst in 20 Tagen
        ev.StageReminderMode = StageReminderModes.EachStage;
        ev.StageReminderDays = 7;
        Assert.Null(PaymentStageReminders.StageToRemind(ev, Today));
        Assert.Equal(s1.Id, PaymentStageReminders.StageToRemind(ev, s1.EndsOn.AddDays(-7))!.Id);
        Assert.Equal(s2.Id, PaymentStageReminders.StageToRemind(ev, s2.EndsOn)!.Id);
        ev.StageReminderMode = StageReminderModes.FirstStage;
        Assert.Null(PaymentStageReminders.StageToRemind(ev, s2.EndsOn));
    }
}
