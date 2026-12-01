using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using NetVips;
using Xunit;

namespace LarpArt.Tests;

// "Mediathek optimieren": nur eigene Bilder, nie Grundrisse, interne Ablagen oder Addon-Ordner; Dateien erst fertig schreiben, dann ersetzen.
public class OptimizeImagesTests : IDisposable
{
    private readonly string uploads = Directory.CreateTempSubdirectory("larpart-optimize-").FullName;

    public void Dispose() => Directory.Delete(uploads, recursive: true);

    private async Task<(int Processed, int Skipped, string[] Errors)> RunAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["UploadsPath"] = uploads }).Build();
        var admin = new AdminController(null!, null!, null!, null!, null!, null!, config, null!, null!);
        var body = JsonSerializer.SerializeToElement(((OkObjectResult)await admin.OptimizeExistingImages(default)).Value);
        return (body.GetProperty("processed").GetInt32(), body.GetProperty("skipped").GetInt32(),
            body.GetProperty("errors").EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private string SavePng(string relativePath, int width)
    {
        var path = Path.Combine(uploads, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ImageDecoding.Detect([]); // Einstellungen von libvips setzen (statischer Konstruktor)
        using var image = Image.Black(width, 10, bands: 3);
        File.WriteAllBytes(path, image.PngsaveBuffer());
        return path;
    }

    private static int WidthOf(string path)
    {
        using var image = Image.NewFromBuffer(File.ReadAllBytes(path));
        return image.Width;
    }

    [Theory]
    [InlineData("bild.png")]
    [InlineData("characters/held.png")]
    [InlineData("applications/portrait.png")]
    [InlineData("camp-groups/wappen.png")]
    public async Task Own_images_are_shrunk(string path)
    {
        var file = SavePng(path, 3000);
        var (processed, _, errors) = await RunAsync();
        Assert.Equal(1, processed);
        Assert.Empty(errors);
        Assert.Equal(1920, WidthOf(file));
    }

    [Theory]
    [InlineData("location-area-bg/grundriss.png")]
    [InlineData("distribution-bg/lageplan.png")]
    [InlineData("_orga/scan.png")]
    [InlineData("_downloads/karte.png")]
    [InlineData("locations/0f3a/plan.png")]
    [InlineData("fonts/x.png")]
    [InlineData("pnp-display/0f3a/karte.png")]
    [InlineData("planner/0f3a/karte.png")]
    [InlineData("neues-addon/karte.png")]
    [InlineData("characters/unterordner/karte.png")]
    public async Task Other_folders_are_never_touched(string path)
    {
        var file = SavePng(path, 3000);
        var before = await File.ReadAllBytesAsync(file);
        var (processed, skipped, errors) = await RunAsync();
        Assert.Equal((0, 0), (processed, skipped));
        Assert.Empty(errors);
        Assert.Equal(before, await File.ReadAllBytesAsync(file));
    }

    [Fact]
    public async Task Broken_files_and_meta_stay_and_no_temp_files_remain()
    {
        SavePng("bild.png", 2000);
        var broken = Path.Combine(uploads, "kaputt.jpg");
        await File.WriteAllTextAsync(broken, "kein Bild");
        var meta = Path.Combine(uploads, "bild.png.meta");
        await File.WriteAllTextAsync(meta, "{}");

        var (processed, _, errors) = await RunAsync();

        Assert.Equal(1, processed);
        Assert.Contains("kaputt.jpg", Assert.Single(errors));
        Assert.Equal("kein Bild", await File.ReadAllTextAsync(broken));
        Assert.Equal("{}", await File.ReadAllTextAsync(meta));
        Assert.Equal(3, Directory.GetFiles(uploads, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task Original_stays_when_it_cannot_be_replaced()
    {
        if (!OperatingSystem.IsWindows()) return;   // unter Linux verhindert eine geöffnete Datei das Ersetzen nicht
        var file = SavePng("bild.png", 2000);
        var before = await File.ReadAllBytesAsync(file);
        await using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Single((await RunAsync()).Errors);
        Assert.Equal(before, await File.ReadAllBytesAsync(file));
        Assert.Single(Directory.GetFiles(uploads));
    }
}
