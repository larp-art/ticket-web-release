using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Name der Webseite (Einstellungen → Website, SiteSettings.SiteName) für Bestätigungsmails und Linkvorschau, damit
/// Teilnehmende sehen, von welcher Orga eine Nachricht oder ein Link kommt. Leer = null. Larp-Art-Light ersetzt den Dienst und
/// nimmt ersatzweise den Namen der Orga.
/// </summary>
public class SiteIdentity(AppDbContext db)
{
    public virtual async Task<string?> NameAsync(CancellationToken ct = default) =>
        Clean(await db.SiteSettings.AsNoTracking().Select(s => s.SiteName).FirstOrDefaultAsync(ct));

    public static string? Clean(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();
}
