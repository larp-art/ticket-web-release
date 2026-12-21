using System.Web;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using LarpArt.Localization;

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
        // Die Notiz wird gespeichert und von der Orga gelesen: Standardsprache der Instanz, nicht die der Ersatzperson
        string note;
        using (L.Use(Languages.Default))
            note = $"{to.FirstName} {to.LastName} <{to.Email}>".Trim()
                + (moved > 0 ? " · " + L.T("transfer.note.paymentMoved", ("amount", L.Number(moved, "N2"))) : "");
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
    // ohne Link (wie bei der DSGVO-Auskunft). TransferRequestedAt = Zeitpunkt der letzten Zustellung. Eine laufende
    // Transaktion (tx) wird vor dem Versand abgeschlossen, damit die Anmeldung währenddessen nicht gesperrt bleibt.
    // Geht die Mail nicht raus, gilt wieder der vorige Stand samt früherem Link, auch wenn der Aufrufer Name und Adresse der
    // Ersatzperson schon geändert (aber noch nicht gespeichert) hat. Rückgabe: der Fehler, null = verschickt.
    // Sprache der Mail: Von der Ersatzperson ist nur die Adresse bekannt. Fragt die bisherige Person selbst an (Meine Buchung),
    // gilt die Sprache ihrer Anfrage; schickt die Orga den Link erneut (inRegistrationLanguage), die Sprache ihrer Anmeldung.
    public static async Task<EmailSendException?> SendLinkAsync(AppDbContext db, IEmailService emailService, IConfiguration config,
        Registration reg, Event ev, SiteSettings? settings, CancellationToken ct, IDbContextTransaction? tx = null,
        bool inRegistrationLanguage = false)
    {
        var tracked = db.Entry(reg);
        var before = new[]
        {
            nameof(Registration.TransferRequestName), nameof(Registration.TransferRequestEmail),
            nameof(Registration.TransferTokenHash), nameof(Registration.TransferRequestedAt),
        }.Select(name => (Name: name, Value: tracked.Property(name).OriginalValue)).ToList();

        var token = PersonalDataExport.NewToken();
        reg.TransferTokenHash = PersonalDataExport.HashToken(token);
        reg.TransferRequestedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);

        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]);
        var link = LinkFor(siteUrl, ev.Slug, token);
        // Bezeichnung und Ersatztext im Postausgang liest die Orga: Sprache der Anfrage
        var label = L.T("transfer.mail.label", ("from", $"{reg.FirstName} {reg.LastName}"), ("to", reg.TransferRequestName));
        var linkHidden = L.T("portal.mail.linkOnlyInSentMail");
        string html, subject;
        using (inRegistrationLanguage ? L.Use(reg.Language) : null)
        {
            var title = EventText.Title(ev);
            html = $"<p>{L.T("transfer.mail.greeting", ("name", E(reg.TransferRequestName)))}</p>"
                + $"<p>{L.T("transfer.mail.intro", ("firstName", E(reg.FirstName)), ("lastName", E(reg.LastName)), ("event", E(title)))}</p>"
                + $"<p>{L.T("transfer.mail.instructions")}</p>"
                + $"<p><a href=\"{E(link)}\">{L.T("transfer.mail.linkText")}</a></p>"
                + $"<p>{L.T("transfer.mail.untilSubmitted")}</p>";
            subject = L.T("transfer.mail.subject", ("event", title));
        }
        var log = new EmailOutbox
        {
            Id = Guid.NewGuid(), To = reg.TransferRequestEmail!, Subject = subject,
            HtmlBody = html.Replace(link, linkHidden),
            Label = label,
            RegistrationId = reg.Id, EmailType = "TransferLink", CreatedAt = DateTime.UtcNow,
        };
        var failure = await EmailOutboxDelivery.SendOnceAsync(emailService, log, html);
        IDbContextTransaction? undo = null;
        db.EmailOutbox.Add(log);
        if (failure != null && await StillOursAsync())
            foreach (var (name, value) in before) tracked.Property(name).CurrentValue = value;
        await db.SaveChangesAsync(CancellationToken.None);
        if (undo != null) await undo.CommitAsync(CancellationToken.None);
        return failure;

        // Während des Versands ist die Anmeldung nicht gesperrt: Wurde die Anfrage inzwischen zurückgenommen, eingelöst oder
        // durch eine neue ersetzt, gilt das, und der vorige Stand käme zu Unrecht zurück. Gesperrt bis zum Speichern.
        async Task<bool> StillOursAsync()
        {
            if (db.Database.IsRelational())
            {
                undo = await db.Database.BeginTransactionAsync(CancellationToken.None);
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Registrations\" WHERE \"Id\" = {reg.Id} FOR UPDATE", CancellationToken.None);
            }
            var current = await db.Registrations.AsNoTracking().Where(r => r.Id == reg.Id)
                .Select(r => r.TransferTokenHash).FirstOrDefaultAsync(CancellationToken.None);
            return current == reg.TransferTokenHash;
        }
    }

    // Übertragung noch möglich? Altes Ticket aktiv und die Staffel erlaubt sie
    public static bool StillPossible(Registration from, Event ev, SiteSettings? settings, DateTime nowUtc) =>
        !from.IsDeleted && from.Status is not ("Cancelled" or "Transferred")
        && CancellationSchedules.Compute(CancellationPolicy.For(settings, ev), ev, from).AllowsTransfer(nowUtc);
}
