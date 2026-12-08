using System.Linq.Expressions;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Bewerbungsveranstaltung (<see cref="Event.IsApplicationEvent"/>): Man meldet sich an und bewirbt sich damit um einen Platz.
/// Die Anmeldung bleibt "Eingegangen" und belegt keinen Platz, bis eine Bewerbung zugelassen ist; die Zulassung bestätigt das
/// Ticket (Zahlungsfrist, Zahlungsdaten). Es können sich also mehr Leute bewerben, als es Plätze gibt (Losung), die Platzgrenze
/// greift beim Zulassen. Sonst gilt alles wie bei Charakterbewerbungen (CharacterApplicationsController).
/// </summary>
public static class ApplicationEvents
{
    /// <summary>Belegt diese Anmeldung einen Platz ihrer Ticketart? In Bewerbungsveranstaltungen eingegangene noch nicht.</summary>
    public static Expression<Func<Registration, bool>> OccupiesPlace(bool applicationEvent) => applicationEvent
        ? r => !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred" && r.Status != "Waitlisted" && r.Status != "Pending"
        : r => !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred" && r.Status != "Waitlisted";

    public static bool OccupiesPlace(Registration r, bool applicationEvent) =>
        !r.IsDeleted && r.Status is not ("Cancelled" or "Transferred" or "Waitlisted") && !(applicationEvent && r.Status == "Pending");

    public static Task<bool> IsAsync(AppDbContext db, Guid eventId, CancellationToken ct) =>
        db.Events.Where(e => e.Id == eventId).Select(e => e.IsApplicationEvent).FirstOrDefaultAsync(ct);
}
