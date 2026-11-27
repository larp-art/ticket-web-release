using System.Web;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// Ticketübertragung an eine Ersatzperson (Stufe "nur Übertragung" der Storno-Staffel): Die bisherige Person fragt auf
// "Meine Buchung" an (TicketPortalController), die Ersatzperson füllt das Anmeldeformular im Übernahme-Modus aus
// (RegistrationsController.Register mit TransferToken). Das neue Ticket übernimmt Zahlung und Zusatzbuchungen, Rabatte
// nicht. Mit TransferNeedsApproval startet es "Offen" und übernimmt erst beim Bestätigen durch die Orga.
public static class TicketTransfers
{
    public static string LinkFor(string siteUrl, string slug, string token) => $"{siteUrl}/events/{slug}/uebernahme#{token}";

    // Name der Anfrage als Vor- und Nachname fürs Formular (letztes Wort = Nachname)
    public static (string First, string Last) SplitName(string? name)
    {
        var parts = (name ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => ("", ""),
            1 => (parts[0], ""),
            _ => (string.Join(' ', parts[..^1]), parts[^1]),
        };
    }

    // Zusatzbuchungen des alten Tickets gehen mit (bei der Anmeldung gewählte und nachgebuchte samt Warteliste)
    public static async Task MoveAddonsAsync(AppDbContext db, Registration from, Registration to, CancellationToken ct)
    {
        to.AdditionalBookingIdsJson = from.AdditionalBookingIdsJson;
        // Fällige Gebühr stornierter Zusatzbuchungen geht mit, wie die Zahlung (TakeOverPayment)
        to.AddonCancellationFee = from.AddonCancellationFee;
        // Festgeschriebener Stufenpreis geht mit, solange die Ticketart gleich bleibt (er gilt für diese Ticketart)
        if (from.ParticipantCategoryId == to.ParticipantCategoryId)
            (to.StagePriceLocked, to.StageLockedOn, to.StageLockedId, to.StageLockedLabel) =
                (from.StagePriceLocked, from.StageLockedOn, from.StageLockedId, from.StageLockedLabel);
        foreach (var addon in await db.RegistrationAddons.Where(a => a.RegistrationId == from.Id).ToListAsync(ct))
            addon.RegistrationId = to.Id;
    }

    // Zahlungsstand des alten Tickets auf das neue; Status nach dem, was bei dessen Preis (ohne die Rabatte des alten) offen ist.
    // Unbestätigt (offen, Warteliste) bleibt unbestätigt. Die Zahlungsfrist übernimmt das neue Ticket nicht: Sie beginnt mit
    // der Übernahme (UpdateStatus → StartPaymentPeriod), als hätte sich die Ersatzperson an diesem Tag angemeldet.
    public static void TakeOverPayment(Registration from, Registration to, decimal newTotal)
    {
        to.PaidAmount = from.PaidAmount;
        to.PaidSurcharge = from.PaidSurcharge;
        to.PaidDeposit = from.PaidDeposit;
        if (from.Status is "Pending" or "Waitlisted")
        {
            to.UpdateStatus(from.Status);
            return;
        }
        var paid = to.PaidTowardsPrice ?? 0;
        to.UpdateStatus(newTotal <= 0 || paid >= newTotal ? "Paid" : paid > 0 ? "PartialPayment" : "Confirmed");
    }

    // Altes Ticket abschließen: "Übertragen" an die Ersatzperson, Verweise in beide Richtungen. Die Zahlung steht jetzt am
    // neuen Ticket (TakeOverPayment), am alten wird sie genullt, damit nichts doppelt zählt (Ticket-Detail, Export,
    // Quittung); der übernommene Betrag bleibt in der Übertragungsnotiz nachvollziehbar.
    public static void Complete(Registration from, Registration to)
    {
        var moved = from.PaidAmount is > 0 ? from.PaidAmount.Value : 0m;
        var note = $"{to.FirstName} {to.LastName} <{to.Email}>".Trim()
            + (moved > 0 ? $" · Zahlung {moved.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} € übernommen" : "");
        from.UpdateStatus("Transferred", note);
        from.PaidAmount = null;
        from.PaidSurcharge = null;
        from.PaidDeposit = null;
        from.ClearTransferRequest();
        from.TransferredToId = to.Id;
        to.TransferredFromId = from.Id;
    }

    // Absenderadresse der Instanz als Orga-Adresse (eine eigene gibt es nicht)
    public static string? OrgaAddress(SiteSettings? settings, IConfiguration config) =>
        settings?.EmailFrom?.Trim() is { Length: > 0 } from ? from : config["Email:From"];

    public static string E(string? value) => HttpUtility.HtmlEncode(value ?? "");

    public static async Task QueueOrgaMailAsync(IEmailOutboxService outbox, SiteSettings? settings, IConfiguration config,
        string subject, string html, string label, Guid registrationId, CancellationToken ct)
    {
        if (OrgaAddress(settings, config) is not { } orga || string.IsNullOrWhiteSpace(orga)) return;
        await outbox.QueueAsync(to: orga, subject: subject, htmlBody: html, label: label,
            registrationId: registrationId, emailType: "TransferNotice", sendImmediately: true, ct: ct);
    }

    // Neuen Link erzeugen (der vorige wird ungültig) und an die Ersatzperson schicken: direkt verschickt, im Postausgang
    // ohne Link (wie bei der DSGVO-Auskunft). TransferRequestedAt = Zeitpunkt der letzten Zustellung.
    public static async Task SendLinkAsync(AppDbContext db, IEmailService emailService, IConfiguration config,
        Registration reg, Event ev, SiteSettings? settings, CancellationToken ct)
    {
        var token = PersonalDataExport.NewToken();
        reg.TransferTokenHash = PersonalDataExport.HashToken(token);
        reg.TransferRequestedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var link = LinkFor(siteUrl, ev.Slug, token);
        var html = $"<p>Hallo {E(reg.TransferRequestName)},</p>"
            + $"<p>{E(reg.FirstName)} {E(reg.LastName)} möchte dir das Ticket für <strong>{E(ev.Title)}</strong> übertragen.</p>"
            + "<p>Um es zu übernehmen, fülle bitte das Anmeldeformular mit deinen Angaben aus:</p>"
            + $"<p><a href=\"{link}\">Ticket übernehmen</a></p>"
            + "<p>Solange du nicht absendest, bleibt das Ticket bei der bisherigen Person. Wenn du das Ticket nicht übernehmen "
            + "möchtest, musst du nichts tun.</p>";
        var subject = $"Ticket für {ev.Title} übernehmen";
        await emailService.SendAsync(reg.TransferRequestEmail!, subject, html, ct);
        db.EmailOutbox.Add(new EmailOutbox
        {
            Id = Guid.NewGuid(), To = reg.TransferRequestEmail!, Subject = subject,
            HtmlBody = html.Replace(link, "(Link nur in der verschickten Mail)"),
            Label = $"Ticketübertragung angefragt — {reg.FirstName} {reg.LastName} an {reg.TransferRequestName}",
            RegistrationId = reg.Id, EmailType = "TransferLink", Status = "Sent", CreatedAt = DateTime.UtcNow, SentAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }

    // Übertragung noch möglich? Altes Ticket aktiv und die Staffel erlaubt sie
    public static bool StillPossible(Registration from, Event ev, SiteSettings? settings, DateTime nowUtc) =>
        !from.IsDeleted && from.Status is not ("Cancelled" or "Transferred")
        && CancellationSchedules.Compute(CancellationPolicy.For(settings, ev), ev, from).AllowsTransfer(nowUtc);
}
