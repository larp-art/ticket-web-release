namespace LarpArt.Api.Services;

// Mindestalter einer Veranstaltung: maßgeblich ist das Alter am ersten Veranstaltungstag (deutsche Zeit).
public static class AgeRules
{
    /// <summary>Vollendete Lebensjahre am Stichtag. Wer am 29. Februar geboren ist, wird in Nicht-Schaltjahren erst am 1. März
    /// ein Jahr älter (Lebensjahr endet mit Ablauf des 28. Februar, §§ 187, 188 BGB) — rechnet die Anmeldeseite genauso.</summary>
    public static int AgeOn(DateOnly birthDate, DateOnly day)
    {
        var age = day.Year - birthDate.Year;
        if (day.Month < birthDate.Month || (day.Month == birthDate.Month && day.Day < birthDate.Day)) age--;
        return age;
    }

    /// <summary>Erster Veranstaltungstag. Event.StartDate wird als deutsche Ortszeit eingegeben und nur als UTC markiert gespeichert
    /// (der Editor schickt „2027-05-01T23:00“ unverändert) — der Kalendertag ist also direkt der Datumsteil, ohne Umrechnung.</summary>
    public static DateOnly EventDay(DateTime start) => DateOnly.FromDateTime(start);

    /// <summary>Geburtsdatum aus der Anmeldung (der Browser schickt Mitternacht UTC des gewählten Tags).</summary>
    public static DateOnly BirthDay(DateTime birthDate) => DateOnly.FromDateTime(birthDate);

    /// <summary>Fehlermeldung, wenn das Geburtsdatum unplausibel ist oder das Mindestalter am ersten Veranstaltungstag nicht erreicht wird; sonst null.</summary>
    public static string? Check(DateTime birthDate, DateTime eventStartUtc, int minAge, DateOnly today)
    {
        var birth = BirthDay(birthDate);
        if (birth > today || AgeOn(birth, today) > 120)
            return "Bitte ein gültiges Geburtsdatum angeben.";
        if (minAge <= 0) return null;
        var age = AgeOn(birth, EventDay(eventStartUtc));
        return age < minAge
            ? $"Für diese Veranstaltung gilt ein Mindestalter von {minAge} Jahren. Zum Veranstaltungsbeginn bist du {age}."
            : null;
    }
}
