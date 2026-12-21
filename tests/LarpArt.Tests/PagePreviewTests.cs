using System.Security.Claims;
using LarpArt.Api.Controllers;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Seitenvorschau: Entwürfe nur mit Recht „Seiten bearbeiten“, für alle anderen wie nicht vorhanden.</summary>
public class PagePreviewTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public PagePreviewTests()
    {
        _db.Pages.AddRange(
            new Page { Id = Guid.NewGuid(), Slug = "regeln", Title = "Regeln", PageClass = PageClass.Main, IsPublished = true },
            new Page { Id = Guid.NewGuid(), Slug = "entwurf", Title = "Entwurf", PageClass = PageClass.Main, IsPublished = false });
        _db.SaveChanges();
    }

    private static IAuthorizationService Auth(bool canEditPages)
    {
        var auth = Substitute.For<IAuthorizationService>();
        auth.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());
        if (canEditPages)
            auth.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), "EditPages")
                .Returns(AuthorizationResult.Success());
        return auth;
    }

    private PagesController Controller() => new(_db)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    [Fact]
    public async Task Published_page_is_visible_to_everyone()
    {
        var page = Assert.IsType<Page>(Assert.IsType<OkObjectResult>(await Controller().GetBySlug("regeln", Auth(false), default)).Value);
        Assert.Equal("Regeln", page.Title);
    }

    [Fact]
    public async Task Draft_is_hidden_without_edit_right()
    {
        Assert.IsType<NotFoundResult>(await Controller().GetBySlug("entwurf", Auth(false), default));
    }

    [Fact]
    public async Task Draft_is_shown_to_page_editors_as_preview()
    {
        var page = Assert.IsType<Page>(Assert.IsType<OkObjectResult>(await Controller().GetBySlug("entwurf", Auth(true), default)).Value);
        Assert.False(page.IsPublished);
    }

    [Fact]
    public async Task Unknown_slug_stays_not_found_for_editors()
    {
        Assert.IsType<NotFoundResult>(await Controller().GetBySlug("gibt-es-nicht", Auth(true), default));
    }
}
