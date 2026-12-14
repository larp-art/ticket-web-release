using System.Security.Claims;
using LarpArt.Application;

namespace LarpArt.Api.Services;

// Wer den Zugangscode (CryptCode) einer Anmeldung sehen darf. Er ist der Schlüssel zu "Meine Buchung" und erlaubt dort
// eine Buchung zu stornieren/übertragen/ändern — deshalb ein eigenes Recht der Rollen-Matrix ("Zugangscode sehen",
// RoleConfig.CanSeeAccessCode; vorbelegt für EventManager), Admin immer. Gilt für Teilnehmerliste der Ticketverwaltung,
// Check-In-Listen und Platzhalter {{code}} in Infomail-Vorschauen; Mails an die Teilnehmenden enthalten ihren Code weiterhin.
public static class CryptCodeAccess
{
    public static async Task<bool> CanSeeAsync(ClaimsPrincipal user, IPermissionService permissions, Guid eventId, CancellationToken ct = default) =>
        permissions.IsAdmin(user) || await permissions.CanSeeAccessCodeAsync(user, eventId, ct);
}
