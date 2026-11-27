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

// Check-in an der Tür: Der Dialog zeigt den echten Endpreis (inkl. nachgebuchter Zusatzbuchungen), und "Bezahlt" nach einer
// Teilzahlung kassiert den schon gezahlten Zuschlag nicht neu bzw. erlässt ihn nicht nachträglich.
// Gemeldet: Ticket an der Tür bezahlt (111 + 20 Zuschlag + 10 Kaution), danach 15 € nachgebucht → Dialog zeigte weiter 141 €.
public class CheckInPriceTests
{
    sealed record Setup(AppDbContext Db, Registration Reg);

    static async Task<Setup> Seed(string status, decimal? paid, decimal? paidSurcharge = null, decimal? paidDeposit = null)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true, HasDeposit = true,
            StartDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(60), DateTimeKind.Utc), EndDate = DateTime.UtcNow.Date.AddDays(62),
        };
        var cat = new EventParticipantCategory
        {
            Id = Guid.NewGuid(), EventId = ev.Id, Name = "asd", Price = 111,
            HasOnSitePaymentSurcharge = true, OnSitePaymentSurchargeAmount = 20, DepositAmount = 10,
        };
        var addon = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "asda", Price = 15 };
        ev.ParticipantCategories.Add(cat);
        ev.AdditionalBookings.Add(addon);
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = "max@example.com", CryptCode = "CODE1234",
            ParticipantCategoryId = cat.Id, Status = status, PaidAmount = paid, PaidSurcharge = paidSurcharge, PaidDeposit = paidDeposit,
            CreatedAt = DateTime.UtcNow.AddDays(-10), PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-10),
        };
        db.Registrations.Add(reg);
        db.RegistrationAddons.Add(new RegistrationAddon { Id = Guid.NewGuid(), RegistrationId = reg.Id, AdditionalBookingId = addon.Id, Status = "Booked" });
        await db.SaveChangesAsync();
        return new Setup(db, reg);
    }

    static RegistrationsController Registrations(AppDbContext db)
    {
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        var permissions = Substitute.For<IPermissionService>();
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(true);
        return new RegistrationsController(db, config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
            permissions, Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    [Fact]
    public async Task ParticipantList_ContainsTotalWithBookedAddons()
    {
        var s = await Seed("PartialPayment", 141, 20, 10);
        var ctrl = new CheckInController(s.Db, Substitute.For<IOfflineTokenService>(), Substitute.For<IConfiguration>(), Substitute.For<IPermissionService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var list = Assert.IsType<List<ParticipantSnapshotDto>>(Assert.IsType<OkObjectResult>(await ctrl.GetParticipants("testcon", default)).Value);
        var p = Assert.Single(list);
        Assert.Equal(126, p.TotalPrice);
        Assert.Equal(["asd", "asda"], p.PriceItems!.Select(i => i.Name));
        Assert.Equal(20, p.PaidSurcharge);
        Assert.Equal(111, p.CategoryPrice);   // bleibt für ältere Clients
    }

    [Fact]
    public async Task MarkPaid_AfterPartialDoorPayment_KeepsSurcharge_EvenWhenWaived()
    {
        var s = await Seed("PartialPayment", 141, 20, 10);
        await Registrations(s.Db).MarkPaidAtCheckIn("testcon", s.Reg.Id, new CheckInPaymentRequest(WaiveSurcharge: true), default);
        var reg = await s.Db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal("Paid", reg.Status);
        Assert.Equal(156, reg.PaidAmount);     // 126 + 20 Zuschlag + 10 Kaution → an der Tür noch 15 € kassiert
        Assert.Equal(20, reg.PaidSurcharge);
        Assert.Equal(10, reg.PaidDeposit);
    }

    [Fact]
    public async Task MarkPaid_WithoutEarlierDoorPayment_CanWaiveSurcharge()
    {
        var s = await Seed("Confirmed", null);
        await Registrations(s.Db).MarkPaidAtCheckIn("testcon", s.Reg.Id, new CheckInPaymentRequest(WaiveSurcharge: true), default);
        var reg = await s.Db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal(136, reg.PaidAmount);     // 126 + 10 Kaution, Zuschlag erlassen
        Assert.Equal(0, reg.PaidSurcharge);
    }

    [Fact]
    public async Task MarkPaid_NeverLowersPaidAmount()
    {
        var s = await Seed("PartialPayment", 300);   // z. B. versehentlich zu viel überwiesen
        await Registrations(s.Db).MarkPaidAtCheckIn("testcon", s.Reg.Id, new CheckInPaymentRequest(WaiveSurcharge: false), default);
        Assert.Equal(300, (await s.Db.Registrations.AsNoTracking().SingleAsync()).PaidAmount);
    }
}
