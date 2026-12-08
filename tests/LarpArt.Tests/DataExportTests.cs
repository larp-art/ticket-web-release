using System.IO.Compression;
using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// DSGVO-Auskunft: Inhalt des Exports (eigene Daten ja, Geheimnisse und fremde Daten nein), Selbstauskunft auf "Meine Buchung"
// (Link per Mail, Token nur gehasht, einmalig, befristet, eine Anforderung pro Stunde) und das Recht für den Admin-Export.
public class DataExportTests
{
    private const string Mail = "max@example.com";

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (Event ev, Registration reg) Seed(AppDbContext db)
    {
        var category = Guid.NewGuid();
        var ev = new Event { Id = Guid.NewGuid(), Title = "Sommerlarp", Slug = "sommerlarp", IsPublished = true };
        db.Events.Add(ev);
        db.EventParticipantCategories.Add(new EventParticipantCategory { Id = category, EventId = ev.Id, Name = "Spieler", Price = 120 });
        var field = new RegistrationField { Id = Guid.NewGuid(), EventId = ev.Id, Label = "Allergien" };
        db.RegistrationFields.Add(field);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Muster", Email = Mail, Address = "Weg 1",
            BirthDate = new DateTime(1990, 5, 1), ParticipantCategoryId = category, CryptCode = "GEHEIM42", Status = "Paid",
            PaidAmount = 120, AssignedGroup = "Nordlicht", AssignedRoom = "Zimmer 3", CheckedIn = true,
            TransferNote = "an Erika, erika@example.com",
            CustomFieldAnswersJson = $$"""{"{{field.Id}}":"Nüsse"}""",
        };
        db.Registrations.Add(reg);
        db.CharacterApplications.Add(new CharacterApplication { Id = Guid.NewGuid(), RegistrationId = reg.Id, Name = "Max", Email = Mail, Title = "Waldläufer", Description = "Text" });
        // Andere Person im selben Event — darf nicht in der Auskunft landen
        db.Registrations.Add(new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Erika", LastName = "Fremd", Email = "erika@example.com",
            Address = "Gasse 2", ParticipantCategoryId = category, CryptCode = "FREMD123",
        });
        db.EmailOutbox.Add(new EmailOutbox { Id = Guid.NewGuid(), To = Mail, Subject = "Dein Ticket GEHEIM42", HtmlBody = "<p>Zugangscode GEHEIM42</p>", Status = "Sent" });
        db.EmailOutbox.Add(new EmailOutbox { Id = Guid.NewGuid(), To = "erika@example.com", Subject = "Erikas Mail", HtmlBody = "x", Status = "Sent" });
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), SiteName = "Testorga" });
        db.SaveChanges();
        return (ev, reg);
    }

    private static void SeedAccount(AppDbContext db)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(), UserName = Mail, NormalizedUserName = Mail.ToUpperInvariant(), Email = Mail,
            NormalizedEmail = Mail.ToUpperInvariant(), FirstName = "Max", LastName = "Muster",
            PasswordHash = "PASSWORTHASH", SecurityStamp = "SICHERHEITSSTEMPEL", TwoFactorEnabled = true, TwoFactorMethod = "app",
        };
        db.Users.Add(user);
        db.UserTokens.Add(new IdentityUserToken<Guid> { UserId = user.Id, LoginProvider = "[AspNetUserStore]", Name = "AuthenticatorKey", Value = "TOTPSCHLUESSEL" });
        db.TrustedDevices.Add(new TrustedDevice { UserId = user.Id, TokenHash = "GERAETEHASH", Label = "Firefox unter Windows", ExpiresAt = DateTime.UtcNow.AddDays(30) });
        db.SaveChanges();
    }

    [Fact]
    public async Task Export_ContainsOwnData_WithoutSecretsOrOtherPeople()
    {
        using var db = CreateDb();
        Seed(db);
        SeedAccount(db);

        var json = await PersonalDataExport.BuildJsonAsync(db, "MAX@example.com ", "https://larp.example", DateTime.UtcNow);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("Testorga", root.GetProperty("meta").GetProperty("siteName").GetString());
        Assert.Equal(Mail, root.GetProperty("meta").GetProperty("email").GetString());
        var reg = Assert.Single(root.GetProperty("registrations").EnumerateArray());
        Assert.Equal("Sommerlarp", reg.GetProperty("event").GetProperty("title").GetString());
        Assert.Equal("Nordlicht", reg.GetProperty("assignedGroup").GetString());
        Assert.Equal("Allergien", reg.GetProperty("customFields")[0].GetProperty("field").GetString());
        Assert.Single(reg.GetProperty("characterApplications").EnumerateArray());
        Assert.Equal("Firefox unter Windows", root.GetProperty("account").GetProperty("trustedDevices")[0].GetProperty("label").GetString());
        var mail = Assert.Single(root.GetProperty("emails").EnumerateArray());
        Assert.Equal("Dein Ticket ••••••", mail.GetProperty("subject").GetString());

        foreach (var forbidden in new[] { "PASSWORTHASH", "SICHERHEITSSTEMPEL", "TOTPSCHLUESSEL", "GERAETEHASH", "GEHEIM42", "Erika", "erika@", "FREMD123" })
            Assert.DoesNotContain(forbidden, json);
    }

    [Fact]
    public async Task Zip_ContainsJsonAndEncodedHtml()
    {
        using var db = CreateDb();
        var (_, reg) = Seed(db);
        reg.CharacterName = "<script>alert(1)</script>";
        db.SaveChanges();

        var zip = PersonalDataExport.Zip(await PersonalDataExport.BuildJsonAsync(db, Mail, "https://larp.example", DateTime.UtcNow));

        using var archive = new ZipArchive(new MemoryStream(zip));
        Assert.Equal(["auskunft.json", "auskunft.html"], archive.Entries.Select(e => e.FullName));
        using var html = new StreamReader(archive.GetEntry("auskunft.html")!.Open());
        var text = html.ReadToEnd();
        Assert.Contains("Anmeldungen (Tickets)", text);
        Assert.DoesNotContain("<script>", text);
    }

    [Theory]
    [InlineData("max@example.com", "m***@e***.com")]
    [InlineData("a@b.de", "a***@b***.de")]
    [InlineData("kaputt", "***")]
    public void MaskEmail_HidesMostOfTheAddress(string input, string expected) =>
        Assert.Equal(expected, PersonalDataExport.MaskEmail(input));

    // ── Selbstauskunft auf "Meine Buchung" ────────────────────────────────────

    private static (TicketPortalController ctrl, IEmailService mail) Portal(AppDbContext db)
    {
        var mail = Substitute.For<IEmailService>();
        var templates = Substitute.For<IEmailTemplateService>();
        templates.DataExportLink(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(c => new EmailContent("Deine gespeicherten Daten", $"<a href=\"{c.ArgAt<string>(1)}\">Daten herunterladen</a>"));
        var ctrl = new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, Substitute.For<IEmailOutboxService>(),
            templates, Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        return (ctrl, mail);
    }

    private static string SentToken(IEmailService mail)
    {
        var html = (string)mail.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IEmailService.SendAsync)).GetArguments()[2]!;
        return System.Text.RegularExpressions.Regex.Match(html, "#([A-Za-z0-9_-]+)\"").Groups[1].Value;
    }

    [Fact]
    public async Task RequestDataExport_SendsLinkToTicketAddress_StoresOnlyHash()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, mail) = Portal(db);

        var result = await ctrl.RequestDataExport(new DataExportRequestBody(Mail, "geheim42"), NullLogger<TicketPortalController>.Instance, default);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Contains("m***@e***.com", JsonSerializer.Serialize(ok.Value));
        await mail.Received(1).SendAsync(Mail, Arg.Any<string>(), Arg.Is<string>(h => h.Contains("/meine-daten#")), Arg.Any<CancellationToken>());
        var token = SentToken(mail);
        Assert.NotEmpty(token);
        var stored = Assert.Single(db.DataExportRequests);
        Assert.Equal(PersonalDataExport.HashToken(token), stored.TokenHash);
        Assert.NotEqual(token, stored.TokenHash);
        // Im Postausgang protokolliert, aber ohne das Token
        var logged = Assert.Single(db.EmailOutbox, e => e.EmailType == "DataExport");
        Assert.DoesNotContain(token, logged.HtmlBody);
    }

    [Fact]
    public async Task RequestDataExport_SecondRequestWithinAnHour_IsRejected()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, mail) = Portal(db);
        await ctrl.RequestDataExport(new DataExportRequestBody(Mail, "GEHEIM42"), NullLogger<TicketPortalController>.Instance, default);

        var second = await ctrl.RequestDataExport(new DataExportRequestBody(Mail, "GEHEIM42"), NullLogger<TicketPortalController>.Instance, default);

        Assert.Equal(StatusCodes.Status429TooManyRequests, Assert.IsType<ObjectResult>(second).StatusCode);
        await mail.Received(1).SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RequestDataExport_FailedMail_IsReported_AndDoesNotStartTheCooldown()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, mail) = Portal(db);
        var broken = true;
        mail.SendAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(_ =>
            broken ? Task.FromException(new EmailSendException(EmailFailure.Server, "Interner Grund")) : Task.CompletedTask);
        Task<IActionResult> Request() =>
            ctrl.RequestDataExport(new DataExportRequestBody(Mail, "GEHEIM42"), NullLogger<TicketPortalController>.Instance, default);

        var failed = Assert.IsType<ObjectResult>(await Request());

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, failed.StatusCode);
        var body = JsonSerializer.Serialize(failed.Value);
        Assert.Contains("mail_failed", body);
        Assert.DoesNotContain("Interner Grund", body);
        Assert.Empty(db.DataExportRequests);
        var logged = Assert.Single(db.EmailOutbox, e => e.EmailType == "DataExport");
        Assert.Equal(("Failed", "Interner Grund", true), (logged.Status, logged.Error, logged.NoResend));

        broken = false;
        Assert.IsType<OkObjectResult>(await Request());
        Assert.Single(db.DataExportRequests);
    }

    [Fact]
    public async Task RequestDataExport_WrongCode_ReturnsNotFound()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, mail) = Portal(db);

        var result = await ctrl.RequestDataExport(new DataExportRequestBody(Mail, "FALSCH"), NullLogger<TicketPortalController>.Instance, default);

        Assert.IsType<NotFoundObjectResult>(result);
        Assert.Empty(db.DataExportRequests);
        await mail.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task DownloadDataExport_WorksOnce()
    {
        using var db = CreateDb();
        Seed(db);
        var (ctrl, mail) = Portal(db);
        await ctrl.RequestDataExport(new DataExportRequestBody(Mail, "GEHEIM42"), NullLogger<TicketPortalController>.Instance, default);
        var token = SentToken(mail);

        var first = await ctrl.DownloadDataExport(new DataExportDownloadBody(token), NullLogger<TicketPortalController>.Instance, default);
        var second = await ctrl.DownloadDataExport(new DataExportDownloadBody(token), NullLogger<TicketPortalController>.Instance, default);

        var file = Assert.IsType<FileContentResult>(first);
        Assert.Equal("application/zip", file.ContentType);
        Assert.IsType<NotFoundObjectResult>(second);
    }

    [Fact]
    public async Task DownloadDataExport_ExpiredOrUnknownToken_ReturnsNotFound()
    {
        using var db = CreateDb();
        Seed(db);
        const string token = "abgelaufenes-token";
        db.DataExportRequests.Add(new DataExportRequest
        {
            Email = Mail, TokenHash = PersonalDataExport.HashToken(token),
            CreatedAt = DateTime.UtcNow.AddHours(-25), ExpiresAt = DateTime.UtcNow.AddHours(-1),
        });
        db.SaveChanges();
        var (ctrl, _) = Portal(db);

        Assert.IsType<NotFoundObjectResult>(await ctrl.DownloadDataExport(new DataExportDownloadBody(token), NullLogger<TicketPortalController>.Instance, default));
        Assert.IsType<NotFoundObjectResult>(await ctrl.DownloadDataExport(new DataExportDownloadBody("gibt-es-nicht"), NullLogger<TicketPortalController>.Instance, default));
    }

    // ── Admin-Export in der Ticketverwaltung ──────────────────────────────────

    private static RegistrationsController Admin(AppDbContext db, UserPermissionsDto perms)
    {
        var permissions = Substitute.For<IPermissionService>();
        permissions.GetPermissionsAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>()).Returns(perms);
        return new RegistrationsController(db, Substitute.For<IConfiguration>(), Substitute.For<IEmailOutboxService>(),
            Substitute.For<IEmailTemplateService>(), Substitute.For<IFileStorageService>(), Substitute.For<IEmailConfigService>(),
            permissions, Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(), null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "orga@example.com")], "test")) },
            },
        };
    }

    private static UserPermissionsDto Perms(bool admin, bool manageAll) =>
        new(admin, true, manageAll, false, false, false, false, false, false, false, []);

    [Fact]
    public async Task AdminDataExport_RequiresManageAllRegistrations()
    {
        using var db = CreateDb();
        var (ev, reg) = Seed(db);

        var denied = await Admin(db, Perms(false, false)).DataExport(ev.Slug, reg.Id, NullLogger<RegistrationsController>.Instance, default);
        var allowed = await Admin(db, Perms(false, true)).DataExport(ev.Slug, reg.Id, NullLogger<RegistrationsController>.Instance, default);
        var wrongEvent = await Admin(db, Perms(true, false)).DataExport("anderes-event", reg.Id, NullLogger<RegistrationsController>.Instance, default);

        Assert.IsType<ForbidResult>(denied);
        Assert.Equal("application/zip", Assert.IsType<FileContentResult>(allowed).ContentType);
        Assert.IsType<NotFoundResult>(wrongEvent);
    }
}
