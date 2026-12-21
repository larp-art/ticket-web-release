using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PagesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var pages = await db.Pages
            .Where(p => p.IsPublished)
            .OrderBy(p => p.SortOrder)
            .Select(p => new { p.Id, p.Slug, p.Title, p.Layout, p.ShowInNav, p.ShowInFooter, p.NavUrl, p.SortOrder })
            .ToListAsync(ct);
        return Ok(pages);
    }

    [HttpGet("home")]
    public async Task<IActionResult> GetHome(CancellationToken ct)
    {
        var page = await db.Pages.FirstOrDefaultAsync(p => p.PageClass == PageClass.Home && p.IsPublished, ct);
        return page == null ? NotFound() : Ok(page);
    }

    [HttpGet("{slug}")]
    public async Task<IActionResult> GetBySlug(string slug, [FromServices] IAuthorizationService auth, CancellationToken ct)
    {
        var page = await db.Pages.FirstOrDefaultAsync(p => p.Slug == slug, ct);
        if (page == null) return NotFound();
        // Entwurf: Vorschau nur mit Recht „Seiten bearbeiten“, für alle anderen wie nicht vorhanden
        if (!page.IsPublished && !(await auth.AuthorizeAsync(User, "EditPages")).Succeeded) return NotFound();
        return Ok(page);
    }

    [Authorize(Policy = "EditPages")]
    [HttpGet("admin")]
    public async Task<IActionResult> GetAllAdmin(CancellationToken ct)
    {
        var pages = await db.Pages.OrderBy(p => p.SortOrder).ToListAsync(ct);
        return Ok(pages);
    }

    [Authorize(Policy = "EditPages")]
    [HttpGet("admin/{id}")]
    public async Task<IActionResult> GetByIdAdmin(Guid id, CancellationToken ct)
    {
        var page = await db.Pages.FindAsync([id], ct);
        return page == null ? NotFound() : Ok(page);
    }

    [Authorize(Policy = "EditPages")]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PageRequest request, CancellationToken ct)
    {
        if (await db.Pages.AnyAsync(p => p.Slug == request.Slug, ct))
            return Conflict(new { error = L.T("admin.pages.slugTaken") });

        var page = new Page
        {
            Id = Guid.NewGuid(),
            Slug = request.Slug,
            Title = request.Title,
            TitleEn = request.TitleEn,
            Layout = request.Layout,
            PageClass = request.PageClass,
            HeroImageUrl = request.HeroImageUrl,
            HeroImageOffsetY = Math.Clamp(request.HeroImageOffsetY, -300, 300),
            Content = ContentSanitizer.SanitizeBlocks(request.Content),
            ContentEn = ContentSanitizer.SanitizeBlocks(request.ContentEn),
            IsPublished = request.IsPublished,
            ShowInNav = request.PageClass == PageClass.Main && request.ShowInNav,
            ShowInFooter = request.PageClass != PageClass.Home && request.ShowInFooter,
            NavUrl = request.PageClass == PageClass.Main ? request.NavUrl : null,
            SortOrder = request.SortOrder,
        };

        db.Pages.Add(page);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetBySlug), new { slug = page.Slug }, new { page.Id, page.Slug });
    }

    /// <summary>
    /// Kopie einer Seite als Entwurf: nicht im Menü und nicht im Footer. Sie steht direkt hinter dem Original, die Kopie einer
    /// Startseite wird zur Hauptseite (es gibt nur eine Startseite) und kommt ans Ende.
    /// </summary>
    [Authorize(Policy = "EditPages")]
    [HttpPost("{id:guid}/duplicate")]
    public async Task<IActionResult> Duplicate(Guid id, CancellationToken ct)
    {
        var source = await db.Pages.FindAsync([id], ct);
        if (source == null) return NotFound();

        var slug = $"{source.Slug}-kopie";
        var taken = await db.Pages.Where(p => p.Slug.StartsWith(slug)).Select(p => p.Slug).ToListAsync(ct);
        for (var n = 2; taken.Contains(slug); n++) slug = $"{source.Slug}-kopie-{n}";

        var pageClass = source.PageClass == PageClass.Home ? PageClass.Main : source.PageClass;
        var siblings = await db.Pages.Where(p => p.PageClass == pageClass).ToListAsync(ct);
        int sortOrder;
        if (pageClass == source.PageClass)
        {
            sortOrder = source.SortOrder + 1;
            foreach (var later in siblings.Where(p => p.SortOrder > source.SortOrder)) later.SortOrder++;
        }
        else sortOrder = siblings.Count == 0 ? 0 : siblings.Max(p => p.SortOrder) + 1;

        var copy = new Page
        {
            Id = Guid.NewGuid(),
            Slug = slug,
            Title = L.T("admin.pages.copyTitle", ("title", source.Title)),
            TitleEn = string.IsNullOrWhiteSpace(source.TitleEn) ? source.TitleEn : $"{source.TitleEn} (copy)",
            Layout = source.Layout,
            PageClass = pageClass,
            HeroImageUrl = source.HeroImageUrl,
            HeroImageOffsetY = source.HeroImageOffsetY,
            Content = ContentSanitizer.SanitizeBlocks(source.Content),
            ContentEn = ContentSanitizer.SanitizeBlocks(source.ContentEn),
            SortOrder = sortOrder,
        };
        db.Pages.Add(copy);
        await db.SaveChangesAsync(ct);
        return Ok(copy);
    }

    [Authorize(Policy = "EditPages")]
    [HttpPut("admin/reorder")]
    public async Task<IActionResult> Reorder([FromBody] List<Guid> ids, CancellationToken ct)
    {
        var pages = await db.Pages.Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        for (var i = 0; i < ids.Count; i++)
        {
            var page = pages.FirstOrDefault(p => p.Id == ids[i]);
            if (page != null) page.SortOrder = i;
        }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize(Policy = "EditPages")]
    [HttpPut("{id}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] PageRequest request, CancellationToken ct)
    {
        var page = await db.Pages.FindAsync([id], ct);
        if (page == null) return NotFound();

        if (await db.Pages.AnyAsync(p => p.Slug == request.Slug && p.Id != id, ct))
            return Conflict(new { error = L.T("admin.pages.slugTaken") });

        if (request.PageClass == PageClass.Home)
        {
            var previous = await db.Pages.FirstOrDefaultAsync(p => p.PageClass == PageClass.Home && p.Id != id, ct);
            if (previous != null)
                previous.PageClass = PageClass.Main;
        }

        page.Slug = request.Slug;
        page.Title = request.Title;
        page.TitleEn = request.TitleEn;
        page.Layout = request.Layout;
        page.PageClass = request.PageClass;
        page.HeroImageUrl = request.HeroImageUrl;
        page.HeroImageOffsetY = Math.Clamp(request.HeroImageOffsetY, -300, 300);
        page.Content = ContentSanitizer.SanitizeBlocks(request.Content);
        page.ContentEn = ContentSanitizer.SanitizeBlocks(request.ContentEn);
        page.IsPublished = request.IsPublished;
        page.ShowInNav = request.PageClass == PageClass.Main && request.ShowInNav;
        page.ShowInFooter = request.PageClass != PageClass.Home && request.ShowInFooter;
        page.NavUrl = request.PageClass == PageClass.Main ? request.NavUrl : null;
        page.SortOrder = request.SortOrder;

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var page = await db.Pages.FindAsync([id], ct);
        if (page == null) return NotFound();
        db.Pages.Remove(page);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

public record PageRequest(
    string Slug,
    string Title,
    PageLayout Layout,
    PageClass PageClass,
    string? HeroImageUrl,
    string? Content,
    bool IsPublished,
    bool ShowInNav,
    string? NavUrl,
    int SortOrder,
    int HeroImageOffsetY = 0,
    bool ShowInFooter = false,
    string? TitleEn = null,
    string? ContentEn = null
);
