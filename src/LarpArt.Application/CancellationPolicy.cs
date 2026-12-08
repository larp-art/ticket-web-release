using System.Text.Json;
using LarpArt.Domain.Entities;
using LarpArt.Localization;

namespace LarpArt.Application;

// Storno-Staffel (SiteSettings.CancellationPolicyJson, je Veranstaltung überschreibbar mit Event.CancellationPolicyJson):
// kostenfrei → gegen Gebühr → nur Ticketübertragung → danach nur noch über die Orga.
// Jede Stufe endet nach einer Frist ab Ticketkauf und/oder spätestens eine Frist vor Veranstaltungsbeginn (es gilt, was
// zuerst eintritt); ohne Frist läuft sie bis Veranstaltungsbeginn. Die Stufen folgen aufeinander: Endet eine spätere
// rechnerisch vor der vorigen, entfällt sie für dieses Ticket. Ohne Staffel (null) gilt das alte Verhalten:
// Selbst-Storno jederzeit, ohne Gebühr und ohne Kennzeichen "kostenfrei", keine Übertragung durch Teilnehmende.
public sealed class CancellationPolicy
{
    public CancellationStage Free { get; set; } = new();
    public CancellationStage Fee { get; set; } = new();
    public CancellationStage Transfer { get; set; } = new();
    // Gebühr in der Stufe Fee: Prozent vom Ticketpreis (Summe der Preispositionen) oder fester Betrag (höchstens der Preis)
    public string FeeType { get; set; } = CancellationFeeTypes.Percent;
    public decimal FeeValue { get; set; }
    // Kurzfristige Buchungen: ab Kauf immer mindestens 24 Stunden kostenfrei stornierbar (höchstens bis Veranstaltungsbeginn)
    public bool ShortNoticeGrace { get; set; }
    // Übernahme durch eine Ersatzperson muss die Orga bestätigen (neues Ticket startet "Offen", das alte bleibt bis dahin)
    public bool TransferNeedsApproval { get; set; }

    public const int ShortNoticeGraceHours = 24;
    public const int MaxValue = 999;

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static CancellationPolicy? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<CancellationPolicy>(json, Json); }
        catch (JsonException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    // Staffel der Veranstaltung: eigene (nur mit eingeschaltetem Bereich "Storno"), sonst die der Instanz, sonst keine
    public static CancellationPolicy? For(SiteSettings? settings, Event ev) =>
        Parse(EventModules.EffectiveCancellationPolicyJson(ev)) ?? Parse(settings?.CancellationPolicyJson);

    // Fehlertext für das Formular oder null
    public string? Validate()
    {
        foreach (var (stage, name) in new[] { (Free, L.T("pricing.cancellation.stageFree")), (Fee, L.T("pricing.cancellation.stageFee")), (Transfer, L.T("pricing.cancellation.stageTransfer")) })
        {
            if (stage == null) return L.T("pricing.cancellation.incomplete");
            foreach (var limit in new[] { stage.AfterPurchase, stage.BeforeEvent })
            {
                if (limit == null) continue;
                if (!CancellationUnits.IsValid(limit.Unit)) return L.T("pricing.cancellation.unknownUnit", ("stage", name));
                if (limit.Value is < 0 or > MaxValue) return L.T("pricing.cancellation.valueRange", ("stage", name), ("max", MaxValue));
            }
        }
        if (FeeType is not (CancellationFeeTypes.Percent or CancellationFeeTypes.Fixed)) return L.T("pricing.cancellation.unknownFeeType");
        if (FeeValue < 0 || FeeType == CancellationFeeTypes.Percent && FeeValue > 100)
            return L.T("pricing.cancellation.feeRange");
        if (FeeType == CancellationFeeTypes.Fixed && FeeValue > 100_000) return L.T("pricing.cancellation.feeTooHigh");
        return null;
    }

    // Gebühr für einen Storno in der Stufe Fee bei diesem Ticketpreis (nie mehr als der Preis)
    public decimal FeeFor(decimal ticketPrice)
    {
        var price = Math.Max(0, ticketPrice);
        var fee = FeeType == CancellationFeeTypes.Fixed ? FeeValue : Math.Round(price * FeeValue / 100m, 2, MidpointRounding.AwayFromZero);
        return Math.Min(fee, price);
    }
}

