using System.Text.Json;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Infrastructure.Services;

public class PaymentRecipientService(AppDbContext db) : IPaymentRecipientService
{
    public Task<PaymentRequestData?> BuildPaymentRequestDataAsync(Guid? categoryId = null, CancellationToken ct = default)
        => BuildAsync(null, categoryId, ct);

    public Task<PaymentRequestData?> BuildPaymentRequestDataForEventAsync(Guid eventId, Guid? categoryId, CancellationToken ct = default)
        => BuildAsync(eventId, categoryId, ct);

    async Task<PaymentRequestData?> BuildAsync(Guid? eventId, Guid? categoryId, CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(settings?.PaymentRequestTemplateJson))
            return null;

        PaymentRequestTextTemplate? tpl;
        try
        {
            tpl = JsonSerializer.Deserialize<PaymentRequestTextTemplate>(settings.PaymentRequestTemplateJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            return null;
        }
        if (tpl == null) return null;

        var recipientId = settings.DefaultPaymentRecipientId;
        var ev = eventId != null ? await db.Events.FirstOrDefaultAsync(e => e.Id == eventId, ct) : null;

        EventParticipantCategory? category = null;
        if (categoryId != null)
        {
            category = await db.EventParticipantCategories
                .FirstOrDefaultAsync(c => c.Id == categoryId, ct);
            if (category != null)
            {
                ev ??= await db.Events.FirstOrDefaultAsync(e => e.Id == category.EventId, ct);

                // Event-weiter Empfänger überschreibt den globalen Standard — für den einfachen
                // Fall "diese eine Veranstaltung läuft über ein anderes Konto", ohne dafür gleich
                // das granularere "pro Kategorie"-Feature aktivieren zu müssen. Ist der Bereich
                // "Zielkonten" der Veranstaltung aus, gilt immer der Standard-Empfänger.
                if (ev?.PaymentRecipientId != null && EventModules.On(ev, EventModules.PaymentRecipients))
                    recipientId = ev.PaymentRecipientId;

                // Kategorie-Empfänger gewinnt zuletzt, aber nur wenn das Event das explizit erlaubt.
                if (category.PaymentRecipientId != null && ev != null && EventModules.PerCategoryRecipientsOn(ev))
                    recipientId = category.PaymentRecipientId;
            }
        }

        // Zahlungsarten der Veranstaltung: ohne Veranstaltung (Testmail ohne Kategorie) wie bisher nur Überweisung.
        // Mit "pro Ticketart" kann eine Ticketart die Überweisung abschalten (nur PayPal) — nur wenn es tatsächlich
        // einen PayPal-Empfänger gibt, sonst bliebe keine Zahlungsart übrig.
        var payPal = ev != null ? await PayPalRecipients.ResolveAsync(db, ev, category, ct) : null;
        var bankTransfer = (ev?.AllowBankTransfer ?? true)
            && !(category?.NoBankTransfer == true && payPal != null && EventModules.PerCategoryRecipientsOn(ev!));

        var recipient = bankTransfer && recipientId != null
            ? await db.PaymentRecipients.FirstOrDefaultAsync(r => r.Id == recipientId, ct)
            : null;
        if (string.IsNullOrWhiteSpace(recipient?.Iban)) recipient = null;
        if (recipient == null && payPal == null) return null;

        // Kontoinhaber nur im SEPA-Zeichensatz (wird beim Speichern geprüft; ältere Einträge hier bereinigt)
        return new PaymentRequestData(
            tpl.Subject, tpl.IntroText, LarpArt.Application.Sepa.Clean(recipient?.Kontoinhaber), recipient?.Iban ?? "", recipient?.Bic ?? "",
            recipient?.Bank, tpl.Verwendungszweck, tpl.DeadlineDays, tpl.FooterText,
            PayPalMeName: payPal?.PayPalMeName, BankTransfer: recipient != null);
    }

}

// PayPal-Empfänger einer Veranstaltung: der der Ticketart (nur mit "perCategoryPaymentRecipients"), sonst der der
// Veranstaltung, sonst der erste der Liste. null = Veranstaltung bzw. Ticketart (NoPayPal) bietet kein PayPal an.
public static class PayPalRecipients
{
    public static async Task<PayPalRecipient?> ResolveAsync(AppDbContext db, Event ev, EventParticipantCategory? category, CancellationToken ct)
    {
        if (!ev.AllowPayPal) return null;
        var perCategory = category != null && EventModules.PerCategoryRecipientsOn(ev);
        // "kein PayPal" nur, solange die Veranstaltung Überweisung anbietet (sonst bliebe keine Zahlungsart übrig)
        if (perCategory && category!.NoPayPal && ev.AllowBankTransfer) return null;
        if (perCategory && category!.PayPalRecipientId is { } categoryRecipientId
            && await db.PayPalRecipients.FirstOrDefaultAsync(r => r.Id == categoryRecipientId, ct) is { } forCategory)
            return forCategory;
        if (ev.PayPalRecipientId is { } id && await db.PayPalRecipients.FirstOrDefaultAsync(r => r.Id == id, ct) is { } chosen)
            return chosen;
        return await db.PayPalRecipients.OrderBy(r => r.SortOrder).ThenBy(r => r.Name).FirstOrDefaultAsync(ct);
    }
}
