using LarpArt.Api.Authorization;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/character-type-options")]
public class CharacterTypeOptionsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetVisible(CancellationToken ct)
    {
        var types = await db.CharacterTypeOptions
            .Where(t => t.ShowInTickets)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.ShowInTickets, t.RequiresApplication, t.SortOrder })
            .ToListAsync(ct);
        return Ok(types);
    }

    [HttpGet("admin")]
    [EventAccess(EventRights.View, GlobalPolicy = "SiteEditor", Route = EventRoute.Any)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var types = await db.CharacterTypeOptions
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.ShowInTickets, t.RequiresApplication, t.SortOrder })
            .ToListAsync(ct);
        return Ok(types);
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create([FromBody] CharacterTypeOptionRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(L.T("applications.characterType.nameRequired"));

        var maxOrder = await db.CharacterTypeOptions.MaxAsync(t => (int?)t.SortOrder, ct) ?? -1;
        var type = new CharacterTypeOption
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            ShowInTickets = request.ShowInTickets ?? true,
            RequiresApplication = request.RequiresApplication ?? false,
            SortOrder = maxOrder + 1,
        };
        db.CharacterTypeOptions.Add(type);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { type.Id, type.Name, type.ShowInTickets, type.RequiresApplication, type.SortOrder });
    }

    [HttpPatch("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid id, [FromBody] CharacterTypeOptionRequest request, CancellationToken ct)
    {
        var type = await db.CharacterTypeOptions.FindAsync([id], ct);
        if (type == null) return NotFound();

        if (request.Name != null) type.Name = request.Name.Trim();
        if (request.ShowInTickets.HasValue) type.ShowInTickets = request.ShowInTickets.Value;
        if (request.RequiresApplication.HasValue) type.RequiresApplication = request.RequiresApplication.Value;
        if (request.SortOrder.HasValue) type.SortOrder = request.SortOrder.Value;

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var type = await db.CharacterTypeOptions.FindAsync([id], ct);
        if (type == null) return NotFound();
        db.CharacterTypeOptions.Remove(type);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

public record CharacterTypeOptionRequest(string? Name, bool? ShowInTickets, bool? RequiresApplication, int? SortOrder);
