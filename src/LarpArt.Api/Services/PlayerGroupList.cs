using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>Gruppenliste der Instanz (<see cref="PlayerGroup"/>): Namen merken und in der Schreibweise der Liste zurückgeben.</summary>
public static class PlayerGroupList
{
    /// <summary>Schreibweise aus der Liste ("die wölfe" wird zu "Die Wölfe"), sonst der bereinigte Name. Leer wird zu null.</summary>
    public static async Task<string?> CanonicalAsync(AppDbContext db, string? name, CancellationToken ct = default)
    {
        var key = PlayerGroup.Key(name);
        if (key.Length == 0) return null;
        return await db.PlayerGroups.Where(g => g.NameKey == key).Select(g => g.Name).FirstOrDefaultAsync(ct) ?? PlayerGroup.Clean(name);
    }

    /// <summary>
    /// Nimmt den Namen in die Liste auf, wenn er dort noch fehlt. Nur aufrufen, wenn der Name neu eingetragen oder geändert wurde,
    /// sonst käme ein gelöschter Eintrag beim nächsten Speichern des Tickets zurück. Erst nach dem Speichern des Tickets aufrufen:
    /// Ein Fehler hier (zwei gleichzeitige Anmeldungen mit demselben Namen) darf das Ticket nicht betreffen.
    /// </summary>
    public static async Task RememberAsync(AppDbContext db, string? name, CancellationToken ct = default)
    {
        var clean = PlayerGroup.Clean(name);
        if (clean.Length is 0 or > PlayerGroup.MaxNameLength) return;
        var key = PlayerGroup.Key(clean);
        if (await db.PlayerGroups.AnyAsync(g => g.NameKey == key, ct)) return;

        var group = new PlayerGroup { Id = Guid.NewGuid(), Name = clean, NameKey = key, CreatedAt = DateTime.UtcNow };
        db.PlayerGroups.Add(group);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.Entry(group).State = EntityState.Detached; }
    }

    /// <summary>
    /// Die Migration übernimmt die Namen aus den Tickets ohne Vergleichsform (die Regeln dafür stehen in C#). Hier bekommen sie sie;
    /// mehrere Schreibweisen desselben Namens werden zu einem Eintrag. Läuft bei jedem Start, findet danach nichts mehr.
    /// </summary>
    public static async Task<int> CompleteImportAsync(AppDbContext db, CancellationToken ct = default)
    {
        var imported = await db.PlayerGroups.Where(g => g.NameKey == null).OrderBy(g => g.CreatedAt).ThenBy(g => g.Name).ToListAsync(ct);
        if (imported.Count == 0) return 0;

        var known = (await db.PlayerGroups.Where(g => g.NameKey != null).Select(g => g.NameKey!).ToListAsync(ct)).ToHashSet();
        var added = 0;
        foreach (var group in imported)
        {
            group.Name = PlayerGroup.Clean(group.Name);
            var key = PlayerGroup.Key(group.Name);
            if (key.Length == 0 || !known.Add(key)) { db.PlayerGroups.Remove(group); continue; }
            group.NameKey = key;
            added++;
        }
        await db.SaveChangesAsync(ct);
        return added;
    }
}
