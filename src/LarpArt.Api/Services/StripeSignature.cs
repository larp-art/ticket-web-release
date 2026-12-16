using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LarpArt.Api.Services;

/// <summary>
/// Signatur eines Stripe-Webhooks prüfen. Kopfzeile <c>Stripe-Signature: t=&lt;Unix-Zeit&gt;,v1=&lt;hex&gt;[,v1=…]</c>, signiert ist
/// <c>"{t}.{rohe Nutzlast}"</c> mit HMAC-SHA256 und dem Signaturgeheimnis des Endpunkts (<c>whsec_…</c>, als UTF-8-Schlüssel).
/// Mehrere <c>v1</c> kommen vor, solange in Stripe ein altes und ein neues Geheimnis nebeneinander gelten.
/// </summary>
public static class StripeSignature
{
    public const string Header = "Stripe-Signature";
    /// <summary>So alt (oder so weit in der Zukunft) darf der Zeitstempel höchstens sein: Schutz gegen das erneute Einspielen
    /// einer abgefangenen Nachricht.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    const int MaxHeaderLength = 2000;

    public static bool IsValid(ReadOnlySpan<byte> payload, string? header, string? secret, DateTimeOffset now, TimeSpan? tolerance = null)
    {
        if (string.IsNullOrWhiteSpace(header) || string.IsNullOrEmpty(secret) || header.Length > MaxHeaderLength) return false;

        long? timestamp = null;
        var signatures = new List<byte[]>();
        foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0) return false;
            var (name, value) = (part[..separator].Trim(), part[(separator + 1)..].Trim());
            if (name == "t")
            {
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return false;
                timestamp = seconds;
            }
            else if (name == "v1")
            {
                // Eine unlesbare Signatur zählt als falsch, daneben kann eine gültige stehen
                try { signatures.Add(Convert.FromHexString(value)); }
                catch (FormatException) { }
            }
            // Andere Verfahren (v0) werden überlesen
        }
        if (timestamp is not { } time || signatures.Count == 0) return false;
        // Grenzen von DateTimeOffset.FromUnixTimeSeconds
        if (time < -62_135_596_800 || time > 253_402_300_799) return false;
        if ((now - DateTimeOffset.FromUnixTimeSeconds(time)).Duration() > (tolerance ?? Tolerance)) return false;

        var expected = Compute(payload, secret, time);
        var valid = false;
        // Ohne Abbruch beim ersten Treffer: Die Dauer verrät nicht, welche Signatur gepasst hat
        foreach (var signature in signatures)
            valid |= CryptographicOperations.FixedTimeEquals(signature, expected);
        return valid;
    }

    /// <summary>Kopfzeile, wie Stripe sie schickt (für Tests und zum Nachstellen).</summary>
    public static string HeaderFor(ReadOnlySpan<byte> payload, string secret, long timestamp) =>
        $"t={timestamp.ToString(CultureInfo.InvariantCulture)},v1={Convert.ToHexStringLower(Compute(payload, secret, timestamp))}";

    static byte[] Compute(ReadOnlySpan<byte> payload, string secret, long timestamp)
    {
        var prefix = Encoding.UTF8.GetBytes(timestamp.ToString(CultureInfo.InvariantCulture) + ".");
        var signed = new byte[prefix.Length + payload.Length];
        prefix.CopyTo(signed, 0);
        payload.CopyTo(signed.AsSpan(prefix.Length));
        return HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signed);
    }
}
