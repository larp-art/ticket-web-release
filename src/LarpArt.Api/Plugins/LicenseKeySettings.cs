using Npgsql;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Woher der Lizenzschlüssel kommt: im Admin-Bereich eingetragen (SiteSettings.LicenseKey, hat Vorrang) oder als Docker-Secret
/// secrets/Licensing__Key. Program.cs liest beides vor app.Build() — der Plugin-Loader braucht das Ergebnis, bevor es einen
/// DbContext gibt — und schreibt den gültigen Schlüssel nach Licensing:Key. Ein im Admin-Bereich geänderter Schlüssel gilt sofort
/// für Hinweis und Kachel (LicenseGuard liest Licensing:Key bei jeder Prüfung); welche Addons geladen werden und die regelmäßige
/// Prüfung (falls beim Start gar kein Schlüssel da war) ändern sich erst mit einem Neustart.
/// </summary>
public sealed class LicenseKeySettings(string? secretKey, string? keyAtStart)
{
    public string? SecretKey { get; } = Clean(secretKey);
    public string? KeyAtStart { get; } = Clean(keyAtStart);

    public const int MaxLength = 200;

    public static string? Clean(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();

    /// <summary>Der gültige Schlüssel: eingetragener vor Secret-Datei.</summary>
    public string? Effective(string? settingsKey) => Clean(settingsKey) ?? SecretKey;

    public static string Source(string? settingsKey, string? secretKey) =>
        Clean(settingsKey) != null ? "settings" : Clean(secretKey) != null ? "secret" : "none";

    /// <summary>Nur Anfang und Ende anzeigen (der Schlüssel selbst verlässt den Server nie wieder).</summary>
    public static string? Mask(string? key)
    {
        key = Clean(key);
        if (key == null) return null;
        return key.Length <= 12 ? new string('•', key.Length) : $"{key[..5]}…{key[^4..]}";
    }

    /// <summary>So lange wartet der Start auf eine noch nicht erreichbare Datenbank (z. B. nach einem Stromausfall startet die
    /// Datenbank auf dem anderen Rechner später). Danach geht es ohne eingetragenen Schlüssel weiter; die Migration scheitert dann
    /// ohnehin, und Docker startet die API neu.</summary>
    public static readonly TimeSpan DatabaseWait = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    /// <summary>Eingetragenen Schlüssel direkt per SQL lesen (vor app.Build()). Fehlt die Spalte oder Tabelle noch (erster Start
    /// nach dem Update, Migration läuft erst danach): sofort null, dann gilt die Secret-Datei. Ist die Datenbank nicht erreichbar,
    /// wird bis <see cref="DatabaseWait"/> erneut versucht, statt still ohne Schlüssel zu starten.</summary>
    public static Task<string?> LoadFromDatabaseAsync(string connectionString, ILogger logger) =>
        LoadWithRetryAsync(async ct =>
        {
            var csb = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 5, CommandTimeout = 5 };
            await using var conn = new NpgsqlConnection(csb.ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("""SELECT "LicenseKey" FROM "SiteSettings" WHERE "LicenseKey" IS NOT NULL LIMIT 1""", conn);
            return await cmd.ExecuteScalarAsync(ct) as string;
        }, logger, DatabaseWait, RetryDelay);

    /// <summary>Kern von <see cref="LoadFromDatabaseAsync"/>, mit austauschbarem Lesen für Tests.</summary>
    public static async Task<string?> LoadWithRetryAsync(Func<CancellationToken, Task<string?>> read, ILogger logger,
        TimeSpan maxWait, TimeSpan retryDelay, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + maxWait;
        var attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                var key = Clean(await read(ct));
                if (attempt > 1) logger.LogInformation("Datenbank nach {Attempts} Versuchen erreichbar, eingetragener Lizenzschlüssel gelesen.", attempt);
                return key;
            }
            catch (PostgresException ex)
            {
                // Die Datenbank hat geantwortet (Spalte/Tabelle fehlt noch, Rechte …): Warten hilft nicht.
                logger.LogInformation("Eingetragener Lizenzschlüssel nicht lesbar ({Message}) — es gilt secrets/Licensing__Key.", ex.MessageText);
                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (DateTime.UtcNow + retryDelay > deadline)
                {
                    logger.LogWarning("Datenbank nach {Attempts} Versuchen nicht erreichbar ({Message}) — Start ohne eingetragenen Lizenzschlüssel.",
                        attempt, ex.Message);
                    return null;
                }
                if (attempt == 1) logger.LogWarning("Datenbank noch nicht erreichbar ({Message}), warte auf sie, um den Lizenzschlüssel zu lesen …", ex.Message);
                await Task.Delay(retryDelay, ct);
            }
        }
    }

    /// <summary>
    /// Nach der Migration, wenn die Datenbank sicher erreichbar ist: Fehlte der eingetragene Schlüssel beim ersten Lesen, aber steht
    /// jetzt einer in der Datenbank, gilt er ab sofort für Hinweis, Kachel und Prüfung (null = nichts zu tun). Welche Addons geladen
    /// sind, ändert sich erst mit dem nächsten Neustart.
    /// </summary>
    public static string? KeyMissedAtStart(string? keyReadAtStart, string? keyInDatabase) =>
        keyReadAtStart == null && Clean(keyInDatabase) is { } key ? key : null;
}
