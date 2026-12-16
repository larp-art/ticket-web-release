using System.Text.Json;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Belegte Plätze einer Zusatzbuchung: beim Anmelden gewählt (Registration.AdditionalBookingIdsJson) plus fest nachgebucht
/// (RegistrationAddon mit Status "Booked") — jeweils nur aktive Anmeldungen (nicht gelöscht, storniert oder übertragen).
/// Beide Wege müssen zählen, sonst lässt die Nachbuchung über "Meine Buchung" eine Zusatzbuchung überbuchen.
/// </summary>
public static class AddonOccupancy
{
    public static async Task<int> BookedCountAsync(AppDbContext db, Guid eventId, Guid addonId, CancellationToken ct)
    {
        var rebooked = await db.RegistrationAddons
            .CountAsync(ra => ra.AdditionalBookingId == addonId && ra.Status == "Booked"
                && !ra.Registration.IsDeleted && ra.Registration.Status != "Cancelled" && ra.Registration.Status != "Transferred", ct);

        var jsons = await db.Registrations
            .Where(r => r.EventId == eventId && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred"
                && r.AdditionalBookingIdsJson != null)
            .Select(r => r.AdditionalBookingIdsJson!)
            .ToListAsync(ct);
        var atRegistration = jsons.Count(json =>
        {
            try { return (JsonSerializer.Deserialize<List<Guid>>(json) ?? []).Contains(addonId); }
            catch { return false; }
        });

        return rebooked + atRegistration;
    }

    /// <summary>Wer hält einen Platz dieser Zusatzbuchung — in Buchungsreihenfolge (bei der Anmeldung gewählt: Zeitpunkt der
    /// Anmeldung; nachgebucht: Zeitpunkt der Nachbuchung).</summary>
    public record Holder(Guid RegistrationId, string FirstName, string LastName, string Status, bool Rebooked, DateTime BookedAt);

    public static async Task<List<Holder>> HoldersAsync(AppDbContext db, Guid eventId, Guid addonId, CancellationToken ct)
    {
        var rebooked = await db.RegistrationAddons
            .Where(ra => ra.AdditionalBookingId == addonId && ra.Status == "Booked"
                && !ra.Registration.IsDeleted && ra.Registration.Status != "Cancelled" && ra.Registration.Status != "Transferred")
            .Select(ra => new Holder(ra.RegistrationId, ra.Registration.FirstName, ra.Registration.LastName, ra.Registration.Status, true, ra.CreatedAt))
            .ToListAsync(ct);

        var regs = await db.Registrations
            .Where(r => r.EventId == eventId && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred"
                && r.AdditionalBookingIdsJson != null)
            .Select(r => new { r.Id, r.FirstName, r.LastName, r.Status, r.CreatedAt, r.AdditionalBookingIdsJson })
            .ToListAsync(ct);
        var atRegistration = regs
            .Where(r =>
            {
                try { return (JsonSerializer.Deserialize<List<Guid>>(r.AdditionalBookingIdsJson!) ?? []).Contains(addonId); }
                catch { return false; }
            })
            .Select(r => new Holder(r.Id, r.FirstName, r.LastName, r.Status, false, r.CreatedAt));

        return rebooked.Concat(atRegistration).OrderBy(h => h.BookedAt).ToList();
    }

    /// <summary>Die über der Platzgrenze — die zuletzt gebuchten (leer, wenn die Zusatzbuchung nicht überbucht ist).</summary>
    public static async Task<List<Holder>> OverbookedAsync(AppDbContext db, EventAdditionalBooking addon, CancellationToken ct)
    {
        if (addon.TotalCapacity is not int cap) return [];
        var holders = await HoldersAsync(db, addon.EventId, addon.Id, ct);
        return holders.Skip(cap).ToList();
    }

    /// <summary>Setzt eine Zusatzbuchung dieser Anmeldung auf die Warteliste der Zusatzbuchung: eine Nachbuchung wechselt den
    /// Status, eine bei der Anmeldung gewählte verlässt die Anmeldung (AdditionalBookingIdsJson) und wird als wartende
    /// Nachbuchung mit dem Anmeldezeitpunkt geführt. Gespeichert wird vom Aufrufer; danach RenumberWaitlistAsync.</summary>
    public static async Task MoveToWaitlistAsync(AppDbContext db, Holder holder, Guid addonId, CancellationToken ct)
    {
        if (holder.Rebooked)
        {
            var ra = await db.RegistrationAddons.FirstAsync(x => x.RegistrationId == holder.RegistrationId && x.AdditionalBookingId == addonId, ct);
            ra.Status = "Waitlisted";
            return;
        }
        var reg = await db.Registrations.FirstAsync(r => r.Id == holder.RegistrationId, ct);
        var ids = JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson!) ?? [];
        ids.Remove(addonId);
        reg.AdditionalBookingIdsJson = ids.Count > 0 ? JsonSerializer.Serialize(ids) : null;
        db.RegistrationAddons.Add(new RegistrationAddon
        {
            Id = Guid.NewGuid(), RegistrationId = reg.Id, AdditionalBookingId = addonId,
            Status = "Waitlisted", CreatedAt = holder.BookedAt,
        });
    }

    /// <summary>Wartelisten-Plätze nach Buchungszeitpunkt neu durchzählen (1, 2, 3 …).</summary>
    public static async Task RenumberWaitlistAsync(AppDbContext db, Guid addonId, CancellationToken ct)
    {
        var waiting = await db.RegistrationAddons
            .Where(ra => ra.AdditionalBookingId == addonId && ra.Status == "Waitlisted")
            .OrderBy(ra => ra.CreatedAt)
            .ToListAsync(ct);
        for (var i = 0; i < waiting.Count; i++) waiting[i].WaitlistPosition = i + 1;
    }
}
