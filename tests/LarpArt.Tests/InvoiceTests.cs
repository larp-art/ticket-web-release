using System.Security.Claims;
using System.Text.Json;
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

// Rechnungen und Quittungen: Nummernkreis, Positionen/Summen, Quittung nur bei Zahlung, Rechte und Schalter für "Meine Buchung"
public class InvoiceTests
{
    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static InvoiceSettings Settings(Action<InvoiceSettings>? change = null)
    {
        var s = new InvoiceSettings { InvoicesEnabled = true, ReceiptsEnabled = true, IssuerName = "Larp-Verein e. V.", IssuerAddress = "Hauptstr. 1\n12345 Musterstadt" };
        change?.Invoke(s);
        return s;
    }

    private static (Event ev, EventParticipantCategory cat, EventAdditionalBooking zelt, EventAdditionalBooking essen) SampleEvent()
    {
        var ev = new Event { Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true, StartDate = new DateTime(2026, 8, 14), EndDate = new DateTime(2026, 8, 16) };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 100m };
        var zelt = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Zeltplatz", Price = 20m };
        var essen = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Verpflegung", Price = 30m };
        ev.ParticipantCategories.Add(cat);
        ev.AdditionalBookings.Add(zelt);
        ev.AdditionalBookings.Add(essen);
        return (ev, cat, zelt, essen);
    }

    private static Registration MakeRegistration(Event ev, Guid categoryId, string status = "Confirmed") => new()
    {
        Id = Guid.NewGuid(), EventId = ev.Id, Event = ev, ParticipantCategoryId = categoryId,
        FirstName = "Max", LastName = "Muster", Email = "max@example.com", Address = "Weg 2, 12345 Ort",
        CryptCode = "CODE" + Guid.NewGuid().ToString("N")[..6].ToUpper(), Status = status,
    };

    private static async Task<(AppDbContext db, Event ev, EventParticipantCategory cat)> SeedAsync(InvoiceSettings? settings = null)
    {
        var db = CreateDb();
        var (ev, cat, _, _) = SampleEvent();
        db.Events.Add(ev);
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), InvoiceSettingsJson = (settings ?? Settings()).Serialize() });
        await db.SaveChangesAsync();
        return (db, ev, cat);
    }

    private static InvoiceService Service(AppDbContext db) => new(db, Substitute.For<IPaymentRecipientService>());

    // ── Nummernkreis ─────────────────────────────────────────────────────

    [Fact]
    public void Number_format_with_and_without_year()
    {
        Assert.Equal("RE-2026-0001", InvoiceNumbering.Format(Settings(), 2026, 1));
        Assert.Equal("RE-0042", InvoiceNumbering.Format(Settings(s => s.NumberIncludeYear = false), 0, 42));
        Assert.Equal("R2026-000007", InvoiceNumbering.Format(Settings(s => { s.NumberPrefix = "R"; s.NumberDigits = 6; }), 2026, 7));
        Assert.Equal("RE-2026-12345", InvoiceNumbering.Format(Settings(), 2026, 12345));   // mehr Stellen als vorgesehen: nicht abschneiden
        Assert.Equal(2026, InvoiceNumbering.CounterYear(Settings(), new DateTime(2026, 1, 1)));
        Assert.Equal(0, InvoiceNumbering.CounterYear(Settings(s => s.NumberIncludeYear = false), new DateTime(2026, 1, 1)));
    }

    [Fact]
    public async Task Numbers_are_consecutive_and_stay_the_same()
    {
        var (db, ev, cat) = await SeedAsync();
        var a = MakeRegistration(ev, cat.Id);
        var b = MakeRegistration(ev, cat.Id, "Paid");
        db.Registrations.AddRange(a, b);
        await db.SaveChangesAsync();
        var service = Service(db);
        var settings = await service.LoadSettingsAsync(default);
        var year = DateTime.UtcNow.Year;   // Tests laufen nicht in der Silvesternacht

        var first = await service.CreateInvoiceAsync(a, settings, default);
        var second = await service.CreateInvoiceAsync(b, settings, default);
        var again = await service.CreateInvoiceAsync(a, settings, default);

        Assert.Equal($"RE-{year}-0001", first.Document!.InvoiceNumber);
        Assert.Equal($"RE-{year}-0002", second.Document!.InvoiceNumber);
        Assert.Equal(first.Document.InvoiceNumber, again.Document!.InvoiceNumber);
        Assert.Equal(first.Document.Date, again.Document.Date);
        Assert.Equal(2, (await db.InvoiceNumberCounters.SingleAsync(c => c.Year == year)).LastNumber);
        Assert.Equal($"RE-{year}-0001", (await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == a.Id)).InvoiceNumber);
    }

    [Fact]
    public async Task Without_year_one_counter_and_prefix_from_settings()
    {
        var (db, ev, cat) = await SeedAsync(Settings(s => { s.NumberIncludeYear = false; s.NumberPrefix = "LA-"; }));
        var regs = Enumerable.Range(0, 3).Select(_ => MakeRegistration(ev, cat.Id)).ToList();
        db.Registrations.AddRange(regs);
        await db.SaveChangesAsync();
        var service = Service(db);
        var settings = await service.LoadSettingsAsync(default);

        var numbers = new List<string?>();
        foreach (var r in regs) numbers.Add((await service.CreateInvoiceAsync(r, settings, default)).Document!.InvoiceNumber);

        Assert.Equal(["LA-0001", "LA-0002", "LA-0003"], numbers);
        Assert.Equal(3, (await db.InvoiceNumberCounters.SingleAsync(c => c.Year == 0)).LastNumber);
    }

    [Fact]
    public async Task Invoice_only_for_confirmed_bookings_but_existing_one_stays()
    {
        var (db, ev, cat) = await SeedAsync();
        var pending = MakeRegistration(ev, cat.Id, "Pending");
        var cancelled = MakeRegistration(ev, cat.Id, "Cancelled");
        cancelled.InvoiceNumber = "RE-2026-0099";
        cancelled.InvoiceDate = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        db.Registrations.AddRange(pending, cancelled);
        await db.SaveChangesAsync();
        var service = Service(db);
        var settings = await service.LoadSettingsAsync(default);

        Assert.Equal(InvoiceService.ErrorNotInvoiceable, (await service.CreateInvoiceAsync(pending, settings, default)).Error);
        Assert.Null(pending.InvoiceNumber);
        var existing = await service.CreateInvoiceAsync(cancelled, settings, default);
        Assert.Equal("RE-2026-0099", existing.Document!.InvoiceNumber);
        Assert.Equal(cancelled.InvoiceDate, existing.Document.Date);
        Assert.Empty(db.InvoiceNumberCounters);
    }

    [Fact]
    public void Switches_and_issuer_are_required()
    {
        var (ev, cat, _, _) = SampleEvent();
        var reg = MakeRegistration(ev, cat.Id);
        Assert.Equal(InvoiceService.ErrorInvoicesDisabled, InvoiceService.InvoiceProblem(Settings(s => s.InvoicesEnabled = false), reg));
        Assert.Equal(InvoiceService.ErrorNoIssuer, InvoiceService.InvoiceProblem(Settings(s => s.IssuerName = null), reg));
        reg.PaidAmount = 10m;
        Assert.Equal(InvoiceService.ErrorReceiptsDisabled, InvoiceService.ReceiptProblem(Settings(s => s.ReceiptsEnabled = false), reg));
        Assert.Null(InvoiceService.ReceiptProblem(Settings(), reg));
    }

    [Fact]
    public void Settings_are_normalized()
    {
        var s = InvoiceSettings.Parse(JsonSerializer.Serialize(new
        {
            invoicesEnabled = true, issuerName = "  ", taxNoteMode = "erfunden", taxNote = "x", numberDigits = 99, numberPrefix = " RE- ",
        }));
        Assert.True(s.InvoicesEnabled);
        Assert.Null(s.IssuerName);
        Assert.Equal(InvoiceSettings.TaxNoteNone, s.TaxNoteMode);
        Assert.Null(s.TaxNote);
        Assert.Equal(8, s.NumberDigits);
        Assert.Equal("RE-", s.NumberPrefix);
        Assert.False(InvoiceSettings.Parse(null).InvoicesEnabled);
        Assert.False(InvoiceSettings.Parse("kaputt").InvoicesEnabled);
    }

    // ── Positionen und Summen ────────────────────────────────────────────

    [Fact]
    public void Lines_match_the_payment_request_pricing()
    {
        var (ev, cat, zelt, essen) = SampleEvent();
        var reg = MakeRegistration(ev, cat.Id, "PartialPayment");
        reg.AdditionalBookingIdsJson = JsonSerializer.Serialize(new[] { zelt.Id });
        reg.DiscountAmount = 15m;
        reg.DiscountLabel = "Verein";
        reg.LateFeeAmount = 10m;
        reg.PaidAmount = 50m;

        var amounts = InvoiceService.BuildAmounts(reg, ev, [essen.Id]);

        Assert.Equal(["SC", "Zeltplatz", "Verpflegung", "Rabatt: Verein", "Spätzahlerzuschlag"], amounts.Lines.Select(l => l.Name));
        Assert.Equal(RegistrationPricing.BuildPriceItems(reg, ev, [essen.Id]).Sum(i => i.Price), amounts.Total);
        Assert.Equal(145m, amounts.Total);   // 100 + 20 + 30 − 15 + 10
        Assert.Equal(50m, amounts.Paid);
        Assert.Equal(95m, amounts.Outstanding);
    }

    [Fact]
    public void Paid_at_the_door_includes_surcharge_and_deposit()
    {
        var (ev, cat, _, _) = SampleEvent();
        var reg = MakeRegistration(ev, cat.Id, "Paid");
        reg.PaidAmount = 125m;   // 100 Ticket + 5 Zuschlag + 20 Kaution (MarkPaidAtCheckIn)
        reg.PaidSurcharge = 5m;
        reg.PaidDeposit = 20m;

        var amounts = InvoiceService.BuildAmounts(reg, ev, null);

        Assert.Equal(["SC", "Barzahlerzuschlag", "Kaution (erstattungsfähig)"], amounts.Lines.Select(l => l.Name));
        Assert.True(amounts.Lines[^1].IsDeposit);
        Assert.Equal(125m, amounts.Total);
        Assert.Equal(0m, amounts.Outstanding);
    }

    // ── Quittung ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Receipt_only_when_something_is_paid()
    {
        var (db, ev, cat) = await SeedAsync();
        var unpaid = MakeRegistration(ev, cat.Id);
        var partial = MakeRegistration(ev, cat.Id, "PartialPayment");
        partial.PaidAmount = 40m;
        db.Registrations.AddRange(unpaid, partial);
        await db.SaveChangesAsync();
        var service = Service(db);
        var settings = await service.LoadSettingsAsync(default);

        Assert.Equal(InvoiceService.ErrorNothingPaid, (await service.CreateReceiptAsync(unpaid, settings, default)).Error);
        unpaid.PaidAmount = 0m;
        Assert.Equal(InvoiceService.ErrorNothingPaid, (await service.CreateReceiptAsync(unpaid, settings, default)).Error);

        var receipt = (await service.CreateReceiptAsync(partial, settings, default)).Document!;
        Assert.Equal("receipt", receipt.Kind);
        Assert.Equal(40m, receipt.Payment!.Received);
        Assert.Equal(40m, receipt.Payment.TowardsPrice);
        Assert.Null(receipt.Payment.Method);
        Assert.Equal(60m, receipt.Outstanding);
        Assert.Null(receipt.InvoiceNumber);   // eine Quittung vergibt keine Rechnungsnummer
        Assert.Empty(db.InvoiceNumberCounters);
    }

    [Fact]
    public async Task Receipt_names_payment_at_check_in()
    {
        var (db, ev, cat) = await SeedAsync();
        var reg = MakeRegistration(ev, cat.Id, "Paid");
        (reg.PaidAmount, reg.PaidSurcharge, reg.PaidDeposit) = (120m, 0m, 20m);
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();
        var service = Service(db);

        var payment = (await service.CreateReceiptAsync(reg, await service.LoadSettingsAsync(default), default)).Document!.Payment!;

        Assert.Equal(100m, payment.TowardsPrice);
        Assert.Equal(20m, payment.Deposit);
        Assert.Equal("Zahlung vor Ort (Check-In)", payment.Method);
    }

    // ── Rechte und "Meine Buchung" ───────────────────────────────────────

    private static InvoicesController Controller(AppDbContext db, bool canMarkPaid)
    {
        var permissions = Substitute.For<IPermissionService>();
        permissions.HasTicketPermissionAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<Guid>(), TicketAction.MarkPaid, Arg.Any<CancellationToken>())
            .Returns(canMarkPaid);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Observer")], "test"));
        return new InvoicesController(permissions, Service(db))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    [Fact]
    public async Task Ticket_admin_needs_the_payment_right()
    {
        var (db, ev, cat) = await SeedAsync();
        var reg = MakeRegistration(ev, cat.Id);
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();

        Assert.IsType<ForbidResult>(await Controller(db, canMarkPaid: false).Invoice("testcon", reg.Id, default));
        Assert.Null((await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == reg.Id)).InvoiceNumber);
        Assert.IsType<NotFoundResult>(await Controller(db, canMarkPaid: true).Invoice("andere-con", reg.Id, default));

        var ok = Assert.IsType<OkObjectResult>(await Controller(db, canMarkPaid: true).Invoice("testcon", reg.Id, default));
        Assert.EndsWith("-0001", Assert.IsType<InvoiceDocumentDto>(ok.Value).InvoiceNumber);
        Assert.IsType<ConflictObjectResult>(await Controller(db, canMarkPaid: true).Receipt("testcon", reg.Id, default));   // nichts bezahlt
    }

    [Fact]
    public async Task My_booking_download_needs_the_switch()
    {
        var (db, ev, cat) = await SeedAsync();
        var reg = MakeRegistration(ev, cat.Id, "Paid");
        reg.PaidAmount = 100m;
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();
        var request = new PortalDocumentRequest(reg.Email.ToUpper(), reg.CryptCode.ToLower());

        var off = Assert.IsType<ObjectResult>(await Controller(db, false).PortalInvoice(request, default));
        Assert.Equal(StatusCodes.Status403Forbidden, off.StatusCode);
        Assert.IsType<NotFoundObjectResult>(await Controller(db, false).PortalReceipt(request with { Code = "FALSCH" }, default));

        var settings = await db.SiteSettings.SingleAsync();
        settings.InvoiceSettingsJson = Settings(s => s.ParticipantDownload = true).Serialize();
        await db.SaveChangesAsync();

        Assert.IsType<OkObjectResult>(await Controller(db, false).PortalInvoice(request, default));
        Assert.IsType<OkObjectResult>(await Controller(db, false).PortalReceipt(request, default));
    }

    [Fact]
    public void My_booking_offers_documents_only_when_allowed()
    {
        var (ev, cat, _, _) = SampleEvent();
        var reg = MakeRegistration(ev, cat.Id, "Confirmed");

        Assert.Equal((false, false), InvoiceService.PortalDocuments(Settings(), reg));   // Schalter aus
        var allowed = Settings(s => s.ParticipantDownload = true);
        Assert.Equal((true, false), InvoiceService.PortalDocuments(allowed, reg));       // noch nichts bezahlt
        reg.PaidAmount = 20m;
        Assert.Equal((true, true), InvoiceService.PortalDocuments(allowed, reg));
        Assert.Equal((false, true), InvoiceService.PortalDocuments(Settings(s => { s.ParticipantDownload = true; s.InvoicesEnabled = false; }), reg));
        reg.Status = "Pending";
        Assert.Equal((false, true), InvoiceService.PortalDocuments(allowed, reg));
        reg.IsDeleted = true;
        Assert.Equal((false, false), InvoiceService.PortalDocuments(allowed, reg));
    }

    [Fact]
    public async Task GetMyBooking_reports_available_documents()
    {
        var (db, ev, cat) = await SeedAsync(Settings(s => s.ParticipantDownload = true));
        var reg = MakeRegistration(ev, cat.Id, "Confirmed");
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();
        var ctrl = new TicketPortalController(db, Substitute.For<IConfiguration>(), Substitute.For<IEmailService>(), Substitute.For<IEmailOutboxService>(),
            Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>());

        var ok = Assert.IsType<OkObjectResult>(await ctrl.GetMyBooking(reg.Email, reg.CryptCode, default));
        var json = JsonSerializer.SerializeToElement(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("documents");
        Assert.True(json.GetProperty("invoice").GetBoolean());
        Assert.False(json.GetProperty("receipt").GetBoolean());
    }
}
