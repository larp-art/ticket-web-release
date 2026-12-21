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

// Ticketverwaltung, Feld "Bezahlt" bzw. Haken (PATCH …/paid-amount): Der Status folgt dem Betrag wie bei "Zahlung erfassen".
// Gemeldet: Betrag nach einer Nachbuchung von Hand reduziert → Ticket blieb "Bezahlt" mit offenem Rest, ohne PayPal-Knopf.
public class PaidAmountStatusTests
{
    sealed record Setup(AppDbContext Db, RegistrationsController Ctrl, IEmailConfigService EmailConfig, Registration Reg);

    // Ticket 111 € + nachgebuchte Zusatzbuchung 15 € = 126 €
    static async Task<Setup> Seed(string status, decimal? paid)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true,
            StartDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(60), DateTimeKind.Utc), EndDate = DateTime.UtcNow.Date.AddDays(62),
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "asd", Price = 111 };
        var addon = new EventAdditionalBooking { Id = Guid.NewGuid(), EventId = ev.Id, Name = "asda", Price = 15 };
        ev.ParticipantCategories.Add(cat);
        ev.AdditionalBookings.Add(addon);
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = "max@example.com", CryptCode = "CODE1234",
            ParticipantCategoryId = cat.Id, Status = status, PaidAmount = paid, CreatedAt = DateTime.UtcNow.AddDays(-10),
            PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-10),
        };
        db.Registrations.Add(reg);
        db.RegistrationAddons.Add(new RegistrationAddon { Id = Guid.NewGuid(), RegistrationId = reg.Id, AdditionalBookingId = addon.Id, Status = "Booked" });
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
        return new Setup(db, ctrl, emailConfig, reg);
    }

    static async Task<string> Set(Setup s, decimal? amount, string slug = "testcon")
    {
        var result = await s.Ctrl.UpdatePaidAmount(slug, s.Reg.Id, new PaidAmountRequest(amount), default);
        Assert.IsType<NoContentResult>(result);
        return (await s.Db.Registrations.AsNoTracking().SingleAsync()).Status;
    }

    [Theory]
    [InlineData("Paid", 126, 111, "PartialPayment")]      // reduziert: offener Rest → Teilzahlung (der gemeldete Fall)
    [InlineData("Paid", 126, null, "Confirmed")]          // geleert: keine Zahlung mehr
    [InlineData("Paid", 126, 0, "Confirmed")]
    [InlineData("PartialPayment", 111, 126, "Paid")]      // Rest nachgetragen (Haken) → bezahlt
    [InlineData("Confirmed", null, 50, "PartialPayment")]
    [InlineData("Confirmed", null, 130, "Paid")]          // Überzahlung zählt als bezahlt
    [InlineData("PartialPayment", 50, 111, "PartialPayment")] // Nachbuchung zählt mit: 111 von 126 reicht nicht
    public async Task StatusFollowsPaidAmount(string status, int? paid, int? amount, string expected)
    {
        var s = await Seed(status, (decimal?)paid);
        Assert.Equal(expected, await Set(s, (decimal?)amount));
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Waitlisted")]
    [InlineData("Cancelled")]
    [InlineData("Transferred")]
    public async Task UnconfirmedOrInvalidTickets_KeepTheirStatus(string status)
    {
        var s = await Seed(status, null);
        Assert.Equal(status, await Set(s, 126));
    }

    [Fact]
    public async Task RaisingToPaid_SendsStatusMail_ReducingDoesNot()
    {
        var s = await Seed("PartialPayment", 111);
        await Set(s, 126);
        await s.EmailConfig.Received(1).GetRuleAsync("StatusChange:Paid", Arg.Any<CancellationToken>());

        s.EmailConfig.ClearReceivedCalls();
        await Set(s, 111);
        await s.EmailConfig.DidNotReceive().GetRuleAsync(Arg.Is<string>(k => k.StartsWith("StatusChange:")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FreeTicket_StaysPaid_WhenAmountCleared()
    {
        var s = await Seed("Paid", 0);
        var cat = await s.Db.EventParticipantCategories.SingleAsync();
        cat.Price = 0;
        s.Db.RegistrationAddons.RemoveRange(s.Db.RegistrationAddons);
        await s.Db.SaveChangesAsync();
        Assert.Equal("Paid", await Set(s, null));
    }

    [Fact]
    public async Task WrongEvent_NotFound()
    {
        var s = await Seed("Paid", 126);
        Assert.IsType<NotFoundResult>(await s.Ctrl.UpdatePaidAmount("anderes-event", s.Reg.Id, new PaidAmountRequest(111), default));
        Assert.Equal(126, (await s.Db.Registrations.AsNoTracking().SingleAsync()).PaidAmount);
    }
}
