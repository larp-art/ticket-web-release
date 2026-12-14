using System.Collections.Concurrent;

namespace LarpArt.Api.Telemetry;

/// <summary>
/// Feste Namen der Telemetrie-Zähler. Nur Zahlen je Stunde, nie Bezug zu Personen (keine IDs, Namen, Adressen, Inhalte).
/// Addon-Nutzung zählt unter "addon:&lt;Key&gt;" (siehe TelemetryAddonUsageMiddleware).
/// </summary>
public static class TelemetryKeys
{
    public const string Anmeldung = "anmeldung";
    public const string AnmeldungTuer = "anmeldung.tuer";
    public const string AnmeldungUebertragung = "anmeldung.uebertragung";
    public const string Bestaetigt = "anmeldung.bestaetigt";
    public const string Bezahlt = "anmeldung.bezahlt";
    public const string Bewerbung = "bewerbung";
    public const string BewerbungAngenommen = "bewerbung.angenommen";
    public const string BewerbungAbgelehnt = "bewerbung.abgelehnt";
    public const string KontoNeu = "konto.neu";
    public const string PasswortResetAngefordert = "passwort.reset.angefordert";
    public const string PasswortResetAbgeschlossen = "passwort.reset.abgeschlossen";
    public const string LoginErfolgreich = "login.erfolgreich";
    public const string LoginFehlversuch = "login.fehlversuch";
    public const string InfomailVersand = "infomail.versand";
    public const string InfomailEmpfaenger = "infomail.empfaenger";

    public const string DauerAnmeldungBisBestaetigung = "dauer.anmeldung_bis_bestaetigung";
    public const string DauerBestaetigungBisBewerbung = "dauer.bestaetigung_bis_bewerbung";
    public const string DauerZahlungsaufforderungBisBezahlt = "dauer.zahlungsaufforderung_bis_bezahlt";

    public const string AddonPrefix = "addon:";
    public const string DurationPrefix = "dauer.";

    public static string Addon(string addonKey) => AddonPrefix + addonKey;
}

/// <summary>
/// Sammelt Zähler und Dauern je volle Stunde im Speicher (Singleton, threadsicher). TelemetryService holt den Stand jede Minute
/// ab und schreibt ihn in TelemetryCounters. Zählen kostet nur einen Wörterbuchzugriff, also auch je Anfrage unbedenklich.
/// </summary>
public sealed class TelemetryRecorder(TimeProvider time)
{
    public sealed class Bucket
    {
        public long Count;
        public double Sum;
        public double Min = double.MaxValue;
        public double Max;
        public bool IsDuration;
    }

    private ConcurrentDictionary<(DateTime Hour, string Key), Bucket> _buckets = new();

    public static DateTime HourOf(DateTime utc) =>
        new(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);

    public DateTime CurrentHour => HourOf(time.GetUtcNow().UtcDateTime);

    public void Count(string key, long n = 1)
    {
        if (n <= 0) return;
        var b = _buckets.GetOrAdd((CurrentHour, key), _ => new Bucket());
        Interlocked.Add(ref b.Count, n);
    }

    /// <summary>Eine Dauer (z. B. Anmeldung bis Bestätigung). Negative Dauern (Altdaten, Uhrzeitsprung) werden verworfen.</summary>
    public void Duration(string key, TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) return;
        var seconds = Math.Round(duration.TotalSeconds);
        var b = _buckets.GetOrAdd((CurrentHour, key), _ => new Bucket { IsDuration = true });
        lock (b)
        {
            b.IsDuration = true;
            b.Count++;
            b.Sum += seconds;
            if (seconds < b.Min) b.Min = seconds;
            if (seconds > b.Max) b.Max = seconds;
        }
    }

    /// <summary>Alles bisher Gezählte herausnehmen (für das Schreiben in die Datenbank). Danach beginnt der Speicher leer.</summary>
    public IReadOnlyDictionary<(DateTime Hour, string Key), Bucket> Drain() =>
        Interlocked.Exchange(ref _buckets, new ConcurrentDictionary<(DateTime Hour, string Key), Bucket>());

    /// <summary>Konnte ein abgeholter Stand nicht gespeichert werden, kommt er zurück und wird beim nächsten Mal mitgeschrieben.</summary>
    public void Restore(IReadOnlyDictionary<(DateTime Hour, string Key), Bucket> drained)
    {
        foreach (var (k, src) in drained)
        {
            var b = _buckets.GetOrAdd(k, _ => new Bucket { IsDuration = src.IsDuration });
            if (!src.IsDuration)
            {
                Interlocked.Add(ref b.Count, src.Count);
                continue;
            }
            lock (b)
            {
                b.Count += src.Count;
                b.IsDuration = true;
                b.Sum += src.Sum;
                b.Min = Math.Min(b.Min, src.Min);
                b.Max = Math.Max(b.Max, src.Max);
            }
        }
    }
}
