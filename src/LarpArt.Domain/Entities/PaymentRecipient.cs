namespace LarpArt.Domain.Entities;

// Kontodaten eines Zahlungsempfängers — mehrere pro Instanz möglich (z.B. verschiedene Vereine/
// Orga-Konten). Inhaltliche Vorlage (Betreff/Text/Frist/Fußzeile) bleibt bewusst getrennt und
// global in SiteSettings.PaymentRequestTemplateJson, siehe PaymentRequestTextTemplate.
public class PaymentRecipient
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Kontoinhaber { get; set; } = "";
    public string Iban { get; set; } = "";
    public string? Bic { get; set; }
    public string? Bank { get; set; }
    public int SortOrder { get; set; }
}
