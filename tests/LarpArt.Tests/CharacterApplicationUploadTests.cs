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

// Bewerbungen gibt es nur zu einer Buchung. Zu große, nicht unterstützte und unlesbare Bilder werden je Bild gemeldet.
public class CharacterApplicationUploadTests : IDisposable
{
    private readonly string _uploads = Path.Combine(Path.GetTempPath(), "larpart-upload-tests-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_uploads)) Directory.Delete(_uploads, true);
    }

    private (CharacterApplicationsController ctrl, AppDbContext db) Create()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["UploadsPath"] = _uploads }).Build();
        var ev = new Event { Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", MaxApplicationsPerRegistration = 2 };
        db.AddRange(ev, new Registration { Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "M", Email = "max@example.com", CryptCode = "TESTCODE" });
        db.SaveChanges();
        var (outbox, templates, emailConfig) = (Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>());
        var ctrl = new CharacterApplicationsController(db, config, outbox, templates,
            new FileStorageService(config), emailConfig, Substitute.For<IPermissionService>(),
            new LarpArt.Api.Services.RegistrationMailer(db, config, outbox, templates, emailConfig), Substitute.For<IPaymentRecipientService>());
        return (ctrl, db);
    }

    private static IFormFile File(string name, byte[] content, long? claimedLength = null) =>
        new FormFile(new MemoryStream(content), 0, claimedLength ?? content.Length, "image", name);

    private static byte[] Png()
    {
        using var image = NetVips.Image.Black(10, 10, bands: 3);
        return image.PngsaveBuffer();
    }

    private static CharacterApplicationRequest Request(IFormFile? image1 = null, IFormFile? image2 = null) => new()
    {
        Email = "max@example.com", Code = "TESTCODE", Description = "<p>Mein Charakter</p>", Images = new[] { image1, image2 }.OfType<IFormFile>().ToList(),
    };

    private static (string code, int image) Problem(IActionResult result)
    {
        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var json = JsonDocument.Parse(JsonSerializer.Serialize(bad.Value)).RootElement;
        return (json.GetProperty("code").GetString()!, json.GetProperty("image").GetInt32());
    }

    [Fact]
    public async Task UnsupportedFormat_IsReportedForThatImage()
    {
        var (ctrl, _) = Create();
        var result = await ctrl.Submit(Request(File("a.png", Png()), File("foto.heic", [1, 2, 3])), CancellationToken.None);
        Assert.Equal(("imageUnsupported", 2), Problem(result));
    }

    [Fact]
    public async Task TooLargeImage_IsReportedBeforeSaving()
    {
        var (ctrl, _) = Create();
        var result = await ctrl.Submit(Request(File("riesig.jpg", [1, 2, 3], claimedLength: 20L * 1024 * 1024)), CancellationToken.None);
        Assert.Equal(("imageTooLarge", 1), Problem(result));
        Assert.False(Directory.Exists(Path.Combine(_uploads, "applications")) && Directory.EnumerateFiles(Path.Combine(_uploads, "applications")).Any());
    }

    [Fact]
    public async Task UnreadableImage_IsReported_AndEarlierImagesAreRemoved()
    {
        var (ctrl, db) = Create();
        var result = await ctrl.Submit(Request(File("ok.png", Png()), File("kaputt.jpg", "kein bild"u8.ToArray())), CancellationToken.None);
        Assert.Equal(("imageUnreadable", 2), Problem(result));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_uploads, "applications")));
        Assert.Empty(db.CharacterApplications);
    }

    [Fact]
    public async Task ValidImage_IsSaved()
    {
        var (ctrl, db) = Create();
        var result = await ctrl.Submit(Request(File("ok.png", Png())), CancellationToken.None);
        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(result).StatusCode);
        var app = Assert.Single(db.CharacterApplications);
        Assert.StartsWith("/uploads/applications/", Assert.Single(app.ImageUrls));
        Assert.Equal(db.Registrations.Single().Id, app.RegistrationId);
    }

    [Fact]
    public async Task WithoutMatchingBooking_IsRejectedBeforeSavingAnything()
    {
        var (ctrl, db) = Create();
        var bodies = new List<string>();
        foreach (var (email, code) in new[] { ("max@example.com", "FALSCH"), ("andere@example.com", "TESTCODE"), ("max@example.com", null) })
        {
            var request = Request(File("ok.png", Png()));
            (request.Email, request.Code) = (email, code);
            bodies.Add(JsonSerializer.Serialize(Assert.IsType<NotFoundObjectResult>(await ctrl.Submit(request, CancellationToken.None)).Value));
        }

        // Dieselbe Antwort, egal ob E-Mail oder Code nicht passt
        Assert.Contains("bookingNotFound", Assert.Single(bodies.Distinct()));
        Assert.Empty(db.CharacterApplications);
        Assert.False(Directory.Exists(Path.Combine(_uploads, "applications")) && Directory.EnumerateFiles(Path.Combine(_uploads, "applications")).Any());
    }

    // Gelöschte Buchungen gelten wie in „Meine Buchung“ als nicht vorhanden, auch wenn das Formular schon offen war
    [Fact]
    public async Task DeletedBooking_IsTreatedAsNotFound_UntilItIsRestored()
    {
        var (ctrl, db) = Create();
        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(await ctrl.Submit(Request(), CancellationToken.None)).StatusCode);
        var app = db.CharacterApplications.Single();
        db.Registrations.Single().IsDeleted = true;
        db.SaveChanges();

        var wrongCode = Request();
        wrongCode.Code = "FALSCH";
        var unknown = JsonSerializer.Serialize(Assert.IsType<NotFoundObjectResult>(await ctrl.Submit(wrongCode, CancellationToken.None)).Value);
        var edit = Request(File("ok.png", Png()));
        (edit.ApplicationId, edit.Description) = (app.Id, "<p>Geändert</p>");
        foreach (var request in new[] { Request(File("ok.png", Png())), edit })
            // Dieselbe Antwort wie bei einem falschen Code
            Assert.Equal(unknown, JsonSerializer.Serialize(Assert.IsType<NotFoundObjectResult>(await ctrl.Submit(request, CancellationToken.None)).Value));
        var withdraw = await ctrl.Withdraw(app.Id, new WithdrawApplicationRequest("max@example.com", "TESTCODE"), CancellationToken.None);
        Assert.Contains("bookingNotFound", JsonSerializer.Serialize(Assert.IsType<NotFoundObjectResult>(withdraw).Value));

        // Nichts gespeichert, geändert oder gelöscht, auch keine Bilder
        Assert.Equal("<p>Mein Charakter</p>", Assert.Single(db.CharacterApplications.AsNoTracking()).Description);
        Assert.False(Directory.Exists(Path.Combine(_uploads, "applications")) && Directory.EnumerateFiles(Path.Combine(_uploads, "applications")).Any());

        db.Registrations.Single().IsDeleted = false;
        db.SaveChanges();
        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(await ctrl.Submit(Request(), CancellationToken.None)).StatusCode);
    }

    // Stornierte und übertragene Buchungen: nichts Neues und keine Änderungen, zurückziehen geht (Angaben löschen)
    [Theory]
    [InlineData("Cancelled")]
    [InlineData("Transferred")]
    public async Task InactiveBooking_OnlyAllowsWithdrawing(string status)
    {
        var (ctrl, db) = Create();
        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(await ctrl.Submit(Request(), CancellationToken.None)).StatusCode);
        var app = db.CharacterApplications.Single();
        db.Registrations.Single().Status = status;
        db.SaveChanges();

        var edit = Request(File("ok.png", Png()));
        (edit.ApplicationId, edit.Description) = (app.Id, "<p>Geändert</p>");
        foreach (var request in new[] { Request(File("ok.png", Png())), edit })
            Assert.Contains("booking_inactive", JsonSerializer.Serialize(Assert.IsType<ConflictObjectResult>(await ctrl.Submit(request, CancellationToken.None)).Value));
        Assert.Equal("<p>Mein Charakter</p>", Assert.Single(db.CharacterApplications.AsNoTracking()).Description);
        Assert.False(Directory.Exists(Path.Combine(_uploads, "applications")) && Directory.EnumerateFiles(Path.Combine(_uploads, "applications")).Any());

        Assert.IsType<NoContentResult>(await ctrl.Withdraw(app.Id, new WithdrawApplicationRequest("max@example.com", "TESTCODE"), CancellationToken.None));
        Assert.Empty(db.CharacterApplications.AsNoTracking());
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Waitlisted")]
    [InlineData("Confirmed")]
    [InlineData("Paid")]
    public async Task ActiveBooking_CanApplyAndEdit(string status)
    {
        var (ctrl, db) = Create();
        db.Registrations.Single().Status = status;
        db.SaveChanges();
        // Schreibweise von E-Mail und Code ist egal, wie beim Öffnen des Formulars
        var request = Request();
        (request.Email, request.Code) = (" MAX@example.com ", " testcode ");

        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(await ctrl.Submit(request, CancellationToken.None)).StatusCode);

        // Danach lässt sie sich ändern, ohne Buchung nicht
        var app = db.CharacterApplications.Single();
        request.ApplicationId = app.Id;
        request.Description = "<p>Geändert</p>";
        Assert.IsType<OkObjectResult>(await ctrl.Submit(request, CancellationToken.None));
        request.Code = "FALSCH";
        Assert.IsType<NotFoundObjectResult>(await ctrl.Submit(request, CancellationToken.None));
        Assert.Equal("<p>Geändert</p>", db.CharacterApplications.Single().Description);
    }
}
