using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>
/// Die Sprache, die eine Anfrage ausdrücklich nennt (Kopfzeile X-Language der Oberfläche oder ?lang=), als aktiver
/// Sprachcode. null ohne Angabe oder bei unbekannter Sprache: Programme ohne Sprachwahl (Check-In-App, Schnittstellen)
/// sollen die am Konto gemerkte Sprache nicht auf die Standardsprache zurückstellen.
/// </summary>
public static class RequestLanguage
{
    public static string? Explicit(HttpContext? context)
    {
        if (context == null) return null;
        var requested = context.Request.Headers[RequestLanguageMiddleware.Header].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(requested)) requested = context.Request.Query[RequestLanguageMiddleware.Query].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(requested)) return null;
        var code = Languages.Normalize(requested);
        // Normalize fällt bei Unbekanntem auf die Standardsprache zurück: nur übernehmen, wenn wirklich diese Sprache gemeint war
        var asked = requested.Trim().ToLowerInvariant();
        return asked == code || asked.StartsWith(code + "-", StringComparison.Ordinal) || asked.StartsWith(code + "_", StringComparison.Ordinal) ? code : null;
    }
}
