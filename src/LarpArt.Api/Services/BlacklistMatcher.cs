using System.Globalization;
using System.Text;
using LarpArt.Domain.Entities;

namespace LarpArt.Api.Services;

/// <summary>Welche Angaben einer Anmeldung zu einem Blacklist-Eintrag passen. Stärkster Treffer zuerst.</summary>
public static class BlacklistMatchKinds
{
    public const string Email = "email";                     // gleiche E-Mail-Adresse
    public const string NameAndBirthDate = "nameBirthDate";  // gleicher Name und gleiches Geburtsdatum
    public const string Name = "name";                       // gleicher Name, Eintrag ohne Geburtsdatum
}

public sealed record BlacklistMatch(Guid EntryId, string Kind);

/// <summary>
/// Gleicht Anmeldungen mit der Blacklist ab. Bewusst großzügig — ein Treffer heißt nur "prüfen", nie "abweisen":
/// Namen ohne Groß/Klein, Umlaute ausgeschrieben, Akzente und Satzzeichen entfernt, Vor-/Nachname auch vertauscht,
/// beim Vornamen reicht der erste (z.B. Eintrag "Max", Anmeldung "Max Peter"). Hat der Eintrag ein Geburtsdatum,
/// zählt ein Namenstreffer nur bei gleichem Datum. Die E-Mail-Adresse trifft unabhängig vom Namen.
/// </summary>
public static class BlacklistMatcher
{
    public static BlacklistMatch? Match(IReadOnlyCollection<BlacklistEntry> entries,
        string firstName, string lastName, string? email, DateTime? birthDate)
    {
        if (entries.Count == 0) return null;
        var mail = NormalizeEmail(email);
        var first = NormalizeName(firstName);
        var last = NormalizeName(lastName);
        var birth = birthDate is { } b && b.Year > 1 ? b.Date : (DateTime?)null;

        BlacklistMatch? best = null;
        foreach (var e in entries)
        {
            string? kind = null;
            if (mail != null && NormalizeEmail(e.Email) is { } entryMail && entryMail == mail)
                kind = BlacklistMatchKinds.Email;
            else if (NamesMatch(NormalizeName(e.FirstName), NormalizeName(e.LastName), first, last))
            {
                if (e.BirthDate is not { } entryBirth) kind = BlacklistMatchKinds.Name;
                else if (birth == entryBirth.Date) kind = BlacklistMatchKinds.NameAndBirthDate;
            }
            if (kind == null) continue;
            if (best == null || Rank(kind) < Rank(best.Kind)) best = new BlacklistMatch(e.Id, kind);
            if (kind == BlacklistMatchKinds.Email) break;
        }
        return best;
    }

    private static int Rank(string kind) => kind switch
    {
        BlacklistMatchKinds.Email => 0,
        BlacklistMatchKinds.NameAndBirthDate => 1,
        _ => 2,
    };

    private static bool NamesMatch(string entryFirst, string entryLast, string first, string last)
    {
        if (entryLast.Length == 0 || (last.Length == 0 && first.Length == 0)) return false;
        return (entryLast == last && FirstNamesMatch(entryFirst, first))
            || (entryLast == first && FirstNamesMatch(entryFirst, last));
    }

    // Leerer Vorname im Eintrag passt nicht pauschal — sonst träfe "Müller" alle Müllers.
    private static bool FirstNamesMatch(string entryFirst, string first)
    {
        if (entryFirst.Length == 0 || first.Length == 0) return false;
        if (entryFirst == first) return true;
        return FirstToken(entryFirst) == FirstToken(first);
    }

    private static string FirstToken(string name)
    {
        var i = name.IndexOf(' ');
        return i < 0 ? name : name[..i];
    }

    public static string? NormalizeEmail(string? email)
    {
        var e = email?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(e) ? null : e;
    }

    /// <summary>Kleinschreibung, ä→ae, ö→oe, ü→ue, ß→ss, Akzente weg, alles außer Buchstaben/Ziffern wird zu einem Leerzeichen.</summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var s = name.Trim().ToLowerInvariant()
            .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        var decomposed = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var space = false;
        foreach (var c in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c))
            {
                if (space && sb.Length > 0) sb.Append(' ');
                sb.Append(c);
                space = false;
            }
            else space = true;
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
