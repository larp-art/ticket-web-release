using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts.Licensing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Host-Implementierung von ILicenseSnapshotStore — persistiert den zuletzt gültigen
/// Lizenzstatus in SiteSettings.LicenseSnapshotJson, damit ein Neustart die Grace Period nicht
/// zurücksetzt (siehe Kommentar dort). LicenseGuard selbst ist ein Singleton/BackgroundService,
/// AppDbContext ist Scoped — deshalb hier per IServiceScopeFactory ein kurzlebiger Scope pro
/// Aufruf, kein direkt injizierter DbContext (gleiches Muster wie andere Hintergrunddienste, die
/// auf die Datenbank zugreifen müssen).
/// </summary>
public class SiteSettingsLicenseSnapshotStore(IServiceScopeFactory scopeFactory) : ILicenseSnapshotStore
{
    public async Task<string?> LoadAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        return settings?.LicenseSnapshotJson;
    }

    public async Task SaveAsync(string json, CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }
        settings.LicenseSnapshotJson = json;
        await db.SaveChangesAsync(ct);
    }
}
