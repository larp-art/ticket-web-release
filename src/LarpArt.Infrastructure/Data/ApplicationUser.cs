using Microsoft.AspNetCore.Identity;

namespace LarpArt.Infrastructure.Data;

public class ApplicationUser : IdentityUser<Guid>
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool UnlimitedTickets { get; set; } = false;
    public bool MustChangePassword { get; set; } = false;
    /// <summary>Zweiter Faktor beim Login (siehe TwoFactorService): "app" (Einmalcode aus einer Authenticator-App) oder
    /// "email" (Code per Mail). Nur gültig zusammen mit <see cref="IdentityUser{TKey}.TwoFactorEnabled"/>.</summary>
    public string? TwoFactorMethod { get; set; }
    /// <summary>Zuletzt gewählte Sprache der Oberfläche: In ihr gehen die Nachrichten ans Konto. null = Standardsprache.</summary>
    public string? Language { get; set; }
}
