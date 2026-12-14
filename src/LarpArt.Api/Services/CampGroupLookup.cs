using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

public record CampGroupDto(Guid Id, string Name, string Color, string? Symbol, string? ImageUrl, int SortOrder, List<string> Groups);

/// <summary>Lagergruppen einer Veranstaltung und wer dazugehört: von Hand gesetzt, sonst nach der zugeteilten Gruppe.</summary>
public sealed class CampGroupLookup
{
    private readonly Dictionary<string, Guid> byGroup;
    private readonly HashSet<Guid> ids;

    public List<CampGroupDto> Groups { get; }

    private CampGroupLookup(List<CampGroup> groups)
    {
        Groups = groups.Select(ToDto).ToList();
        ids = groups.Select(g => g.Id).ToHashSet();
        byGroup = groups.SelectMany(g => g.Members).ToDictionary(m => m.NameKey, m => m.CampGroupId);
    }

    public static async Task<CampGroupLookup> LoadAsync(AppDbContext db, Guid eventId, CancellationToken ct = default) =>
        new(await db.CampGroups.AsNoTracking().Include(g => g.Members).Where(g => g.EventId == eventId)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Name).ToListAsync(ct));

    public static CampGroupDto ToDto(CampGroup g) => new(g.Id, g.Name, g.Color, g.Symbol, g.ImageUrl, g.SortOrder,
        g.Members.Select(m => m.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList());

    public Guid? ForGroup(string? group) => byGroup.TryGetValue(PlayerGroup.Key(group), out var id) ? id : null;

    public Guid? Resolve(Guid? manual, string? assignedGroup) =>
        manual is { } id && ids.Contains(id) ? id : ForGroup(assignedGroup);
}
