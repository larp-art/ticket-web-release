namespace LarpArt.Domain.Entities;

public class CharacterApplication
{
    public Guid Id { get; set; }
    public Guid? RegistrationId { get; set; }
    public Registration? Registration { get; set; }

    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string CharacterType { get; set; } = string.Empty;
    // Kurzer Titel der Bewerbung (Charaktername oder Konzept), damit sich mehrere Bewerbungen einer Anmeldung unterscheiden
    public string? Title { get; set; }
    public string Description { get; set; } = string.Empty;

    /// <summary>Bilder in der Reihenfolge der Anzeige. Wie viele neue erlaubt sind, steht in <see cref="SiteSettings.MaxApplicationImages"/>.</summary>
    public List<string> ImageUrls { get; set; } = [];

    // Pending | Accepted | Rejected
    public string Status { get; set; } = "Pending";
    public string? ReviewNote { get; set; }

    /// <summary>
    /// Zulassung, nur bei angenommenen Bewerbungen: false = Zulassung offen. Angenommen heißt, dass der Charakter passt;
    /// zugelassen ist der eine, der an der Veranstaltung teilnimmt (höchstens einer je Anmeldung, oft erst nach einer Losung).
    /// </summary>
    public bool IsAdmitted { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public void Accept(string? note = null)
    {
        Status = "Accepted";
        ReviewNote = note?.Trim();
    }

    public void Reject(string? note = null)
    {
        Status = "Rejected";
        ReviewNote = note?.Trim();
        IsAdmitted = false;
    }

    public void ResetToPending()
    {
        Status = "Pending";
        IsAdmitted = false;
    }

    public const int MaxTitleLength = 120;
    public const int MaxApplicationsLimit = 20;
}
