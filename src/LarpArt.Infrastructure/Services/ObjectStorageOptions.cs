using Microsoft.Extensions.Configuration;

namespace LarpArt.Infrastructure.Services;

/// <summary>
/// Zugang zum Bildspeicher der Galerien (S3-Schnittstelle). Zwei Wege:
/// <list type="bullet">
/// <item><b>Beliebiger S3-kompatibler Anbieter</b> (z. B. mit Servern in der EU): <c>ObjectStorage:Endpoint</c> und
/// <c>ObjectStorage:PublicBaseUrl</c>, dazu je nach Anbieter <c>ObjectStorage:Region</c>. Die Schlüssel stehen in
/// <c>ObjectStorage:AccessKey</c>/<c>SecretKey</c> oder, wie bisher, in <c>Cloudflare:R2AccessKey</c>/<c>R2SecretKey</c>
/// (dieselben Secret-Dateien, damit eine Installation beim Anbieterwechsel keine neuen Secrets braucht).</item>
/// <item><b>Cloudflare R2 wie bisher</b>: ohne <c>ObjectStorage:Endpoint</c> gelten <c>Cloudflare:AccountId</c>,
/// <c>R2AccessKey</c>, <c>R2SecretKey</c> und <c>R2PublicBaseUrl</c> unverändert.</item>
/// </list>
/// Leere Werte zählen als nicht gesetzt (docker-compose reicht nicht gesetzte Variablen als leeren Text durch).
/// <para>
/// <b>Leere Schlüssel auf dem Cloudflare-Weg sind erlaubt:</b> Installationen ohne Galerien haben leere Secret-Dateien
/// (<c>scripts/generate-secrets.sh</c>, „leer lassen wenn (noch) keine Bildergalerien“). Der Dienst muss damit entstehen,
/// sonst antwortet jede Galerie-Anfrage mit einem Serverfehler, auch die leere Liste. Erst ein Zugriff auf den Speicher
/// scheitert dann. Mit eigenem Endpunkt sind die Schlüssel Pflicht: Wer einen Anbieter einträgt, will ihn benutzen.
/// </para>
/// </summary>
public sealed record ObjectStorageOptions(string Endpoint, string? Region, string AccessKey, string SecretKey, string PublicBaseUrl,
    bool ForcePathStyle, bool Neutral)
{
    public static ObjectStorageOptions From(IConfiguration config)
    {
        static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        string Required(string? value, string name) => Blank(value) ?? throw new InvalidOperationException($"{name} missing");

        var endpoint = Blank(config["ObjectStorage:Endpoint"]);
        var neutral = endpoint != null;

        string Key(string name)
        {
            var value = Blank(config[$"ObjectStorage:{name}"]) ?? config[$"Cloudflare:R2{name}"];
            if (neutral) return Required(value, $"ObjectStorage:{name}");
            // Cloudflare-Weg wie vor der Anbieterwahl: nur ein ganz fehlender Eintrag ist ein Fehler, ein leerer nicht
            return (value ?? throw new InvalidOperationException($"Cloudflare:R2{name} missing")).Trim();
        }
        if (neutral)
        {
            if (!endpoint!.Contains("://")) endpoint = "https://" + endpoint;
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                throw new InvalidOperationException("ObjectStorage:Endpoint is not a valid http(s) address");
            endpoint = endpoint.TrimEnd('/');
        }
        else
            endpoint = $"https://{Required(config["Cloudflare:AccountId"], "Cloudflare:AccountId")}.r2.cloudflarestorage.com";

        return new ObjectStorageOptions(
            endpoint,
            neutral ? Blank(config["ObjectStorage:Region"]) : null,
            Key("AccessKey"),
            Key("SecretKey"),
            // Mit eigenem Endpunkt nie auf die öffentliche Adresse des Cloudflare-Buckets zurückfallen: Die Galerie zeigte sonst
            // Bilder aus einem fremden Speicher.
            neutral
                ? Required(config["ObjectStorage:PublicBaseUrl"], "ObjectStorage:PublicBaseUrl (required with ObjectStorage:Endpoint)").TrimEnd('/')
                : Required(Blank(config["ObjectStorage:PublicBaseUrl"]) ?? config["Cloudflare:R2PublicBaseUrl"], "Cloudflare:R2PublicBaseUrl").TrimEnd('/'),
            ForcePathStyle: !string.Equals(Blank(config["ObjectStorage:ForcePathStyle"]), "false", StringComparison.OrdinalIgnoreCase),
            neutral);
    }
}
