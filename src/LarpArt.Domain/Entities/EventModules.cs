using System.Text.Json;

namespace LarpArt.Domain.Entities;

// Abschaltbare Bereiche einer Veranstaltung aus Event.ModuleConfigJson (JSON-Objekt mit true/false je Schlüssel, gepflegt
// im Veranstaltungs-Editor unter "Konfiguration"). Ein abgeschalteter Bereich ist wirklich aus: Er wird nicht angeboten
// und nicht neu angewendet (öffentliche Seite, Anmeldung, Mails). Seine Daten bleiben gespeichert und gelten wieder, sobald
// er eingeschaltet wird. Was schon berechnet ist (gewährter Rabatt, gebuchte Zusatzbuchung, angewendeter Zuschlag), bleibt.
//
// Fehlt ein Schlüssel, gilt er als an (Verhalten vor den Schaltern), außer bei DefaultOff. Die Migration
// EventModulesFromData schreibt für bestehende Veranstaltungen alle Schlüssel aus ihren Daten, neue Veranstaltungen
// bekommen die Vorlage der Instanz (SiteSettings.EventModuleDefaultsJson).
// Spätzahlerzuschläge haben keinen eigenen Schlüssel: Ihr Schalter ist Event.LateFeeEnabled.
public static class EventModules
{
    public const string TargetAudience = "targetAudience";
    public const string MinAge = "minAge";
    // Eigenes Zielkonto für die Veranstaltung (sonst immer der Standard-Empfänger der Instanz)
    public const string PaymentRecipients = "paymentRecipients";
    // Innerhalb von PaymentRecipients: Zielkonto je Ticketart
    public const string PerCategoryPaymentRecipients = "perCategoryPaymentRecipients";
    public const string PaymentDeadline = "paymentDeadline";
    public const string Discounts = "discounts";
    public const string Cancellation = "cancellation";
    public const string VatPercent = "vatPercent";
    public const string CheckIn = "checkIn";
    // Innerhalb von CheckIn: Barzahlerzuschlag an der Tür
    public const string CashSurcharge = "cashSurcharge";
    public const string Accommodation = "accommodation";
    public const string AdditionalBookings = "additionalBookings";
    public const string CharacterTypes = "characterTypes";
    public const string CateringTavern = "cateringTavern";
    public const string Notices = "notices";
    public const string AdditionalContent = "additionalContent";
    // Ausgebuchte Kategorien bleiben buchbar; solche Anmeldungen kommen als "Anmeldung auf Warteliste" (Status Waitlisted).
    public const string WaitlistWhenFullKey = "waitlistWhenFull";
    // Schlüssel nur der Instanz-Vorlage, landet beim Anlegen in Event.LateFeeEnabled
    public const string LateFees = "lateFees";

    // Die Schalter des Editors und der Vorlage (ohne Warteliste, die steht bei den Plätzen)
    public static readonly string[] Areas =
    [
        TargetAudience, MinAge, PaymentRecipients, PerCategoryPaymentRecipients, PaymentDeadline, Discounts, LateFees, Cancellation,
        VatPercent, CheckIn, CashSurcharge, Accommodation, AdditionalBookings, CharacterTypes, CateringTavern, Notices, AdditionalContent,
    ];

    static readonly HashSet<string> DefaultOff = [PerCategoryPaymentRecipients, WaitlistWhenFullKey, LateFees];

    public static bool IsEnabled(string? moduleConfigJson, string key)
    {
        var values = Parse(moduleConfigJson);
        return values.TryGetValue(key, out var on) ? on : !DefaultOff.Contains(key);
    }

    public static bool On(Event ev, string key) => IsEnabled(ev.ModuleConfigJson, key);

    // Unterbereiche gelten nur, wenn ihr Oberbereich an ist
    public static bool PerCategoryRecipientsOn(Event ev) => On(ev, PaymentRecipients) && On(ev, PerCategoryPaymentRecipients);
    public static bool CashSurchargeOn(Event ev) => On(ev, CheckIn) && On(ev, CashSurcharge);

    public static bool WaitlistWhenFull(string? moduleConfigJson) => IsEnabled(moduleConfigJson, WaitlistWhenFullKey);

    // Preisstufen nach Zahlungseingang statt Zahlungsziel/Spätzahlerzuschlag (Event.PaymentPolicy "Stages" mit Stufen)
    public static bool PriceStagesOn(Event ev) =>
        ev.PaymentPolicy == PaymentPolicies.Stages && !string.IsNullOrWhiteSpace(ev.PriceStagesJson);

    // Wirksames Zahlungsziel: ohne den Bereich gilt die Frist aus der Zahlungsvorlage (Tage), kein festes Datum. Mit Preisstufen
    // gibt es kein Zahlungsziel im eigentlichen Sinn: spätester Zahlungseingang ist der Tag vor Veranstaltungsbeginn (überfällig
    // also erst ab Beginn), bis dahin regeln die Stufen den Preis.
    public static (string Mode, int? Days, DateTime? Date, bool AlwaysShowDate) Deadline(Event ev) =>
        PriceStagesOn(ev)
            ? (PaymentDeadlineModes.Date, null, ev.StartDate.Date.AddDays(-1), false)
            : On(ev, PaymentDeadline)
            ? (ev.PaymentDeadlineMode, ev.PaymentDeadlineDays, ev.PaymentDeadlineDate, ev.PaymentDeadlineAlwaysShowDate)
            : (PaymentDeadlineModes.Days, null, null, false);

    public static int EffectiveMinAge(Event ev) => On(ev, MinAge) ? ev.MinAge : 0;
    public static decimal? EffectiveVatPercent(Event ev) => On(ev, VatPercent) ? ev.VatPercent : null;
    public static string? EffectiveCancellationPolicyJson(Event ev) => On(ev, Cancellation) ? ev.CancellationPolicyJson : null;

    // JSON-Objekt (Schlüssel -> an/aus) lesen; was kein true/false ist, und kaputtes JSON fallen weg
    public static Dictionary<string, bool> Parse(string? json)
    {
        var result = new Dictionary<string, bool>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) result[p.Name] = p.Value.GetBoolean();
        }
        catch (JsonException) { }
        return result;
    }

    public static string Serialize(IReadOnlyDictionary<string, bool> values) => JsonSerializer.Serialize(values);
}