public sealed class CancellationStage
{
    public bool Enabled { get; set; }
    // Stufe endet so lange nach dem Ticketkauf (Ende des Berliner Kalendertags) ...
    public CancellationLimit? AfterPurchase { get; set; }
    // ... und/oder spätestens so lange vor Veranstaltungsbeginn (Ende des Berliner Kalendertags); es gilt das Frühere
    public CancellationLimit? BeforeEvent { get; set; }
}

public sealed class CancellationLimit
{
    public int Value { get; set; }
    public string Unit { get; set; } = CancellationUnits.Days;
}

public static class CancellationUnits
{
    public const string Days = "Days";
    public const string Weeks = "Weeks";
    public const string Months = "Months";
    public static bool IsValid(string? unit) => unit is Days or Weeks or Months;
}

public static class CancellationFeeTypes
{
    public const string Percent = "Percent";
    public const string Fixed = "Fixed";
}

public static class CancellationPhases
{
    // keine Staffel eingestellt: Selbst-Storno jederzeit, ohne Gebühr (Verhalten vor der Staffel)
    public const string Open = "Open";
    public const string Free = "Free";
    public const string Fee = "Fee";
    public const string Transfer = "Transfer";
    // nur noch über die Orga
    public const string Closed = "Closed";
}

// Eine Stufe im Ablauf eines Tickets: von StartsUtc bis EndsUtc (ausschließlich)
public sealed record CancellationWindow(string Phase, DateTime StartsUtc, DateTime EndsUtc);

// Ablauf der Staffel für ein Ticket. Windows enthält nur Stufen mit Dauer, in ihrer Reihenfolge.
public sealed record CancellationSchedule(bool Configured, bool TransferAllowed, IReadOnlyList<CancellationWindow> Windows, bool UnconfirmedFree)
{
    public static readonly CancellationSchedule Unconfigured = new(false, false, [], false);

    public string PhaseAt(DateTime nowUtc)
    {
        if (!Configured) return CancellationPhases.Open;
        // Noch nicht bestätigt (offen, Warteliste): Es gibt noch keinen Vertrag, Storno ist immer kostenfrei
        if (UnconfirmedFree) return CancellationPhases.Free;
        return Windows.FirstOrDefault(w => nowUtc >= w.StartsUtc && nowUtc < w.EndsUtc)?.Phase ?? CancellationPhases.Closed;
    }

    public bool AllowsSelfCancel(DateTime nowUtc) => PhaseAt(nowUtc) is CancellationPhases.Open or CancellationPhases.Free or CancellationPhases.Fee;

    // Storno einer Zusatzbuchung über "Meine Buchung" zum Preis price: was davon fällig bleibt. Ohne Staffel und in der
    // kostenfreien Stufe nichts, in "gegen Gebühr" die Gebühr der Stufe auf den Preis der Zusatzbuchung (Prozent bzw. fester
    // Betrag, höchstens der Preis), ab "nur Übertragung" der volle Preis (Storno erlaubt, aber keine Erstattung).
    public decimal AddonCancellationFee(CancellationPolicy? policy, DateTime nowUtc, decimal price) => PhaseAt(nowUtc) switch
    {
        CancellationPhases.Fee when policy != null => policy.FeeFor(price),
        CancellationPhases.Transfer or CancellationPhases.Closed => Math.Max(0, price),
        _ => 0,
    };

    // Übertragung an eine Ersatzperson: nur mit Stufe "nur Übertragung" und bis zu deren Ende
    public bool AllowsTransfer(DateTime nowUtc) =>
        TransferAllowed && PhaseAt(nowUtc) is CancellationPhases.Free or CancellationPhases.Fee or CancellationPhases.Transfer;
}

