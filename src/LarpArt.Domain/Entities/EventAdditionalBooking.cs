namespace LarpArt.Domain.Entities;

public class EventAdditionalBooking
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal? Price { get; set; }
    public string? Description { get; set; }
    public int SortOrder { get; set; }

    // null = unbegrenzt verfügbar
    public int? TotalCapacity { get; set; }
    public bool IsAvailableForSelfService { get; set; }
    // Storno durch die Teilnehmenden ("Meine Buchung"), siehe AddonCancellationModes. CancellationTerms: Freitext für
    // "besondere Stornokonditionen" (wird angezeigt, Storno dann nur über die Orga).
    public string CancellationMode { get; set; } = AddonCancellationModes.AsTicket;
    public string? CancellationTerms { get; set; }

    public ICollection<RegistrationAddon> RegistrationAddons { get; set; } = [];
}

// Wie eine Zusatzbuchung storniert werden kann. Wartelistenplätze lassen sich in jedem Fall kostenfrei austragen.
public static class AddonCancellationModes
{
    // jederzeit kostenfrei
    public const string Always = "Always";
    // nach der Storno-Staffel des Tickets: kostenfrei, mit der Gebühr der Stufe oder ab "nur Übertragung" ohne Erstattung
    public const string AsTicket = "AsTicket";
    // nicht durch die Teilnehmenden
    public const string Never = "Never";
    // besondere Stornokonditionen (Freitext), Storno nur über die Orga
    public const string Special = "Special";

    public const int MaxTermsLength = 2000;

    public static bool IsValid(string? mode) => mode is Always or AsTicket or Never or Special;
    public static string Normalize(string? mode) => IsValid(mode) ? mode! : AsTicket;
    public static bool AllowsSelfCancel(string? mode) => Normalize(mode) is Always or AsTicket;
}
