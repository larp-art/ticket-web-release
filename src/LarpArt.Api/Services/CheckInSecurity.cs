using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LarpArt.Infrastructure.Data;
using Microsoft.IdentityModel.Tokens;

namespace LarpArt.Api.Services;

// Absicherung der Check-In-App (API v2):
//  - Check-In-Token: Die App behält NICHT das normale Web-Login (das alle Rollen auf der ganzen Webseite trägt), sondern bekommt
//    beim Anmelden auf dem Gerät ein eigenes Token, das nur für /api/checkin/v2 und nur zusammen mit diesem Gerät gilt
//    (Program.cs lehnt es überall sonst ab). Gerät sperren oder Passwort ändern macht es wertlos.
//  - Sitzungsschlüssel: Jede Sitzung bekommt einen Zufallsschlüssel, den die App nur PIN-verschlüsselt speichert. Jede Aktion
//    trägt eine HMAC-Signatur damit — so kann niemand mit dem Gerät Aktionen im Namen einer anderen Person einreichen.
public static class CheckInSecurity
{
    public const string DeviceClaim = "checkin_device";
    public const string ScopeClaim = "scope";
    public const string Scope = "checkin-app";
    public const string PathPrefix = "/api/checkin/v2";

    public static Guid? DeviceOf(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(DeviceClaim), out var id) ? id : null;

    public static string IssueToken(ApplicationUser user, IEnumerable<string> roles, Guid deviceId, DateTime expires, IConfiguration config)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email ?? ""),
            new(ClaimTypes.Name, $"{user.FirstName} {user.LastName}".Trim()),
            new("SecurityStamp", user.SecurityStamp ?? ""),
            new(ScopeClaim, Scope),
            new(DeviceClaim, deviceId.ToString()),
        };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Secret"]!));
        var token = new JwtSecurityToken(config["Jwt:Issuer"], config["Jwt:Audience"], claims,
            expires: expires, signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static string NewSigningKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    // Signierter Inhalt einer Aktion — App (CheckIn.Core/OperationSigner) und Server bilden ihn gleich
    // Ohne das Offline-Kennzeichen: die App setzt es erst nachträglich, wenn das Netz fehlt (es entscheidet nur Konflikt vs. Ablehnung)
    public static string Canonical(OperationDto op)
    {
        var data = op.Data is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) } d ? JsonSerializer.Serialize(d) : "";
        var time = new DateTimeOffset(DateTime.SpecifyKind(op.ClientTime.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        return string.Join('|', op.Id.ToString("N"), op.UserId.ToString("N"), op.Type, op.RegistrationId?.ToString("N") ?? "",
            time.ToString(System.Globalization.CultureInfo.InvariantCulture), data);
    }

    public static bool VerifySignature(OperationDto op, string signingKey)
    {
        if (string.IsNullOrEmpty(op.Signature) || string.IsNullOrEmpty(signingKey)) return false;
        byte[] given;
        try { given = Convert.FromBase64String(op.Signature); }
        catch (FormatException) { return false; }
        var expected = HMACSHA256.HashData(Convert.FromBase64String(signingKey), Encoding.UTF8.GetBytes(Canonical(op)));
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }
}
