using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Bilder in Bewerbungen: zu große, nicht unterstützte und unlesbare Bilder werden je Bild gemeldet.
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
        var ctrl = new CharacterApplicationsController(db, config, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(),
            new FileStorageService(config), Substitute.For<IEmailConfigService>(), Substitute.For<IPermissionService>());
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
        Email = "max@example.com", Description = "<p>Mein Charakter</p>", Image1 = image1, Image2 = image2,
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
        Assert.StartsWith("/uploads/applications/", app.Image1Url);
    }
}
