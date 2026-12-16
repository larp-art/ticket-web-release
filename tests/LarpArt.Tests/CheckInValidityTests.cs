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

// Web-Check-In und „an der Tür bezahlt“: Ein gelöschtes Ticket behält seinen Status. Ohne eigene Prüfung ließ sich ein
// gelöschtes, bezahltes Ticket einchecken und ein storniertes oder übertragenes an der Tür wieder auf „bezahlt“ setzen.
// Die App lehnt beides schon ab (CheckInSyncService), die Web-Ansicht muss dieselbe Regel haben.
public class CheckInValidityTests
{
    static async Task<(AppDbContext Db, Registration Reg)> Seed(string status, bool deleted = false)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true,
            StartDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(60), DateTimeKind.Utc), EndDate = DateTime.UtcNow.Date.AddDays(62),
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 100 };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = "max@example.com", CryptCode = "CODE1234",
            ParticipantCategoryId = cat.Id, Status = status, PaidAmount = status == "Paid" ? 100 : null,
            IsDeleted = deleted, DeletedAt = deleted ? DateTime.UtcNow : null,
            CreatedAt = DateTime.UtcNow.AddDays(-10), PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-10),
        };
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();
        return (db, reg);
    }

    static CheckInController CheckIn(AppDbContext db) =>
        new(db, Substitute.For<IPermissionService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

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
    public async Task PaidTicket_IsCheckedIn()
    {
        var (db, reg) = await Seed("Paid");
        Assert.IsType<OkObjectResult>(await CheckIn(db).CheckIn("testcon", reg.Id, default));
        Assert.True((await db.Registrations.AsNoTracking().SingleAsync()).CheckedIn);
    }

    [Theory]
    [InlineData("Paid", true)]          // gelöscht, Status steht noch auf bezahlt
    [InlineData("Cancelled", false)]
    [InlineData("Transferred", false)]
    [InlineData("Waitlisted", false)]
    public async Task InvalidTicket_IsNotCheckedIn(string status, bool deleted)
    {
        var (db, reg) = await Seed(status, deleted);
        Assert.IsType<ConflictObjectResult>(await CheckIn(db).CheckIn("testcon", reg.Id, default));
        Assert.False((await db.Registrations.AsNoTracking().SingleAsync()).CheckedIn);
        var op = await db.CheckInOperations.AsNoTracking().SingleAsync();
        Assert.Equal("Rejected", op.Result);
        Assert.Equal("TicketInvalid", op.Code);
    }

    [Theory]
    [InlineData("Confirmed", true)]     // gelöscht
    [InlineData("Cancelled", false)]
    [InlineData("Transferred", false)]
    public async Task InvalidTicket_IsNotMarkedPaidAtTheDoor(string status, bool deleted)
    {
        var (db, reg) = await Seed(status, deleted);
        var result = await Registrations(db).MarkPaidAtCheckIn("testcon", reg.Id, new CheckInPaymentRequest(WaiveSurcharge: false), default);
        Assert.IsType<ConflictObjectResult>(result);
        var after = await db.Registrations.AsNoTracking().SingleAsync();
        Assert.Equal(status, after.Status);
        Assert.Null(after.PaidAmount);
    }

    [Fact]
    public async Task ConfirmedTicket_IsMarkedPaidAtTheDoor()
    {
        var (db, reg) = await Seed("Confirmed");
        Assert.IsType<OkObjectResult>(await Registrations(db).MarkPaidAtCheckIn("testcon", reg.Id, new CheckInPaymentRequest(WaiveSurcharge: false), default));
        Assert.Equal("Paid", (await db.Registrations.AsNoTracking().SingleAsync()).Status);
    }
}
