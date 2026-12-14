using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Charakterdaten (Typ, Name, Gruppe, Beschreibung) im Ticket selbst anpassen. Freigeschaltet wird je Veranstaltung
/// (<see cref="Event.CharacterEditEnabled"/>, auf Wunsch bis zu einem Tag) oder abweichend je Ticket
/// (<see cref="Registration.CharacterEditOverride"/>: freigeschaltet auch nach Fristende, oder gesperrt).
/// Nach dem Ende der Veranstaltung und bei stornierten, übertragenen oder gelöschten Tickets geht es nie.
/// </summary>
public static class CharacterEditing
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 20000;

    /// <summary>Reason, wenn gesperrt: inactive, ended, locked, notEnabled oder deadline. LastDay = letzter Tag der Frist (Berlin).</summary>
    public sealed record State(bool Open, string? Reason, DateOnly? LastDay);

    public sealed record TypeOption(string Name, bool RequiresApplication);

    /// <summary>Darf an diesem Ticket überhaupt noch etwas geändert werden (unabhängig von der Freischaltung)?</summary>
    public static string? ClosedReason(Event ev, Registration reg, DateTime nowUtc) =>
        reg.IsDeleted || reg.Status is "Cancelled" or "Transferred" ? "inactive"
        : nowUtc >= CancellationSchedules.EventEndUtc(ev) ? "ended"
        : null;

    public static State For(Event ev, Registration reg, DateTime nowUtc)
    {
        if (ClosedReason(ev, reg, nowUtc) is { } closed) return new(false, closed, null);
        if (reg.CharacterEditOverride is { } unlocked) return unlocked ? new(true, null, null) : new(false, "locked", null);
        if (!ev.CharacterEditEnabled) return new(false, "notEnabled", null);
        return ev.CharacterEditUntil is { } until && nowUtc >= CancellationSchedules.EndOfBerlinDayUtc(until)
            ? new(false, "deadline", until)
            : new(true, null, ev.CharacterEditUntil);
    }

    /// <summary>Wählbare Charaktertypen wie im Anmeldeformular: leer = es gibt keine Auswahl, der Typ bleibt, wie er ist.</summary>
    public static async Task<List<TypeOption>> TypesAsync(AppDbContext db, Event ev, CancellationToken ct = default)
    {
        if (!EventModules.On(ev, EventModules.CharacterTypes)) return [];
        var all = await db.CharacterTypeOptions.Where(t => t.ShowInTickets).OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new TypeOption(t.Name, t.RequiresApplication)).ToListAsync(ct);
        if (string.IsNullOrWhiteSpace(ev.CharacterTypesJson)) return all;
        try
        {
            return JsonSerializer.Deserialize<List<string>>(ev.CharacterTypesJson) is { Count: > 0 } allowed
                ? all.Where(t => allowed.Contains(t.Name)).ToList() : all;
        }
        catch (JsonException) { return all; }
    }

    /// <summary>
    /// Text zum Speichern und Vergleichen: ohne Rand, leer wird null. Das Anmeldeformular schickt Zeilenumbrüche als CRLF,
    /// Textfelder im Browser liefern LF; ohne Angleichen sähe jede mehrzeilige Beschreibung geändert aus.
    /// </summary>
    public static string? Clean(string? value) =>
        value?.Replace("\r\n", "\n").Trim() is { Length: > 0 } text ? text : null;

    public static Task<List<CharacterApplication>> AcceptedAsync(AppDbContext db, Registration reg, CancellationToken ct = default) =>
        db.CharacterApplications.Where(a => a.RegistrationId == reg.Id && a.Status == "Accepted").OrderBy(a => a.Id).ToListAsync(ct);

    /// <summary>Typ, für den die Bewerbung gilt. Ohne Typ ist es der, der beim Ticket eingetragen ist.</summary>
    public static string AcceptedType(CharacterApplication accepted, string? ticketType) =>
        string.IsNullOrWhiteSpace(accepted.CharacterType) ? ticketType ?? "" : accepted.CharacterType;

    /// <summary>
    /// Kennung des angezeigten Stands: Hat die Orga inzwischen etwas geändert, passt sie beim Speichern nicht mehr. Die Zulassung
    /// gehört dazu, sonst ginge eine, die erst nach dem Öffnen der Seite kam, beim Typwechsel ohne Rückfrage verloren.
    /// Angenommene mit offener Zulassung ändert der Typwechsel nicht, sie zählen hier deshalb nicht mit.
    /// </summary>
    public static string Version(Registration reg, IEnumerable<CharacterApplication> accepted) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            reg.CharacterType, reg.CharacterName, reg.CharacterGroup, reg.CharacterDescription,
            Admitted = accepted.Where(a => a.IsAdmitted).Select(a => new { a.Id, a.CharacterType }),
        }))))[..16];

    /// <summary>
    /// Setzt die Gruppe. Die zugeteilte Gruppe zieht mit (Schreibweise der Gruppenliste), außer sie wurde bewusst anders vergeben.
    /// true = geändert; nach dem Speichern dann <see cref="PlayerGroupList.RememberAsync"/> aufrufen.
    /// </summary>
    public static async Task<bool> SetGroupAsync(AppDbContext db, Registration reg, string? group, CancellationToken ct = default)
    {
        var oldKey = PlayerGroup.Key(reg.CharacterGroup);
        var changed = oldKey != PlayerGroup.Key(group);
        if (changed && PlayerGroup.Key(reg.AssignedGroup) == oldKey)
            reg.AssignedGroup = await PlayerGroupList.CanonicalAsync(db, group, ct);
        reg.CharacterGroup = string.IsNullOrWhiteSpace(group) ? null : group.Trim();
        return changed;
    }

    /// <summary>
    /// Neuer Charaktertyp durch die teilnehmende Person: Eine zugelassene Bewerbung für einen anderen Typ verliert die Zulassung
    /// und geht zurück in die Prüfung, angenommene mit offener Zulassung bleiben. Braucht der neue Typ eine Bewerbung, wird sie angefordert; braucht er keine, entfällt die Aufforderung zum alten Typ.
    /// true = für den neuen Typ fehlt noch eine Bewerbung.
    /// </summary>
    public static async Task<bool> SetTypeAsync(AppDbContext db, Registration reg, string? type, DateTime nowUtc, CancellationToken ct = default)
    {
        var oldType = reg.CharacterType;
        reg.CharacterType = type;

        // Bewerbungsveranstaltung: Die Bewerbung gilt der Teilnahme, nicht dem Typ. Ein anderer Typ ändert an Bewerbungen,
        // Zulassung und Aufforderung nichts.
        if (await ApplicationEvents.IsAsync(db, reg.EventId, ct)) return false;

        var applications = await db.CharacterApplications.Where(a => a.RegistrationId == reg.Id).ToListAsync(ct);
        foreach (var admitted in applications.Where(a => a.IsAdmitted && AcceptedType(a, oldType) != (type ?? "")))
        {
            Add(db, reg.Id, nowUtc, null, "application", "Admitted", "Pending");
            if (!string.IsNullOrWhiteSpace(admitted.ReviewNote)) Add(db, reg.Id, nowUtc, null, "reviewNote", admitted.ReviewNote, null);
            admitted.ResetToPending();
            // Die Begründung gehörte zur Zusage und stünde sonst neben "wird geprüft"
            admitted.ReviewNote = null;
        }

        var names = new[] { oldType, type };
        var needing = await db.CharacterTypeOptions.Where(t => t.RequiresApplication && names.Contains(t.Name)).Select(t => t.Name).ToListAsync(ct);
        if (type != null && needing.Contains(type))
        {
            if (applications.Any(a => a.CharacterType == type && a.Status is "Pending" or "Accepted")) return false;
            reg.ApplicationRequestedAt ??= nowUtc;
            return true;
        }
        if (oldType != null && needing.Contains(oldType)) reg.ApplicationRequestedAt = null;
        return false;
    }

    /// <summary>Stand der Charakterdaten vor einer Änderung, für den Verlauf.</summary>
    public sealed record Snapshot(string? Type, string? Name, string? Group, string? Description, string? AssignedGroup)
    {
        public static Snapshot Of(Registration r) => new(r.CharacterType, r.CharacterName, r.CharacterGroup, r.CharacterDescription, r.AssignedGroup);
    }

    /// <summary>
    /// Trägt die Unterschiede zu <paramref name="before"/> in den Verlauf ein (gespeichert wird mit dem Ticket).
    /// <paramref name="staff"/> = wer aus der Orga geändert hat; null = die teilnehmende Person, dann bekommt das Ticket die Markierung.
    /// </summary>
    public static bool Record(AppDbContext db, Registration reg, Snapshot before, DateTime nowUtc, string? staff)
    {
        var after = Snapshot.Of(reg);
        var any = false;
        void Compare(string field, string? a, string? b)
        {
            if (Clean(a) == Clean(b)) return;
            Add(db, reg.Id, nowUtc, staff, field, Clean(a), Clean(b));
            any = true;
        }
        Compare("type", before.Type, after.Type);
        Compare("name", before.Name, after.Name);
        Compare("group", before.Group, after.Group);
        Compare("description", before.Description, after.Description);
        Compare("assignedGroup", before.AssignedGroup, after.AssignedGroup);
        if (any && staff == null) reg.CharacterChangedAt = nowUtc;
        return any;
    }

    private static void Add(AppDbContext db, Guid registrationId, DateTime at, string? staff, string field, string? oldValue, string? newValue) =>
        db.RegistrationCharacterChanges.Add(new RegistrationCharacterChange
        {
            Id = Guid.NewGuid(), RegistrationId = registrationId, ChangedAt = at, ByParticipant = staff == null, ChangedBy = staff,
            Field = field, OldValue = oldValue, NewValue = newValue,
        });

    /// <summary>Zeitpunkt in der Genauigkeit von Postgres, damit er beim Abhaken der Markierung wiedererkannt wird.</summary>
    public static DateTime Now()
    {
        var now = DateTime.UtcNow;
        return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }
}
