namespace LarpArt.Domain.Entities;

// Zähler für den Nummernkreis der Rechnungen (siehe InvoiceService.EnsureInvoiceNumberAsync). Je Jahr eine Zeile, wenn die
// Rechnungsnummer das Jahr enthält (RE-2026-0001), sonst eine Zeile mit Year = 0 (RE-0001, fortlaufend über alle Jahre).
// Hochgezählt wird nur zusammen mit dem Speichern der Nummer an der Anmeldung, daher entstehen keine Lücken.
public class InvoiceNumberCounter
{
    public int Year { get; set; }
    public int LastNumber { get; set; }
}
