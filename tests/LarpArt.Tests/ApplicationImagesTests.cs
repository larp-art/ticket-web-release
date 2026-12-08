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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Wie viele Bilder eine Bewerbung haben darf, stellt der Admin ein (Vorgabe 3, 0 = keine, nach oben offen).
public class ApplicationImagesTests : IDisposable
{
    private readonly string uploads = Path.Combine(Path.GetTempPath(), "larpart-image-tests-" + Guid.NewGuid());
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IConfiguration config;

    public ApplicationImagesTests()
    {
        config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["UploadsPath"] = uploads }).Build();
        var ev = new Event { Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", MaxApplicationsPerRegistration = 5 };
        db.AddRange(ev, new Registration { Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "M", Email = "max@example.com", CryptCode = "TESTCODE" });
        db.SaveChanges();
    }

    public void Dispose()
    {
        if (Directory.Exists(uploads)) Directory.Delete(uploads, true);
    }

    private CharacterApplicationsController Controller(HttpContext? http = null) => new(db, config, Substitute.For<IEmailOutboxService>(),
        Substitute.For<IEmailTemplateService>(), new FileStorageService(config), Substitute.For<IEmailConfigService>(), Substitute.For<IPermissionService>(),
        new LarpArt.Api.Services.RegistrationMailer(db, config, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>()),
        Substitute.For<IPaymentRecipientService>())
    {
        ControllerContext = new ControllerContext { HttpContext = http ?? new DefaultHttpContext() },
    };

    private static List<IFormFile> Files(int count)
    {
        using var image = NetVips.Image.Black(10, 10, bands: 3);
        var png = image.PngsaveBuffer();
        return Enumerable.Range(0, count).Select(i => (IFormFile)new FormFile(new MemoryStream(png), 0, png.Length, "images", $"bild{i}.png")).ToList();
    }

    private static CharacterApplicationRequest Request(int images = 0) => new()
    {
        Email = "max@example.com", Code = "TESTCODE", Description = "<p>Text</p>", Images = Files(images),
    };

    private void SetMax(int max)
    {
        var settings = db.SiteSettings.SingleOrDefault();
        if (settings == null) db.SiteSettings.Add(settings = new SiteSettings { Id = Guid.NewGuid() });
        settings.MaxApplicationImages = max;
        db.SaveChanges();
    }

    private async Task<CharacterApplication> SubmitAsync(CharacterApplicationRequest request)
    {
        var result = Assert.IsType<ObjectResult>(await Controller().Submit(request, default));
        Assert.Equal(StatusCodes.Status201Created, result.StatusCode);
        return db.CharacterApplications.Single(a => a.Id == JsonSerializer.SerializeToElement(result.Value, JsonSerializerOptions.Default).GetProperty("Id").GetGuid());
    }

    private static JsonElement Conflict(IActionResult result) => JsonSerializer.SerializeToElement(Assert.IsType<ConflictObjectResult>(result).Value);

    private List<string> Stored() => Directory.Exists(Path.Combine(uploads, "applications"))
        ? Directory.EnumerateFiles(Path.Combine(uploads, "applications")).Select(f => "/uploads/applications/" + Path.GetFileName(f)).Order().ToList() : [];

    [Theory]
    [InlineData(null, 3)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(12, 12)]
    public async Task Limit_comes_from_the_settings_and_defaults_to_three(int? setting, int expected)
    {
        if (setting is { } max) SetMax(max);

        var problem = Conflict(await Controller().Submit(Request(expected + 1), default));
        Assert.Equal(("imageLimit", expected), (problem.GetProperty("code").GetString(), problem.GetProperty("max").GetInt32()));
        Assert.Empty(db.CharacterApplications);
        Assert.Empty(Stored());

        var app = await SubmitAsync(Request(expected));
        Assert.Equal(expected, app.ImageUrls.Count);
        Assert.Equal(app.ImageUrls.Order(), Stored());
    }

    [Fact]
    public async Task Editing_removes_selected_images_and_appends_new_ones_in_order()
    {
        SetMax(5);
        var app = await SubmitAsync(Request(4));
        var before = app.ImageUrls.ToList();

        var edit = Request(2);
        (edit.ApplicationId, edit.RemoveImages) = (app.Id, [before[1]]);
        Assert.IsType<OkObjectResult>(await Controller().Submit(edit, default));

        Assert.Equal([before[0], before[2], before[3]], app.ImageUrls.Take(3));
        Assert.Equal(5, app.ImageUrls.Distinct().Count());
        Assert.Equal(app.ImageUrls.Order(), Stored());

        // Ohne Angaben zu Bildern bleiben alle
        var text = Request();
        (text.ApplicationId, text.Description) = (app.Id, "<p>Neu</p>");
        var all = app.ImageUrls.ToList();
        Assert.IsType<OkObjectResult>(await Controller().Submit(text, default));
        Assert.Equal(all, app.ImageUrls);
        Assert.Equal(all.Order(), Stored());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Lower_limit_keeps_existing_images_but_allows_no_new_ones(int lower)
    {
        SetMax(4);
        var app = await SubmitAsync(Request(4));
        var before = app.ImageUrls.ToList();
        SetMax(lower);

        var withNew = Request(1);
        (withNew.ApplicationId, withNew.RemoveImages) = (app.Id, [before[0]]);
        Assert.Equal("imageLimit", Conflict(await Controller().Submit(withNew, default)).GetProperty("code").GetString());
        Assert.Equal(before, app.ImageUrls);
        Assert.Equal(before.Order(), Stored());

        var textOnly = Request();
        textOnly.ApplicationId = app.Id;
        Assert.IsType<OkObjectResult>(await Controller().Submit(textOnly, default));
        Assert.Equal(before, app.ImageUrls);

        var removeOne = Request();
        (removeOne.ApplicationId, removeOne.RemoveImages) = (app.Id, [before[3]]);
        Assert.IsType<OkObjectResult>(await Controller().Submit(removeOne, default));
        Assert.Equal(before.Take(3), app.ImageUrls);
        Assert.DoesNotContain(before[3], Stored());
    }

    [Fact]
    public async Task Template_images_count_and_stay_until_the_last_application_is_gone()
    {
        var first = await SubmitAsync(Request(3));
        first.Reject();
        db.SaveChanges();
        var urls = first.ImageUrls.ToList();

        var tooMany = Request(1);
        (tooMany.ReuseFromId, tooMany.ReuseImages) = (first.Id, urls);
        Assert.Equal("imageLimit", Conflict(await Controller().Submit(tooMany, default)).GetProperty("code").GetString());

        // Nur Bilder der Vorlage zählen, andere Adressen werden ignoriert
        var request = Request(1);
        (request.ReuseFromId, request.ReuseImages) = (first.Id, [urls[2], urls[0], "/uploads/applications/fremd.png", "https://example.com/x.png"]);
        var second = await SubmitAsync(request);
        Assert.Equal([urls[0], urls[2]], second.ImageUrls.Take(2));
        Assert.Equal(3, second.ImageUrls.Count);

        // Zurückziehen löscht nur, was keine andere Bewerbung mehr hat
        var own = second.ImageUrls[2];
        Assert.IsType<NoContentResult>(await Controller().Withdraw(second.Id, new WithdrawApplicationRequest("max@example.com", "TESTCODE"), default));
        Assert.DoesNotContain(own, Stored());
        Assert.Equal(urls.Order(), Stored());
    }

    [Theory]
    [InlineData("image1", true)]
    [InlineData("image3", true)]
    [InlineData("removeImage2", false)]
    [InlineData("reuseImage1", false)]
    public async Task Page_from_before_the_change_is_refused_instead_of_losing_images(string field, bool file)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        var files = new FormFileCollection();
        if (file) files.Add(new FormFile(new MemoryStream([1]), 0, 1, field, "a.png"));
        http.Request.Form = new FormCollection(file ? [] : new Dictionary<string, StringValues> { [field] = "true" }, files);

        Assert.Equal("pageOutdated", Conflict(await Controller(http).Submit(Request(), default)).GetProperty("code").GetString());
        Assert.Empty(db.CharacterApplications);
    }

    [Fact]
    public async Task Current_form_fields_are_not_mistaken_for_the_old_page()
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { ["removeImages"] = "x", ["reuseImages"] = "y" },
            new FormFileCollection { new FormFile(new MemoryStream([1]), 0, 1, "images", "a.png") });
        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(await Controller(http).Submit(Request(1), default)).StatusCode);
    }

    // ── Echte Postgres ──

    [PostgresFact]
    public async Task Postgres_migration_keeps_every_image_in_order_and_sets_the_default()
    {
        await using var pg = await PostgresTestDb.CreateAsync();
        Guid full = Guid.NewGuid(), gap = Guid.NewGuid(), none = Guid.NewGuid();
        await using (var context = pg.Open())
        {
            var all = context.Database.GetMigrations().ToList();
            var index = all.FindIndex(m => m.EndsWith("_ApplicationImages"));
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(all[index - 1]);

            foreach (var (id, one, two, three) in new (Guid, string?, string?, string?)[] { (full, "/a", "/b", "/c"), (gap, null, "", "/z"), (none, null, null, null) })
                await context.Database.ExecuteSqlAsync($"""
                    INSERT INTO "CharacterApplications" ("Id", "Name", "Email", "Category", "CharacterType", "Description", "Status", "CreatedAt", "IsAdmitted", "Image1Url", "Image2Url", "Image3Url")
                    VALUES ({id}, 'Mia', 'mia@example.com', '', '', '', 'Pending', now(), false, {one}, {two}, {three})
                    """);
            await migrator.MigrateAsync();
        }

        await using (var check = pg.Open())
        {
            var images = await check.CharacterApplications.ToDictionaryAsync(a => a.Id, a => a.ImageUrls);
            Assert.Equal(["/a", "/b", "/c"], images[full]);
            Assert.Equal(["/z"], images[gap]);
            Assert.Empty(images[none]);
            // Die Prüfung vor dem Löschen einer Datei läuft in der Datenbank
            Assert.True(await check.CharacterApplications.AnyAsync(a => a.ImageUrls.Contains("/b")));
            Assert.False(await check.CharacterApplications.AnyAsync(a => a.ImageUrls.Contains("/fehlt")));

            var defaultValue = await check.Database.SqlQuery<string>(
                $"""SELECT column_default AS "Value" FROM information_schema.columns WHERE table_name = 'SiteSettings' AND column_name = 'MaxApplicationImages'""").SingleAsync();
            Assert.Equal("3", defaultValue);

            // 0 wird wirklich als 0 gespeichert und nicht durch die Vorgabe ersetzt
            check.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), MaxApplicationImages = 0 });
            await check.SaveChangesAsync();
        }
        await using (var again = pg.Open())
        {
            Assert.Contains(0, await again.SiteSettings.Select(s => s.MaxApplicationImages).ToListAsync());

            // Zurückrollen: die ersten drei stehen wieder in ihren Feldern
            var all = again.Database.GetMigrations().ToList();
            await again.GetService<IMigrator>().MigrateAsync(all[all.FindIndex(m => m.EndsWith("_ApplicationImages")) - 1]);
            Assert.Equal("/a/b/c", await again.Database.SqlQuery<string>(
                $"""SELECT "Image1Url" || "Image2Url" || "Image3Url" AS "Value" FROM "CharacterApplications" WHERE "Id" = {full}""").SingleAsync());
        }
    }
}
