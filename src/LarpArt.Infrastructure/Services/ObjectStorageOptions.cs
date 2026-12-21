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

    /// <summary>
    /// Wirksamer Zugang aus den Einstellungen (Einstellungen → R2-Buckets) über der Server-Konfiguration: Jeder gesetzte Wert in
    /// <paramref name="stored"/> ersetzt den aus <paramref name="config"/>, jeder leere lässt ihn stehen. Danach gelten dieselben
    /// Regeln wie in <see cref="From"/>. Ohne vollständigen Zugang kommt statt einer Ausnahme der Grund zurück: Die Instanz
    /// läuft dann ohne Bildspeicher weiter, nur Galerie-Zugriffe scheitern.
    /// </summary>
    public static (ObjectStorageOptions? Options, string? Error) Resolve(IConfiguration config, StoredStorageSettings? stored)
    {
        var overrides = new Dictionary<string, string?>();
        if (stored != null)
        {
            // Cloudflare ausdrücklich gewählt: eine S3-Adresse aus der Server-Konfiguration gilt nicht mehr
            if (stored.Provider == StoredStorageSettings.Cloudflare) overrides["ObjectStorage:Endpoint"] = "";
            else if (stored.Provider == StoredStorageSettings.S3 && stored.Endpoint != null) overrides["ObjectStorage:Endpoint"] = stored.Endpoint;
            if (stored.AccountId != null) overrides["Cloudflare:AccountId"] = stored.AccountId;
            if (stored.Region != null) overrides["ObjectStorage:Region"] = stored.Region;
            if (stored.PublicBaseUrl != null) overrides["ObjectStorage:PublicBaseUrl"] = stored.PublicBaseUrl;
            if (stored.ForcePathStyle is { } pathStyle) overrides["ObjectStorage:ForcePathStyle"] = pathStyle ? "true" : "false";
            if (stored.AccessKey != null) overrides["ObjectStorage:AccessKey"] = stored.AccessKey;
            if (stored.SecretKey != null) overrides["ObjectStorage:SecretKey"] = stored.SecretKey;
        }
        var effective = overrides.Count == 0 ? config
            : new ConfigurationBuilder().AddConfiguration(config).AddInMemoryCollection(overrides).Build();
        // Anderer Anbieter gewählt, aber keine S3-Adresse, weder hier noch in der Server-Konfiguration: nicht still auf Cloudflare
        if (stored?.Provider == StoredStorageSettings.S3 && string.IsNullOrWhiteSpace(effective["ObjectStorage:Endpoint"]))
            return (null, "ObjectStorage:Endpoint missing");
        try
        {
            return (From(effective), null);
        }
        catch (InvalidOperationException ex)
        {
            return (null, ex.Message);
        }
    }
}

/// <summary>
/// Bildspeicher-Zugang aus den Einstellungen, Schlüssel schon entschlüsselt. Jeder Wert ist optional: null = Wert aus der
/// Server-Konfiguration.
/// </summary>
public sealed record StoredStorageSettings(string? Provider = null, string? AccountId = null, string? Endpoint = null, string? Region = null,
    string? PublicBaseUrl = null, bool? ForcePathStyle = null, string? AccessKey = null, string? SecretKey = null)
{
    public const string Cloudflare = "cloudflare";
    public const string S3 = "s3";

    public bool IsEmpty => this == new StoredStorageSettings();
}

/// <summary>
/// Der gerade wirksame Bildspeicher-Zugang (Singleton). Beim Start aus der Server-Konfiguration, danach aus den Einstellungen
/// (ObjectStorageConfig.ApplyAsync beim Start und nach jeder Änderung). Der Speicherdienst liest ihn bei jedem Zugriff, eine
/// Änderung gilt also ohne Neustart.
/// </summary>
public sealed class ObjectStorageAccess
{
    sealed record State(ObjectStorageOptions? Options, string? Error);

    private volatile State _state;

    public ObjectStorageAccess(IConfiguration config)
    {
        var (options, error) = ObjectStorageOptions.Resolve(config, null);
        _state = new State(options, error);
    }

    public ObjectStorageAccess(ObjectStorageOptions options) => _state = new State(options, null);

    /// <summary>null, wenn der Zugang unvollständig ist; der Grund steht dann in <see cref="Error"/>.</summary>
    public ObjectStorageOptions? Options => _state.Options;
    public string? Error => _state.Error;

    public void Set(ObjectStorageOptions? options, string? error) => _state = new State(options, options == null ? error ?? "not configured" : null);
}
