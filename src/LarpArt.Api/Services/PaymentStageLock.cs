using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

// Preisstufen (Event.PaymentPolicy "Stages"): Ist der ganze Betrag zum Preis der Stufe eingegangen, die am Eingangstag lief,
// wird der Ticketpreis an der Anmeldung festgeschrieben und steigt danach nicht mehr. Teilzahlungen sichern keinen Preis.
// Nach jeder Änderung des gezahlten Betrags aufrufen, bevor der Status nachgezogen wird. Wird der Betrag nach unten
// korrigiert und reicht danach nicht mehr, fällt die Festschreibung weg (und wird für den Korrekturtag neu geprüft).
public static class PaymentStageLock
{
    public static void Apply(Registration reg, Event ev, IEnumerable<Guid>? selfServiceIds, DateOnly receivedOn, bool decreased = false)
    {
        var paid = reg.PaidTowardsPrice ?? 0;
        if (reg.StagePriceLocked != null)
        {
            if (!decreased) return;
            var lockedTotal = RegistrationPricing.BuildPriceItems(reg, ev, selfServiceIds).Sum(p => p.Price);
            if (paid >= lockedTotal) return;
            Unlock(reg);
        }
        // Neu festschreiben nur mit aktiver Preisstaffel; das Lösen oben gilt auch nach dem Zurückschalten auf Zahlungsziel
        if (!PriceStages.Active(ev)) return;
        if (reg.PaidAmount == null) return;
        var total = RegistrationPricing.BuildPriceItems(reg, ev, selfServiceIds, receivedOn).Sum(p => p.Price);
        if (paid < total) return;

        var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
        var price = PriceStages.TicketPrice(reg, ev, category, receivedOn);
        reg.StagePriceLocked = price.Price ?? 0;
        reg.StageLockedOn = receivedOn;
        reg.StageLockedId = price.Stage?.Id;
        // Die Bezeichnung wird gespeichert: in der Standardsprache der Instanz, egal wer die Zahlung einträgt. Beim Ausgeben
        // wird sie übersetzt, wenn es zur Stufenbezeichnung eine Übersetzung gibt (RegistrationPricing.TicketLine).
        using (L.Use(Languages.Default))
            reg.StageLockedLabel = price.Stage != null ? PriceStages.Describe(price.Stage) : L.T("pricing.stage.regularPrice");
    }

    public static void Unlock(Registration reg)
    {
        reg.StagePriceLocked = null;
        reg.StageLockedOn = null;
        reg.StageLockedId = null;
        reg.StageLockedLabel = null;
    }

    // Eingangstag aus der Anfrage: ohne Angabe heute, nie in der Zukunft
    public static DateOnly ReceivedOn(DateOnly? requested)
    {
        var today = PriceStages.Today();
        return requested is { } d && d <= today ? d : today;
    }
}
