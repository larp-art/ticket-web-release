using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Localization;
using System.Text.Json;

namespace LarpArt.Api.Services;

// Rabatt einer Anmeldung als eigene, negative Preiszeile — dadurch wirkt er überall dort, wo
// Preiszeilen summiert werden (Mails, Zahlungsaufforderung, "Meine Buchung", "bezahlt"-Betrag).
public static class RegistrationPricing
{
    // Preiszeilen einer Anmeldung: Ticketkategorie, bei der Anmeldung gewählte Zusatzbuchungen,
    // nachgebuchte (Self-Service-)Zusatzbuchungen und zuletzt der Rabatt. Die Summe ist der
    // Endpreis — identisch in Mails, Ticketverwaltung und Orga-Finanzen.
    // day: Tag, für den der Ticketpreis gilt (Preisstufen, siehe TicketLine); ohne Angabe heute.
    public static List<PriceItem> BuildPriceItems(Registration reg, Event ev, IEnumerable<Guid>? selfServiceAddonIds = null, DateOnly? day = null)
    {
        var items = new List<PriceItem>();
        var category = ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId);
        if (TicketLine(reg, ev, category, day ?? PriceStages.Today()) is { } ticket)
            items.Add(ticket);

        if (!string.IsNullOrEmpty(reg.AdditionalBookingIdsJson))
        {
            try
            {
                var ids = JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson) ?? [];
                foreach (var b in ev.AdditionalBookings.Where(b => ids.Contains(b.Id) && b.Price > 0))
                    items.Add(new PriceItem(L.Content(b.Name), b.Price!.Value));
            }
            catch { }
        }

        if (selfServiceAddonIds != null)
        {
            foreach (var b in ev.AdditionalBookings.Where(b => selfServiceAddonIds.Contains(b.Id) && b.Price > 0))
                items.Add(new PriceItem(L.Content(b.Name), b.Price!.Value));
        }

        AppendAddonCancellationFee(items, reg);
        AppendDiscount(items, reg);
        AppendLateFee(items, reg);
        return items;
    }

    // Ticketzeile: normaler Preis der Ticketart, bei Preisstufen der festgeschriebene bzw. am Tag gültige Stufenpreis mit
    // Hinweis in der Bezeichnung ("Spieler (Frühbucher, bei Zahlung bis 01.03.2027)"). Kostenlos = keine Zeile.
    public static PriceItem? TicketLine(Registration reg, Event ev, EventParticipantCategory? category, DateOnly day)
    {
        if (category == null) return null;
        var sp = PriceStages.TicketPrice(reg, ev, category, day);
        if (sp.Price is not > 0) return null;
        // Namen der Ticketart und der Stufe sind selbst gepflegt: in der Sprache der Ausgabe, wenn es eine Übersetzung gibt
        var categoryName = L.Content(category.Name);
        var name = sp.Locked ? L.T("pricing.item.ticketWithNote", ("category", categoryName), ("note", sp.LockedLabel != null ? L.Content(sp.LockedLabel) : L.T("pricing.item.priceLocked")))
            : sp.Stage is { } stage
                ? string.IsNullOrWhiteSpace(stage.Label)
                    ? L.T("pricing.item.ticketUntil", ("category", categoryName), ("date", L.Date(stage.EndsOn)))
                    : L.T("pricing.item.ticketStageUntil", ("category", categoryName), ("stage", L.Content(stage.Label.Trim())), ("date", L.Date(stage.EndsOn)))
                : categoryName;
        return new PriceItem(name, sp.Price.Value);
    }

    public static string AddonCancellationItemName => L.T("pricing.item.addonCancellationFee");

    // Vor dem Rabatt: Bleibt bei einem Storno ab "nur Übertragung" der volle Preis fällig, ändert sich der Endpreis nicht.
    public static void AppendAddonCancellationFee(List<PriceItem> items, Registration reg)
    {
        if (reg.AddonCancellationFee is > 0) items.Add(new PriceItem(AddonCancellationItemName, reg.AddonCancellationFee.Value));
    }

    public static string DiscountItemName(string? label) =>
        string.IsNullOrWhiteSpace(label) ? L.T("pricing.item.discount") : L.T("pricing.item.discountWithLabel", ("label", DiscountLabel(label)));

    // Bezeichnung(en) der Rabatte in der Sprache der Ausgabe. Mehrere stehen mit Komma verbunden an der Anmeldung
    // (SyncDiscountTotal): erst das Ganze suchen, dann jede einzeln.
    public static string DiscountLabel(string label)
    {
        var whole = L.Content(label);
        return whole != label || !label.Contains(", ") ? whole : string.Join(", ", label.Split(", ").Select(L.Content));
    }

    // Rabatt in Euro, gedeckelt auf die Summe der übrigen Zeilen (Endpreis nie unter 0 €).
    public static decimal EffectiveDiscount(Registration reg, decimal subtotal) =>
        reg.DiscountAmount is > 0 && subtotal > 0 ? Math.Min(reg.DiscountAmount.Value, subtotal) : 0m;

    public static void AppendDiscount(List<PriceItem> items, Registration reg)
    {
        var discount = EffectiveDiscount(reg, items.Sum(i => i.Price));
        if (discount > 0) items.Add(new PriceItem(DiscountItemName(reg.DiscountLabel), -discount));
    }

    // Nach dem Rabatt: der Zuschlag wird nicht rabattiert.
    public static void AppendLateFee(List<PriceItem> items, Registration reg)
    {
        if (reg.LateFeeAmount is > 0) items.Add(new PriceItem(L.T("pricing.item.lateFee"), reg.LateFeeAmount.Value));
    }

    // Rabatte einer Anmeldung (RegistrationDiscount) als Summe in die Anmeldung schreiben: Beträge addiert, Bezeichnungen
    // mit Komma verbunden ("Rabatt: Vereinsmitglied, Helfer"). Gedeckelt wird erst beim Rechnen (EffectiveDiscount).
    public static void SyncDiscountTotal(Registration reg, IEnumerable<RegistrationDiscount> discounts)
    {
        var list = discounts.Where(d => d.Amount > 0).ToList();
        reg.DiscountAmount = list.Count == 0 ? null : list.Sum(d => d.Amount);
        var labels = list.Select(d => d.Label.Trim()).Where(l => l.Length > 0).Distinct().ToList();
        reg.DiscountLabel = labels.Count == 0 ? null : string.Join(", ", labels);
    }
}