public static class CancellationSchedules
{
    static readonly TimeZoneInfo Berlin = FindBerlin();

    static TimeZoneInfo FindBerlin()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch (Exception) { return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"); }
    }

    // Kalendertag in Berlin eines echten UTC-Zeitstempels (CreatedAt)
    public static DateOnly BerlinDay(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Berlin));

    // Ende eines Berliner Kalendertags als UTC-Zeitpunkt (Mitternacht des Folgetags, die liegt nie in einer Zeitumstellung)
    public static DateTime EndOfBerlinDayUtc(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Berlin);

    // Berliner Ortszeit eines UTC-Zeitpunkts (für die Anzeige des Stufenendes)
    public static DateTime ToBerlin(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Berlin);

    // Event.StartDate ist Berliner Ortszeit, nur als UTC markiert gespeichert (siehe Event-Editor) — echter UTC-Zeitpunkt
    public static DateTime EventStartUtc(DateTime startDate)
    {
        var local = DateTime.SpecifyKind(startDate, DateTimeKind.Unspecified);
        if (Berlin.IsInvalidTime(local)) local = local.AddHours(1); // Uhrzeit fällt in die Zeitumstellung (02:xx im März)
        return TimeZoneInfo.ConvertTimeToUtc(local, Berlin);
    }

    // Ende der Veranstaltung als UTC-Zeitpunkt: mit Uhrzeit das Ende, ohne Uhrzeit das Ende des letzten Tags (Berlin)
    public static DateTime EventEndUtc(Event ev) =>
        ev.HasTime ? EventStartUtc(ev.EndDate) : EndOfBerlinDayUtc(DateOnly.FromDateTime(ev.EndDate));

    static DateOnly Shift(DateOnly day, CancellationLimit limit, int sign) => limit.Unit switch
    {
        CancellationUnits.Months => day.AddMonths(sign * limit.Value),
        CancellationUnits.Weeks => day.AddDays(sign * 7 * limit.Value),
        _ => day.AddDays(sign * limit.Value),
    };

    public static CancellationSchedule Compute(CancellationPolicy? policy, Event ev, Registration reg)
    {
        if (policy == null) return CancellationSchedule.Unconfigured;
        var purchase = DateTime.SpecifyKind(reg.CreatedAt, DateTimeKind.Utc);
        var purchaseDay = BerlinDay(purchase);
        var eventStart = EventStartUtc(ev.StartDate);
        var eventDay = DateOnly.FromDateTime(ev.StartDate);

        // Ende einer Stufe: das Früheste aus Frist ab Kauf, Frist vor Veranstaltung und Veranstaltungsbeginn, nie vor der vorigen
        DateTime End(CancellationStage stage, DateTime previousEnd)
        {
            if (!stage.Enabled) return previousEnd;
            var end = eventStart;
            if (stage.AfterPurchase is { } after)
                end = Min(end, EndOfBerlinDayUtc(Shift(purchaseDay, after, +1)));
            if (stage.BeforeEvent is { } before)
                end = Min(end, EndOfBerlinDayUtc(Shift(eventDay, before, -1)));
            return Max(end, previousEnd);
        }

        var freeEnd = End(policy.Free, purchase);
        if (policy.ShortNoticeGrace)
            freeEnd = Max(freeEnd, Min(purchase.AddHours(CancellationPolicy.ShortNoticeGraceHours), Max(eventStart, purchase)));
        var feeEnd = End(policy.Fee, freeEnd);
        var transferEnd = End(policy.Transfer, feeEnd);

        var windows = new List<CancellationWindow>();
        void Add(string phase, DateTime start, DateTime end) { if (end > start) windows.Add(new(phase, start, end)); }
        Add(CancellationPhases.Free, purchase, freeEnd);
        Add(CancellationPhases.Fee, freeEnd, feeEnd);
        Add(CancellationPhases.Transfer, feeEnd, transferEnd);

        return new CancellationSchedule(true, policy.Transfer.Enabled, windows, reg.Status is "Pending" or "Waitlisted");
    }

    static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
