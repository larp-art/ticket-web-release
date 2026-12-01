using System.Globalization;
using System.Text.Json;
using LarpArt.Domain.Entities;

namespace LarpArt.Application;

// Preisstufen nach Zahlungseingang (Event.PaymentPolicy "Stages"): Frühzahlerpreise, die bis zum Event stufenweise steigen.
// Keine Ratenzahlung — maßgeblich ist der Tag, an dem der ganze Betrag eingegangen ist (dann wird der Preis an der Anmeldung
// festgeschrieben, Registration.StagePriceLocked). Jede Stufe gilt bis einschließlich ihres Enddatums (Berliner Kalendertag).
// Fehlt für eine Ticketart der Preis einer Stufe, gilt dort der normale Preis; nach der letzten Stufe gilt immer der normale
// Preis der Ticketart (z. B. Abendkasse).
public sealed class PriceStage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateOnly EndsOn { get; set; }
    public string? Label { get; set; }
    // Preis je Ticketart (Kategorie-Id)
    public Dictionary<Guid, decimal> Prices { get; set; } = [];
}

// Ticketpreis einer Anmeldung: Price, die Stufe (null = normaler Preis), ob festgeschrieben, und die Folgestufe mit ihrem Preis
public sealed record StagePrice(decimal? Price, PriceStage? Stage, bool Locked, string? LockedLabel, PriceStage? NextStage, decimal? NextPrice);

public static class PriceStages
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const int MaxStages = 12;
    public const int MaxLabelLength = 80;

    public static List<PriceStage> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return (JsonSerializer.Deserialize<List<PriceStage>>(json, Json) ?? []).OrderBy(s => s.EndsOn).ToList(); }
        catch (JsonException) { return []; }
    }

    public static string? ToJson(IReadOnlyCollection<PriceStage> stages) =>
        stages.Count == 0 ? null : JsonSerializer.Serialize(stages.OrderBy(s => s.EndsOn), Json);

    // Stufen wirken nur mit der Politik "Stages" und mindestens einer Stufe
    public static bool Active(Event ev) => ev.PaymentPolicy == PaymentPolicies.Stages && Parse(ev.PriceStagesJson).Count > 0;

    public static List<PriceStage> For(Event ev) => ev.PaymentPolicy == PaymentPolicies.Stages ? Parse(ev.PriceStagesJson) : [];

    // Heutiger Berliner Kalendertag
    public static DateOnly Today(DateTime? nowUtc = null) => CancellationSchedules.BerlinDay(nowUtc ?? DateTime.UtcNow);

    // Stufe, die an diesem Tag läuft (null = nach der letzten Stufe)
    public static PriceStage? StageOn(IReadOnlyList<PriceStage> stages, DateOnly day) => stages.FirstOrDefault(s => s.EndsOn >= day);

    public static decimal? PriceIn(PriceStage? stage, EventParticipantCategory? category) =>
        stage != null && category != null && stage.Prices.TryGetValue(category.Id, out var p) ? p : category?.Price;

    // Ticketpreis an einem Tag: festgeschrieben, sonst der Preis der dann laufenden Stufe, sonst der normale Preis.
    // Ein festgeschriebener Preis gilt auch, wenn die Veranstaltung später wieder auf Zahlungsziel umgestellt wurde: Wer zum
    // Stufenpreis vollständig bezahlt hat, schuldet nichts nach.
    public static StagePrice TicketPrice(Registration reg, Event ev, EventParticipantCategory? category, DateOnly day)
    {
        var stages = For(ev);
        if (reg.StagePriceLocked is { } locked)
            return new(locked, stages.FirstOrDefault(s => s.Id == reg.StageLockedId), true, reg.StageLockedLabel, null, null);
        if (stages.Count == 0) return new(category?.Price, null, false, null, null, null);
        var stage = StageOn(stages, day);
        if (stage == null) return new(category?.Price, null, false, null, null, null);
        var next = stages.FirstOrDefault(s => s.EndsOn > stage.EndsOn);
        return new(PriceIn(stage, category), stage, false, null, next, next != null ? PriceIn(next, category) : category?.Price);
    }

    // Staffel der Ticketart einer Anmeldung für die Zahlungsaufforderung: ab der heute laufenden Stufe bis "danach". null, wenn das
    // Event keine Preisstufen hat, der Preis schon festgeschrieben ist oder die Ticketart fehlt.
    public static Interfaces.PriceStageInfo? ForMail(Registration reg, Event ev, DateOnly? day = null)
    {
        if (!Active(ev) || reg.StagePriceLocked != null) return null;
        var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
        if (category == null) return null;
        var today = day ?? Today();
        var stages = For(ev);
        var current = StageOn(stages, today);
        var lines = stages.Where(s => s.EndsOn >= today)
            .Select(s => new Interfaces.PriceStageLine(string.IsNullOrWhiteSpace(s.Label) ? null : s.Label.Trim(), s.EndsOn, PriceIn(s, category), s == current))
            .ToList();
        lines.Add(new Interfaces.PriceStageLine(null, null, category.Price, current == null));
        return new Interfaces.PriceStageInfo(category.Name, lines);
    }

    // Bezeichnung einer Stufe für Preiszeilen und Anzeige: eigene Bezeichnung oder "Preisstufe bis 01.03.2027"
    public static string Describe(PriceStage stage) =>
        string.IsNullOrWhiteSpace(stage.Label) ? $"Preisstufe bis {stage.EndsOn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}" : stage.Label.Trim();

    // Fehlertext für den Editor oder null. Prüft Daten (eindeutig, vor Veranstaltungsbeginn), Preise (nicht negativ) und Längen.
    public static string? Validate(IReadOnlyList<PriceStage> stages, DateOnly eventStartDay)
    {
        if (stages.Count > MaxStages) return $"Höchstens {MaxStages} Preisstufen.";
        if (stages.Select(s => s.EndsOn).Distinct().Count() != stages.Count) return "Zwei Preisstufen enden am selben Tag.";
        foreach (var s in stages)
        {
            if (s.EndsOn >= eventStartDay) return "Preisstufen müssen vor dem Veranstaltungsbeginn enden.";
            if (s.Label?.Trim().Length > MaxLabelLength) return $"Die Bezeichnung einer Preisstufe ist zu lang (höchstens {MaxLabelLength} Zeichen).";
            if (s.Prices.Values.Any(p => p < 0 || p > 100_000)) return "Preise einer Preisstufe müssen zwischen 0 und 100.000 € liegen.";
        }
        return null;
    }
}
