using System.Runtime.CompilerServices;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LarpArt.Api.Telemetry;

/// <summary>
/// Zählt die Fachvorgänge zentral beim Speichern, egal aus welchem Controller oder Dienst sie kommen: neue Anmeldung (online,
/// an der Tür über den Check-in, als Übernahme einer Ticketübertragung), erste Bestätigung, vollständige Zahlung, neue
/// Bewerbung, Annahme/Ablehnung einer Bewerbung, neues Nutzerkonto. Dazu die Dauern Anmeldung → Bestätigung, Bestätigung →
/// Bewerbung und erste Zahlungsaufforderung → bezahlt.
/// Vorgemerkt wird vor dem Speichern (dann sind die alten Werte noch bekannt), gezählt erst, wenn das Speichern geklappt hat.
/// </summary>
public sealed class TelemetrySaveChangesInterceptor(TelemetryRecorder recorder) : SaveChangesInterceptor
{
    private sealed record Pending(List<Action<TelemetryRecorder>> Actions);

    private readonly ConditionalWeakTable<DbContext, Pending> _pending = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Commit(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Commit(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context != null) _pending.Remove(eventData.Context);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        SaveChangesFailed(eventData);
        return Task.CompletedTask;
    }

    private void Commit(DbContext? context)
    {
        if (context == null || !_pending.TryGetValue(context, out var pending)) return;
        _pending.Remove(context);
        foreach (var action in pending.Actions)
            action(recorder);
    }

    private void Collect(DbContext? context)
    {
        if (context == null) return;
        var actions = Inspect(context.ChangeTracker.Entries().ToList(), id => FindRegistration(context, id));
        _pending.Remove(context);
        if (actions.Count > 0) _pending.Add(context, new Pending(actions));
    }

    private static Registration? FindRegistration(DbContext context, Guid id) =>
        context.ChangeTracker.Entries<Registration>().FirstOrDefault(e => e.Entity.Id == id)?.Entity
        ?? context.Set<Registration>().AsNoTracking().FirstOrDefault(r => r.Id == id);

    /// <summary>Kern ohne DbContext-Abhängigkeit beim Nachschlagen, damit Tests ihn direkt prüfen können.</summary>
    public static List<Action<TelemetryRecorder>> Inspect(IReadOnlyList<EntityEntry> entries, Func<Guid, Registration?> findRegistration)
    {
        var actions = new List<Action<TelemetryRecorder>>();
        foreach (var entry in entries)
        {
            switch (entry.Entity)
            {
                case Registration reg when entry.State == EntityState.Added:
                    // Die Check-In-App legt Anmeldungen an der Tür gleich bestätigt an, der Web-Check-in kennzeichnet seine
                    // Neuanmeldung (CreatedAtDoor); die Übernahme einer Übertragung verweist auf das alte Ticket. Alles
                    // getrennt zählen, damit die Online-Zahlen stimmen.
                    var key = reg.TransferredFromId != null ? TelemetryKeys.AnmeldungUebertragung
                        : reg.ConfirmedAt != null || reg.CreatedAtDoor ? TelemetryKeys.AnmeldungTuer
                        : TelemetryKeys.Anmeldung;
                    actions.Add(r => r.Count(key));
                    break;

                case Registration reg when entry.State == EntityState.Modified:
                    var confirmedBefore = entry.Property(nameof(Registration.ConfirmedAt)).OriginalValue as DateTime?;
                    if (confirmedBefore == null && reg.ConfirmedAt is { } confirmedAt)
                    {
                        var wait = confirmedAt - reg.CreatedAt;
                        actions.Add(r =>
                        {
                            r.Count(TelemetryKeys.Bestaetigt);
                            r.Duration(TelemetryKeys.DauerAnmeldungBisBestaetigung, wait);
                        });
                    }
                    var paidBefore = entry.Property(nameof(Registration.PaidAt)).OriginalValue as DateTime?;
                    if (paidBefore == null && reg.PaidAt is { } paidAt)
                    {
                        var start = reg.PaymentPeriodStartedAt;
                        actions.Add(r =>
                        {
                            r.Count(TelemetryKeys.Bezahlt);
                            if (start != null) r.Duration(TelemetryKeys.DauerZahlungsaufforderungBisBezahlt, paidAt - start.Value);
                        });
                    }
                    break;

                case CharacterApplication app when entry.State == EntityState.Added:
                    var confirmed = app.RegistrationId is { } regId ? findRegistration(regId)?.ConfirmedAt : null;
                    var created = app.CreatedAt;
                    actions.Add(r =>
                    {
                        r.Count(TelemetryKeys.Bewerbung);
                        // Nur wenn die Anmeldung vor der Bewerbung bestätigt war (sonst gibt es diese Wartezeit nicht)
                        if (confirmed != null && created >= confirmed) r.Duration(TelemetryKeys.DauerBestaetigungBisBewerbung, created - confirmed.Value);
                    });
                    break;

                case CharacterApplication app when entry.State == EntityState.Modified:
                    var statusProp = entry.Property(nameof(CharacterApplication.Status));
                    if (statusProp.IsModified && !Equals(statusProp.OriginalValue, app.Status))
                    {
                        if (app.Status == "Accepted") actions.Add(r => r.Count(TelemetryKeys.BewerbungAngenommen));
                        else if (app.Status == "Rejected") actions.Add(r => r.Count(TelemetryKeys.BewerbungAbgelehnt));
                    }
                    break;

                case ApplicationUser when entry.State == EntityState.Added:
                    actions.Add(r => r.Count(TelemetryKeys.KontoNeu));
                    break;
            }
        }
        return actions;
    }
}
