using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>"Meine Buchung": Gelöschte Buchungen gelten überall als nicht vorhanden. Stornierte und übertragene lassen sich
/// ansehen, aber nicht mehr ändern (409 booking_inactive).</summary>
public class TicketPortalInactiveTests
{
    private const string Email = "max@example.com";
    private const string Code = "TESTCODE";
    private const string TransferToken = "uebertragungs-token";

    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IEmailService mail = Substitute.For<IEmailService>();
    private readonly IEmailTemplateService templates = Substitute.For<IEmailTemplateService>();
    private readonly Guid booked = Guid.NewGuid();
    private readonly Guid free = Guid.NewGuid();

    private async Task<Registration> SeedAsync(string status = "Confirmed", bool deleted = false)
    {
        templates.DataExportLink(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>()).Returns(new EmailContent("Deine Daten", "<p>Link</p>"));
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true, CharacterEditEnabled = true,
            StartDate = DateTime.UtcNow.AddDays(60), EndDate = DateTime.UtcNow.AddDays(62),
        };
        var category = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80 };
        ev.ParticipantCategories.Add(category);
        foreach (var (id, name) in new[] { (booked, "Frühstück"), (free, "Bettwäsche") })
            ev.AdditionalBookings.Add(new EventAdditionalBooking { Id = id, EventId = ev.Id, Name = name, Price = 20, IsAvailableForSelfService = true });
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Müller", Email = Email, CryptCode = Code,
            ParticipantCategoryId = category.Id, Status = status, IsDeleted = deleted, PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-2),
            TransferTokenHash = PersonalDataExport.HashToken(TransferToken), TransferRequestName = "Erika M.", TransferRequestEmail = "erika@example.com",
        };
        db.Registrations.Add(reg);
        db.RegistrationAddons.Add(new RegistrationAddon { Id = Guid.NewGuid(), RegistrationId = reg.Id, AdditionalBookingId = booked, Status = "Booked" });
        db.CharacterApplications.Add(new CharacterApplication { Id = Guid.NewGuid(), RegistrationId = reg.Id, Status = "Rejected" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return reg;
    }

    private TicketPortalController Portal()
    {
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        return new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, Substitute.For<IEmailOutboxService>(),
            templates, emailConfig, Substitute.For<IPaymentRecipientService>());
    }

    private Task<IActionResult> CallAsync(string action, string code = Code)
    {
        var portal = Portal();
        return action switch
        {
            "Buchung ansehen" => portal.GetMyBooking(Email, code, default),
            "Charakter ansehen" => portal.GetCharacter(Email, code, default),
            "Zusatzbuchungen ansehen" => portal.GetAvailableAddons(Email, code, default),
            "Charakter ändern" => portal.UpdateCharacter(new UpdateCharacterRequest(Email, code, null, "Neu", null, null, null), default),
            "Charaktertyp ändern" => portal.UpdateCharacterType(new UpdateCharacterTypeRequest(Email, code, "Magier"), default),
            "Stornieren" => portal.UpdateBookingStatus(new UpdateBookingStatusRequest(Email, code, "Cancelled"), default),
            "Übertragen" => portal.UpdateBookingStatus(new UpdateBookingStatusRequest(Email, code, "Transferred", "Neu N.", "neu@example.com"), default),
            "Übertragung zurücknehmen" => portal.WithdrawTransferRequest(new PaymentDataRequestBody(Email, code), default),
            "Zusatzbuchung buchen" => portal.BookAddon(new BookAddonRequest(Email, code, free), default),
            "Zusatzbuchung absagen" => portal.CancelAddon(booked, Email, code, default),
            "Zahlungsdaten anfordern" => portal.RequestPaymentData(new PaymentDataRequestBody(Email, code), default),
            "Datenauskunft" => portal.RequestDataExport(new DataExportRequestBody(Email, code), NullLogger<TicketPortalController>.Instance, default),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };
    }

    private static JsonElement Json(object? value) => JsonDocument.Parse(JsonSerializer.Serialize(value)).RootElement;

    private async Task AssertUnchangedAsync(Registration before)
    {
        db.ChangeTracker.Clear();
        var reg = await db.Registrations.SingleAsync();
        Assert.Equal((before.Status, before.CharacterName, before.CharacterType, before.TransferTokenHash, before.TransferRequestEmail),
            (reg.Status, reg.CharacterName, reg.CharacterType, reg.TransferTokenHash, reg.TransferRequestEmail));
        Assert.Null(reg.AddonCancellationFee);
        Assert.Equal(booked, (await db.RegistrationAddons.SingleAsync()).AdditionalBookingId);
        Assert.Empty(await db.RegistrationCharacterChanges.ToListAsync());
        Assert.Empty(mail.ReceivedCalls());
    }

    public static TheoryData<string> Everything =>
    [
        "Buchung ansehen", "Charakter ansehen", "Zusatzbuchungen ansehen", "Charakter ändern", "Charaktertyp ändern", "Stornieren", "Übertragen",
        "Übertragung zurücknehmen", "Zusatzbuchung buchen", "Zusatzbuchung absagen", "Zahlungsdaten anfordern", "Datenauskunft",
    ];

    [Theory]
    [MemberData(nameof(Everything))]
    public async Task Deleted_booking_looks_like_a_wrong_code(string action)
    {
        var reg = await SeedAsync(deleted: true);
        var wrongCode = Assert.IsType<NotFoundObjectResult>(await CallAsync(action, "FALSCH"));
        var deleted = Assert.IsType<NotFoundObjectResult>(await CallAsync(action));
        Assert.Equal(wrongCode.Value, deleted.Value);
        await AssertUnchangedAsync(reg);
    }

    [Theory]
    [MemberData(nameof(Everything))]
    public async Task Booking_without_access_code_cannot_be_opened_without_code(string action)
    {
        var reg = await SeedAsync();
        (await db.Registrations.SingleAsync()).CryptCode = "";
        await db.SaveChangesAsync();
        Assert.True(await CallAsync(action, " ") is NotFoundObjectResult or BadRequestResult);
        await AssertUnchangedAsync(reg);
    }

    public static TheoryData<string, string> Changes()
    {
        var data = new TheoryData<string, string>();
        foreach (var status in new[] { "Cancelled", "Transferred" })
            foreach (var action in new[] { "Charaktertyp ändern", "Stornieren", "Übertragen", "Übertragung zurücknehmen",
                         "Zusatzbuchung buchen", "Zusatzbuchung absagen", "Zahlungsdaten anfordern" })
                data.Add(action, status);
        return data;
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Cancelled_and_transferred_bookings_cannot_be_changed(string action, string status)
    {
        var reg = await SeedAsync(status);
        var problem = Json(Assert.IsType<ConflictObjectResult>(await CallAsync(action)).Value);
        Assert.Equal("booking_inactive", problem.GetProperty("code").GetString());
        Assert.Contains(status == "Cancelled" ? "storniert" : "übertragen", problem.GetProperty("error").GetString());
        await AssertUnchangedAsync(reg);
    }

    [Theory]
    [InlineData("Buchung ansehen", "Cancelled")]
    [InlineData("Buchung ansehen", "Transferred")]
    [InlineData("Charakter ansehen", "Cancelled")]
    [InlineData("Zusatzbuchungen ansehen", "Transferred")]
    // Die Auskunft über die eigenen Daten gibt es auch nach dem Storno
    [InlineData("Datenauskunft", "Cancelled")]
    [InlineData("Datenauskunft", "Transferred")]
    public async Task Cancelled_and_transferred_bookings_can_still_be_viewed(string action, string status)
    {
        await SeedAsync(status);
        Assert.IsType<OkObjectResult>(await CallAsync(action));
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Confirmed")]
    [InlineData("Waitlisted")]
    public async Task Active_and_waitlisted_bookings_can_still_book_and_cancel_addons(string status)
    {
        await SeedAsync(status);
        Assert.IsType<OkObjectResult>(await CallAsync("Zusatzbuchung buchen"));
        Assert.IsType<OkObjectResult>(await CallAsync("Zusatzbuchung absagen"));
        Assert.Equal(free, (await db.RegistrationAddons.SingleAsync()).AdditionalBookingId);
        Assert.IsType<NoContentResult>(await CallAsync("Übertragung zurücknehmen"));
        Assert.Null((await db.Registrations.SingleAsync()).TransferTokenHash);
        Assert.IsType<OkObjectResult>(await CallAsync("Stornieren"));
        Assert.Equal("Cancelled", (await db.Registrations.SingleAsync()).Status);
    }

    [Fact]
    public async Task Transfer_link_of_a_deleted_booking_is_invalid()
    {
        await SeedAsync(deleted: true);
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), CancellationPolicyJson = new CancellationPolicy { Transfer = new CancellationStage { Enabled = true } }.ToJson() });
        await db.SaveChangesAsync();
        var portal = Portal();

        var problem = Json(Assert.IsType<NotFoundObjectResult>(await portal.GetTransferInfo(new TransferInfoRequest(TransferToken), default)).Value);
        Assert.Equal("transfer_invalid", problem.GetProperty("code").GetString());

        (await db.Registrations.SingleAsync()).IsDeleted = false;
        await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await portal.GetTransferInfo(new TransferInfoRequest(TransferToken), default));
    }
}
