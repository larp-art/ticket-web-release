namespace LarpArt.Application.Infomails;

public static class InfomailVariables
{
    // Spieler
    public const string Vorname            = "{{vorname}}";
    public const string Nachname           = "{{nachname}}";
    public const string Email              = "{{email}}";
    public const string Geburtsdatum       = "{{geburtsdatum}}";
    public const string Adresse            = "{{adresse}}";

    // Veranstaltung
    public const string Veranstaltung      = "{{veranstaltung}}";
    public const string VeranstaltungUntertitel = "{{veranstaltung_untertitel}}";
    public const string VeranstaltungStart = "{{veranstaltung_start}}";
    public const string VeranstaltungEnde  = "{{veranstaltung_ende}}";
    public const string VeranstaltungOrt   = "{{veranstaltung_ort}}";

    // Ticket & Status
    public const string Ticketnummer       = "{{ticketnummer}}";
    public const string Tickettyp          = "{{tickettyp}}";
    public const string Status             = "{{status}}";
    public const string Code               = "{{code}}";

    // Knöpfe und Links zum eigenen Ticket und zum Anpassen der Charakterdaten (nur wenn freigeschaltet), siehe InfomailRenderer
    public const string TicketButton       = "{{ticket_button}}";
    public const string TicketLink         = "{{ticket_link}}";
    public const string CharakterButton    = "{{charakter_button}}";
    public const string CharakterLink      = "{{charakter_link}}";

    // Charakter & Zuweisung
    public const string CharakterName      = "{{charakter_name}}";
    public const string CharakterTyp       = "{{charakter_typ}}";
    public const string CharakterGruppe    = "{{charakter_gruppe}}";
    public const string ZugeteilteGruppe   = "{{zugeteilte_gruppe}}";
    public const string ZugeteilterRaum    = "{{zugeteilter_raum}}";

    // Zahlung
    public const string Betrag             = "{{betrag}}";
    public const string Bezahlt            = "{{bezahlt}}";
    public const string Frist              = "{{frist}}";
    // PayPal-Link über den offenen Betrag (nur wenn die Veranstaltung PayPal anbietet), siehe InfomailRenderer
    public const string PayPalLink         = "{{paypal_link}}";

    public static string Resolve(string template,
        string vorname, string nachname, string email,
        string geburtsdatum, string adresse,
        string veranstaltung, string veranstaltungUntertitel,
        string veranstaltungStart, string veranstaltungEnde, string veranstaltungOrt,
        string ticketnummer, string tickettyp, string status, string code,
        string charakterName, string charakterTyp, string charakterGruppe,
        string zugeteilteGruppe, string zugeteilterRaum,
        string betrag, string bezahlt, string frist) => template
            .Replace(Vorname,                vorname)
            .Replace(Nachname,               nachname)
            .Replace(Email,                  email)
            .Replace(Geburtsdatum,           geburtsdatum)
            .Replace(Adresse,                adresse)
            .Replace(Veranstaltung,          veranstaltung)
            .Replace(VeranstaltungUntertitel, veranstaltungUntertitel)
            .Replace(VeranstaltungStart,     veranstaltungStart)
            .Replace(VeranstaltungEnde,      veranstaltungEnde)
            .Replace(VeranstaltungOrt,       veranstaltungOrt)
            .Replace(Ticketnummer,           ticketnummer)
            .Replace(Tickettyp,              tickettyp)
            .Replace(Status,                 status)
            .Replace(Code,                   code)
            .Replace(CharakterName,          charakterName)
            .Replace(CharakterTyp,           charakterTyp)
            .Replace(CharakterGruppe,        charakterGruppe)
            .Replace(ZugeteilteGruppe,       zugeteilteGruppe)
            .Replace(ZugeteilterRaum,        zugeteilterRaum)
            .Replace(Betrag,                 betrag)
            .Replace(Bezahlt,               bezahlt)
            .Replace(Frist,                  frist);
}
