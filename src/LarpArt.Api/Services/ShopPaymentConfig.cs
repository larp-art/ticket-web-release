using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Zahlungsdaten für Addons mit eigenem Bestellprozess (z. B. Shop): Addons dürfen keine Kern-internen Typen referenzieren und
/// lesen Shop:Kontoinhaber/Iban/Bic/Bank bei jeder Bestellung aus IConfiguration. Übernommen wird nur der Standard-
/// Zahlungsempfänger (SiteSettings.DefaultPaymentRecipientId), keine Empfänger je Veranstaltung oder Ticketart, die gibt es nur
/// bei Tickets. <see cref="ApplyAsync"/> läuft beim Start (Program.cs) und nach jeder Änderung (PaymentRecipientsController).
/// <para>Singleton, beim Start vor dem ersten <see cref="ApplyAsync"/> erzeugt: merkt sich die Ausgangswerte aus
/// Umgebung/Konfiguration. Sie gelten wieder, sobald es keinen Standard-Empfänger mit IBAN (mehr) gibt.</para>
/// </summary>
public sealed class ShopPaymentConfig(IConfiguration config)
{
    private sealed record Account(string? Kontoinhaber, string? Iban, string? Bic, string? Bank);

    private readonly Account _initial = new(config["Shop:Kontoinhaber"], config["Shop:Iban"], config["Shop:Bic"], config["Shop:Bank"]);
    // Lesen und Schreiben als Einheit: Nach zwei gleichzeitigen Änderungen gilt der zuletzt gespeicherte Stand
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Immer ein vollständiges Konto: Fehlen dem Empfänger BIC oder Bank, bleiben sie leer, statt von einem anderen Konto
    /// stehen zu bleiben. Das Ergebnis hängt nie davon ab, was vorher galt, Ändern und Neustart ergeben dasselbe.</summary>
    public async Task ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var defaultId = await db.SiteSettings.Select(s => s.DefaultPaymentRecipientId).FirstOrDefaultAsync(ct);
            var account = await db.PaymentRecipients.Where(r => r.Id == defaultId && r.Iban != "")
                .Select(r => new Account(r.Kontoinhaber, r.Iban, r.Bic ?? "", r.Bank ?? ""))
                .FirstOrDefaultAsync(ct) ?? _initial;

            config["Shop:Kontoinhaber"] = account.Kontoinhaber;
            config["Shop:Iban"] = account.Iban;
            config["Shop:Bic"] = account.Bic;
            config["Shop:Bank"] = account.Bank;
        }
        finally
        {
            _lock.Release();
        }
    }
}
