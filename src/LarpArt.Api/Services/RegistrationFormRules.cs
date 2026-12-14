using System.Text.Json;
using LarpArt.Domain.Entities;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

// Pflichtfelder des öffentlichen Anmeldeformulars. Vorname, Nachname, E-Mail, Geburtsdatum, Ticketart und AGB sind immer Pflicht
// und hier nicht wählbar. Ein Feld zählt nur, wenn sein Abschnitt im Formular sichtbar ist. Das Frontend prüft dasselbe
// (registrationFormRules.ts), der Server schützt vor Anfragen am Formular vorbei.
public static class RegistrationFormRules
{
    private static readonly string[] Defaults = ["address"];

    public sealed record Answers(string? Address, string? ImportantInfo, string? CategoryInfo, string? CharacterName, string? CharacterGroup,
        string? CharacterType, string? CharacterDescription, bool HasCharacterImage, string? CustomFieldAnswersJson);

    // healthConsentOn: Der Betreiber verlangt die Einwilligung für Gesundheitsdaten (HealthConsent). Dann ist das Feld
    // "Wichtige Informationen" nie Pflicht, auch wenn die Veranstaltung es so eingestellt hat: Wer es ausfüllen muss, muss
    // auch einwilligen, und eine erzwungene Einwilligung ist nicht freiwillig (Art. 7 Abs. 4 DSGVO).
    public static string? FirstMissing(Event ev, EventParticipantCategory category, Answers answers, bool healthConsentOn = false)
    {
        var required = RequiredKeys(ev.RequiredFormFieldsJson);
        bool Missing(string key, string section, string? value) =>
            required.Contains(key) && SectionVisible(ev.FormSectionsJson, section) && string.IsNullOrWhiteSpace(value);

        if (Missing("address", "address", answers.Address)) return L.T("pricing.form.address");
        if (!string.IsNullOrWhiteSpace(category.InfoPrompt) && Missing("categoryInfo", "ticket", answers.CategoryInfo)) return category.InfoPrompt;
        if (!healthConsentOn && Missing("importantInfo", "importantInfo", answers.ImportantInfo)) return L.T("pricing.form.importantInfo");
        var requiredCharacter = RequiredCharacterKeys(ev);
        if (requiredCharacter.Contains("characterName") && string.IsNullOrWhiteSpace(answers.CharacterName)) return L.T("pricing.form.characterName");
        if (requiredCharacter.Contains("characterGroup") && string.IsNullOrWhiteSpace(answers.CharacterGroup)) return L.T("pricing.form.characterGroup");
        if (requiredCharacter.Contains("characterType") && string.IsNullOrWhiteSpace(answers.CharacterType)) return L.T("pricing.form.characterType");
        if (requiredCharacter.Contains("characterDescription") && string.IsNullOrWhiteSpace(answers.CharacterDescription)) return L.T("pricing.form.characterDescription");
        if (required.Contains("characterImage") && SectionVisible(ev.FormSectionsJson, "character") && !answers.HasCharacterImage) return L.T("pricing.form.characterImage");

        if (SectionVisible(ev.FormSectionsJson, "customFields"))
        {
            var given = CustomAnswers(answers.CustomFieldAnswersJson);
            foreach (var field in ev.RegistrationFields.Where(f => f.IsRequired).OrderBy(f => f.SortOrder))
                if (!given.Contains(field.Id.ToString())) return field.Label;
        }
        return null;
    }

    // Pflichtangaben zum Charakter (ohne Bild), auch beim Anpassen im Ticket (CharacterEditing)
    public static List<string> RequiredCharacterKeys(Event ev)
    {
        if (!SectionVisible(ev.FormSectionsJson, "character")) return [];
        var required = RequiredKeys(ev.RequiredFormFieldsJson);
        return new[] { "characterName", "characterGroup", "characterType", "characterDescription" }
            .Where(key => required.Contains(key)
                && (key != "characterType" || (EventModules.On(ev, EventModules.CharacterTypes) && HasCharacterTypes(ev.CharacterTypesJson))))
            .ToList();
    }

    public static HashSet<string> RequiredKeys(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [.. Defaults];
        try { return [.. JsonSerializer.Deserialize<List<string>>(json) ?? [.. Defaults]]; }
        catch (JsonException) { return [.. Defaults]; }
    }

    private static bool SectionVisible(string? formSectionsJson, string key)
    {
        if (string.IsNullOrWhiteSpace(formSectionsJson)) return true;
        try
        {
            using var doc = JsonDocument.Parse(formSectionsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return true;
            foreach (var section in doc.RootElement.EnumerateArray())
                if (section.TryGetProperty("key", out var k) && k.GetString() == key
                    && section.TryGetProperty("visible", out var v) && v.ValueKind == JsonValueKind.False)
                    return false;
            return true;
        }
        catch (JsonException) { return true; }
    }

    private static bool HasCharacterTypes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { return JsonSerializer.Deserialize<List<string>>(json) is { Count: > 0 }; }
        catch (JsonException) { return false; }
    }

    // Antworten sind Text oder eine Liste (Mehrfachauswahl); leere zählen nicht
    private static HashSet<string> CustomAnswers(string? json)
    {
        var filled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return filled;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return filled;
            foreach (var answer in doc.RootElement.EnumerateObject())
            {
                var hasValue = answer.Value.ValueKind switch
                {
                    JsonValueKind.String => !string.IsNullOrWhiteSpace(answer.Value.GetString()),
                    JsonValueKind.Array => answer.Value.GetArrayLength() > 0,
                    _ => false,
                };
                if (hasValue) filled.Add(answer.Name);
            }
        }
        catch (JsonException) { }
        return filled;
    }
}
