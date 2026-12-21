using System.Security.Cryptography;
using System.Text;

namespace LarpArt.Api.Services;

/// <summary>
/// Einmalcodes nach RFC 6238 (TOTP) für Authenticator-Apps (Google Authenticator, Bitwarden, Aegis, Ente Auth, …).
/// Bewusst nur die Standardwerte — 6 Ziffern, 30 Sekunden, HMAC-SHA1 —, weil einige Apps (z. B. Google Authenticator)
/// abweichende Angaben im otpauth-Link stillschweigend ignorieren und dann falsche Codes anzeigen.
/// </summary>
public static class Totp
{
    public const int Digits = 6;
    public const int StepSeconds = 30;
    /// <summary>Zulässige Abweichung in Zeitschritten nach vorn und hinten (Uhr des Handys geht etwas falsch).</summary>
    public const int AllowedDrift = 1;
    const int SecretBytes = 20;

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(SecretBytes);

    public static long CurrentStep(DateTimeOffset now) => now.ToUnixTimeSeconds() / StepSeconds;

    public static string Code(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        for (var i = 7; i >= 0; i--) { counter[i] = (byte)(step & 0xff); step >>= 8; }
        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(secret, counter, hash);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    /// <summary>
    /// Prüft einen Code und gibt den Zeitschritt zurück, zu dem er passt — oder null. Schritte bis einschließlich
    /// <paramref name="lastUsedStep"/> gelten nicht mehr: so lässt sich ein abgefangener Code nicht ein zweites Mal verwenden.
    /// </summary>
    public static long? Verify(byte[] secret, string? code, DateTimeOffset now, long? lastUsedStep = null)
    {
        code = Normalize(code);
        if (code is not { Length: Digits }) return null;
        var current = CurrentStep(now);
        for (var step = current - AllowedDrift; step <= current + AllowedDrift; step++)
        {
            if (lastUsedStep is { } last && step <= last) continue;
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, step)), Encoding.ASCII.GetBytes(code)))
                return step;
        }
        return null;
    }

    /// <summary>Nur Ziffern, Leerzeichen und Bindestriche aus dem Eingabefeld entfernt ("123 456" → "123456").</summary>
    public static string? Normalize(string? code)
    {
        if (code == null) return null;
        var digits = new string(code.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return digits.All(char.IsAsciiDigit) ? digits : null;
    }

    /// <summary>Link für den QR-Code. Aussteller vorn im Label und als Parameter, so zeigen alle Apps den Seitennamen an.</summary>
    public static string OtpAuthUri(string issuer, string account, byte[] secret)
    {
        var label = Uri.EscapeDataString(issuer) + ":" + Uri.EscapeDataString(account);
        return $"otpauth://totp/{label}?secret={Base32.Encode(secret)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }
}

/// <summary>Base32 nach RFC 4648 ohne Füllzeichen — das Format, das Authenticator-Apps für den Schlüssel erwarten.</summary>
public static class Base32
{
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Decode(string text)
    {
        text = text.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var result = new List<byte>(text.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in text)
        {
            var v = Alphabet.IndexOf(c);
            if (v < 0) throw new FormatException("Kein gültiges Base32.");
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8)
            {
                result.Add((byte)((buffer >> (bits - 8)) & 0xff));
                bits -= 8;
            }
        }
        return result.ToArray();
    }

    /// <summary>Zum Abtippen in Vierergruppen: "JBSW Y3DP EHPK 3PXP".</summary>
    public static string Grouped(string encoded) =>
        string.Join(' ', Enumerable.Range(0, (encoded.Length + 3) / 4).Select(i => encoded.Substring(i * 4, Math.Min(4, encoded.Length - i * 4))));
}
