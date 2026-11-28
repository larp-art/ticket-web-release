namespace LarpArt.Api.Services;

// Versionsvertrag der Check-In-API (v2) mit der Check-In-App (Repo Larp-Art-Desktop, ApiContract.SupportedVersion).
// Die App fragt GET /api/checkin/v2/contract ab und verlangt ein Update, wenn Version größer ist als die Nummer, die sie
// kennt, oder ihre eigene Version kleiner als MinAppVersion.
//
// Wächter: docs/checkin-api.lock hält Version, MinAppVersion und eine Prüfsumme der vertragsrelevanten Stellen fest
// (CheckInContractTests, CI-Job checkin-contract). Ändert sich dort etwas, schlägt die Prüfung fehl, bis jemand entscheidet:
//   - die App muss angepasst werden → Version erhöhen: scripts/checkin-contract-update.sh --bump
//   - rein intern/abwärtskompatibel (Kommentar, neues optionales Feld) → nur Prüfsumme erneuern: scripts/checkin-contract-update.sh
// Reihenfolge beim Ausrollen einer höheren Version: erst die passende App veröffentlichen, dann dieses System.
public static class CheckInApiContract
{
    public const int Version = 1;

    // Kleinste App-Version, die dieser Server annimmt (ältere Apps zeigen "Update nötig")
    public const string MinAppVersion = "1.0.0";

    // Optional für die Anzeige: Version dieser Installation (z. B. aus dem Release, Umgebungsvariable LARPART_VERSION)
    public static string? ServerVersion => Environment.GetEnvironmentVariable("LARPART_VERSION") is { Length: > 0 } v ? v.Trim() : null;
}
