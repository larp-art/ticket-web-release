using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>
/// Galerien mit Passwort: Seite gesperrt bis zum Passwort, Freigabe hängt am Passwortstand, Admins sehen alles; mit
/// „Bilder geschützt“ nur signierte Links.
/// </summary>
public class GalleryPasswordTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IR2StorageService _r2 = Substitute.For<IR2StorageService>();
    private readonly GalleryAccess _access;

    public GalleryPasswordTests()
    {
        _r2.GetPublicUrl(Arg.Any<string>()).Returns(c => "https://bilder.example/" + c.Arg<string>());
        _r2.GetSignedUrl(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan>())
            .Returns(c => $"https://s3.example/{c.ArgAt<string>(0)}/{c.ArgAt<string>(1)}?signed");
        _access = new GalleryAccess(new EphemeralDataProtectionProvider(), _r2);

        _db.Galleries.AddRange(
            Gallery("offen", password: null),
            Gallery("geheim", password: "drachenfels"),
            Gallery("privat", password: "drachenfels", privateImages: true));
        _db.SaveChanges();
    }

    private static Gallery Gallery(string slug, string? password, bool privateImages = false)
    {
        var g = new Gallery
        {
            Id = Guid.NewGuid(), Slug = slug, Title = slug, R2Bucket = privateImages ? "privat-bucket" : "bilder", R2Prefix = slug,
            IsPublished = true, PrivateImages = privateImages, CoverImageKey = $"{slug}/thumbs/1.jpg",
        };
        if (password != null) GalleryAccess.SetPassword(g, password);
        g.Images.Add(new GalleryImage { Id = Guid.NewGuid(), ObjectKey = $"{slug}/1.jpg", ThumbKey = $"{slug}/thumbs/1.jpg", SortOrder = 1 });
        return g;
    }

    private GalleriesController Controller(string? key = null, bool admin = false)
    {
        var http = new DefaultHttpContext();
        if (key != null) http.Request.Headers[GalleryAccess.KeyHeader] = key;
        if (admin) http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test"));
        return new GalleriesController(_db, _r2, _access, Substitute.For<IHttpClientFactory>(), NullLogger<GalleriesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

    private static JsonElement Json(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private async Task<string> UnlockKey(string slug, string password)
    {
        var result = await Controller().Unlock(slug, new GalleryUnlockRequest(password), default);
        return Json(result).GetProperty("key").GetString()!;
    }

    [Fact]
    public async Task Open_gallery_shows_its_images_with_public_urls()
    {
        var json = Json(await Controller().Detail("offen", default));
        Assert.False(json.GetProperty("locked").GetBoolean());
        Assert.Equal("https://bilder.example/offen/1.jpg", json.GetProperty("images")[0].GetProperty("url").GetString());
    }

    [Fact]
    public async Task Locked_gallery_shows_title_but_no_images_and_no_cover()
    {
        var json = Json(await Controller().Detail("geheim", default));
        Assert.True(json.GetProperty("locked").GetBoolean());
        Assert.Equal("geheim", json.GetProperty("title").GetString());
        Assert.Equal(0, json.GetProperty("images").GetArrayLength());

        var list = Json(await Controller().List(default)).EnumerateArray().ToDictionary(g => g.GetProperty("slug").GetString()!);
        Assert.True(list["geheim"].GetProperty("locked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, list["geheim"].GetProperty("coverUrl").ValueKind);
        Assert.False(list["offen"].GetProperty("locked").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, list["offen"].GetProperty("coverUrl").ValueKind);
    }

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        var result = await Controller().Unlock("geheim", new GalleryUnlockRequest("falsch"), default);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsAssignableFrom<ObjectResult>(await Controller().Unlock("geheim", new GalleryUnlockRequest(null), default)).StatusCode);
    }

    [Fact]
    public async Task Right_password_gives_a_key_that_opens_the_gallery_with_public_urls()
    {
        var key = await UnlockKey("geheim", "drachenfels");
        var json = Json(await Controller(key).Detail("geheim", default));
        Assert.False(json.GetProperty("locked").GetBoolean());
        Assert.Equal("https://bilder.example/geheim/1.jpg", json.GetProperty("images")[0].GetProperty("url").GetString());
    }

    [Fact]
    public async Task Key_of_one_gallery_does_not_open_another()
    {
        var key = await UnlockKey("geheim", "drachenfels");
        Assert.True(Json(await Controller(key).Detail("privat", default)).GetProperty("locked").GetBoolean());
        Assert.True(Json(await Controller("Unsinn").Detail("geheim", default)).GetProperty("locked").GetBoolean());
    }

    [Fact]
    public async Task New_password_invalidates_earlier_keys()
    {
        var key = await UnlockKey("geheim", "drachenfels");
        var g = _db.Galleries.Single(x => x.Slug == "geheim");
        await Controller(admin: true).Update(g.Id, Upsert(g, password: "neues-passwort"), default);

        Assert.True(Json(await Controller(key).Detail("geheim", default)).GetProperty("locked").GetBoolean());
        var newKey = await UnlockKey("geheim", "neues-passwort");
        Assert.False(Json(await Controller(newKey).Detail("geheim", default)).GetProperty("locked").GetBoolean());
    }

    [Fact]
    public async Task Admin_sees_a_locked_gallery_without_password()
    {
        Assert.False(Json(await Controller(admin: true).Detail("geheim", default)).GetProperty("locked").GetBoolean());
    }

    [Fact]
    public async Task Private_images_go_out_only_as_signed_links_of_their_bucket()
    {
        var key = await UnlockKey("privat", "drachenfels");
        var image = Json(await Controller(key).Detail("privat", default)).GetProperty("images")[0];
        Assert.Equal("https://s3.example/privat-bucket/privat/1.jpg?signed", image.GetProperty("url").GetString());
        Assert.Equal("https://s3.example/privat-bucket/privat/thumbs/1.jpg?signed", image.GetProperty("thumbUrl").GetString());
        _r2.DidNotReceive().GetPublicUrl(Arg.Is<string>(k => k.StartsWith("privat/")));
    }

    [Fact]
    public async Task Empty_password_on_update_keeps_it_and_remove_clears_it()
    {
        var g = _db.Galleries.Single(x => x.Slug == "geheim");
        var stamp = g.PasswordStamp;
        await Controller(admin: true).Update(g.Id, Upsert(g, password: ""), default);
        Assert.NotNull(g.PasswordHash);
        Assert.Equal(stamp, g.PasswordStamp);

        await Controller(admin: true).Update(g.Id, Upsert(g, remove: true), default);
        Assert.Null(g.PasswordHash);
        Assert.False(Json(await Controller().Detail("geheim", default)).GetProperty("locked").GetBoolean());
    }

    [Fact]
    public async Task Too_short_password_is_refused()
    {
        var g = _db.Galleries.Single(x => x.Slug == "offen");
        Assert.IsType<BadRequestObjectResult>(await Controller(admin: true).Update(g.Id, Upsert(g, password: "abc"), default));
        Assert.Null(g.PasswordHash);
    }

    [Fact]
    public void Password_check_and_stamp()
    {
        var g = new Gallery { Id = Guid.NewGuid() };
        Assert.False(GalleryAccess.CheckPassword(g, "irgendwas"));
        GalleryAccess.SetPassword(g, "Mondlicht");
        Assert.True(GalleryAccess.CheckPassword(g, "Mondlicht"));
        Assert.False(GalleryAccess.CheckPassword(g, "mondlicht"));
        Assert.DoesNotContain("Mondlicht", g.PasswordHash);
        Assert.NotEqual(Guid.Empty, g.PasswordStamp);
    }

    private static GalleryUpsertRequest Upsert(Gallery g, string? password = null, bool remove = false) =>
        new(g.Slug, g.Title, g.Description, g.R2Bucket, g.R2Prefix, g.SortOrder, g.IsPublished, password, remove, g.PrivateImages);
}
