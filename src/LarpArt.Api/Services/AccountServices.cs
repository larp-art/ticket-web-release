using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Konto löschen (AdminController.DeleteUser, der einzige Weg), gleich wie in larp-art-base: Nach den eigenen Prüfungen räumt jedes
/// Addon über <see cref="IAccountLifecycleHandler"/> seine Daten zum Konto weg. Wirft eines davon, bleibt das Konto bestehen
/// (so steht es im Vertrag, sonst blieben Daten des Addons ohne Konto zurück). Eigene Daten des Kerns: gemerkte Geräte
/// (TrustedDevices) hängen per Cascade am Konto.
/// <para>Anmeldungen (Registration) hängen an der E-Mail, nicht am Konto, und bleiben erhalten. Bestellungen und
/// Ticket-Bewerbungen verweisen ohne Fremdschlüssel auf das Konto: Damit keine Buchungsdaten verwaisen, lassen sich Konten mit
/// solchen Datensätzen nicht löschen. Leere Altbestellungen (ohne Tickets) enthalten nichts Aufbewahrenswertes und gehen mit dem
/// Konto.</para>
/// </summary>
public class AccountDeletionService(
    UserManager<ApplicationUser> userManager,
    AppDbContext db,
    IEnumerable<IAccountLifecycleHandler> handlers,
    ILogger<AccountDeletionService> log)
{
    public const string LastAdminError = "Das ist der einzige Admin-Account und kann nicht gelöscht werden.";

    /// <returns>null bei Erfolg, sonst die Fehlermeldung.</returns>
    public async Task<string?> DeleteAsync(ApplicationUser user, CancellationToken ct)
    {
        // Alle Gründe dagegen prüfen, bevor ein Addon etwas löscht
        if (await userManager.IsInRoleAsync(user, "Admin"))
        {
            var admins = await userManager.GetUsersInRoleAsync("Admin");
            if (!admins.Any(a => a.Id != user.Id)) return LastAdminError;
        }

        var orderCount = await db.Orders.CountAsync(o => o.UserId == user.Id && o.Tickets.Any(), ct);
        var applicationCount = await db.TicketApplications.CountAsync(a => a.UserId == user.Id, ct);
        if (orderCount > 0 || applicationCount > 0)
            return $"Das Konto hat {orderCount} Bestellung(en) und {applicationCount} Ticket-Bewerbung(en) und kann deshalb nicht gelöscht werden.";

        foreach (var handler in handlers)
        {
            try
            {
                await handler.OnAccountDeletingAsync(user.Id, ct);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Konto {UserId} nicht gelöscht: {Handler} konnte seine Daten nicht entfernen", user.Id, handler.GetType().FullName);
                return "Das Konto konnte nicht gelöscht werden, weil ein Addon seine Daten dazu nicht entfernen konnte. Bitte versuche es später erneut.";
            }
        }

        // Hier nur vorgemerkt: DeleteAsync speichert über denselben DbContext, Bestellungen und Konto gehen also in einer
        // Transaktion. Scheitert das Löschen des Kontos, bleiben auch die Bestellungen.
        db.Orders.RemoveRange(await db.Orders.Where(o => o.UserId == user.Id && !o.Tickets.Any()).ToListAsync(ct));

        var result = await userManager.DeleteAsync(user);
        if (!result.Succeeded) return string.Join(" ", result.Errors.Select(e => e.Description));
        log.LogInformation("Konto {UserId} gelöscht", user.Id);
        return null;
    }
}

/// <summary>Lesender Kontozugriff für Addons (plugin-contracts 1.3.0), damit sie die Nutzertabelle nicht selbst abfragen.</summary>
public class HostUserDirectory(AppDbContext db) : IHostUserDirectory
{
    public async Task<HostUser?> FindAsync(Guid userId, CancellationToken ct = default) =>
        (await FindManyAsync([userId], ct)).GetValueOrDefault(userId);

    public async Task<IReadOnlyDictionary<Guid, HostUser>> FindManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, HostUser>();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        return users.ToDictionary(u => u.Id, ToHostUser);
    }

    public async Task<HostUser?> FindByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToUpperInvariant();
        if (normalized.Length == 0) return null;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        return user == null ? null : ToHostUser(user);
    }

    static HostUser ToHostUser(ApplicationUser u)
    {
        var name = $"{u.FirstName} {u.LastName}".Trim();
        return new HostUser(u.Id, u.Email, u.UserName, u.FirstName, u.LastName,
            name.Length > 0 ? name : u.UserName ?? u.Email ?? u.Id.ToString());
    }
}
