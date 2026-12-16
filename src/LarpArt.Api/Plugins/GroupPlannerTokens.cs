using System.Text.Json;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Freigabe für Gruppenplaner: „Meine Buchung“ hat kein Konto, nur E-Mail und Buchungscode. Wer dort als Gruppenplaner seiner
/// Fläche markiert ist (<see cref="Domain.Entities.DistributionMarker.GroupPlanner"/>), bekommt ein signiertes, befristetes
/// Kennzeichen für das Addon. Das Addon prüft es bei jeder Anfrage über den Dienst <see cref="PluginDetailPlans.GroupPlannerKey"/>;
/// dabei zählt der aktuelle Stand: Wer nicht mehr Gruppenplaner ist oder die Fläche gewechselt hat, kommt nicht mehr hinein.
/// </summary>
public sealed class GroupPlannerTokens(IDataProtectionProvider protection)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private readonly ITimeLimitedDataProtector protector =
        protection.CreateProtector("LarpArt.GroupPlanner.v1").ToTimeLimitedDataProtector();
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public string Create(Guid registrationId) => protector.Protect(registrationId.ToString("N"), Lifetime);

    /// <summary>JSON <c>{ slug, positionId, shapeId, registrationId, name }</c> oder null (ungültig, abgelaufen, nicht mehr Gruppenplaner).</summary>
    public async Task<string?> CheckAsync(IServiceProvider services, string token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 2000) return null;
        Guid registrationId;
        try
        {
            if (!Guid.TryParseExact(protector.Unprotect(token), "N", out registrationId)) return null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var planner = await db.DistributionMarkers.AsNoTracking()
            .Where(m => m.RegistrationId == registrationId && m.GroupPlanner && m.ShapeId != null
                && !m.Registration.IsDeleted && m.Registration.Status != "Cancelled" && m.Registration.Status != "Transferred")
            .Select(m => new
            {
                Slug = m.Position.Event.Slug, m.PositionId, ShapeId = m.ShapeId!.Value, m.RegistrationId,
                Name = (m.Registration.FirstName + " " + m.Registration.LastName).Trim(),
            })
            .FirstOrDefaultAsync(ct);
        return planner == null ? null : JsonSerializer.Serialize(planner, Web);
    }
}
