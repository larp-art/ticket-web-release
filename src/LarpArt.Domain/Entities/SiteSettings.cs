namespace LarpArt.Domain.Entities;

public class SiteSettings
{
    public const int DefaultMaxApplicationImages = 3;

    /// <summary>Wie viele Bilder eine Charakter-Bewerbung haben darf (0 = keine). Schon angehängte bleiben, wenn es weniger werden.</summary>
    public int MaxApplicationImages { get; set; } = DefaultMaxApplicationImages;

    // Data-Protection-"Purpose" fürs SMTP-Passwort — an EINER Stelle definiert, damit
    // Verschlüsseln (SettingsController) und Entschlüsseln (SmtpEmailService) garantiert
    // denselben Wert nutzen (unterschiedliche Purposes würden das Entschlüsseln stillschweigend
    // fehlschlagen lassen).
    public const string EmailPasswordProtectorPurpose = "LarpArt.Email.Password.v1";
    // Ebenso für den Stripe-Zugang (StripeSettingsController verschlüsselt, StripeConfig entschlüsselt)
    public const string StripeSecretKeyProtectorPurpose = "LarpArt.Stripe.SecretKey.v1";
    public const string StripeWebhookSecretProtectorPurpose = "LarpArt.Stripe.WebhookSecret.v1";
    // Ebenso für die Schlüssel des Bildspeichers (StorageSettingsController verschlüsselt, ObjectStorageConfig entschlüsselt)
    public const string StorageAccessKeyProtectorPurpose = "LarpArt.Storage.AccessKey.v1";
    public const string StorageSecretKeyProtectorPurpose = "LarpArt.Storage.SecretKey.v1";

    // Vorbelegung von SiteUrl — gilt als "nicht gesetzt", ebenso wie ein leerer Wert.
    public const string DefaultSiteUrl = "http://localhost:8090";

    // Basis-URL für Links in E-Mails etc.: im Admin-UI gesetzte Website-URL, sonst SITE_URL aus
    // der Server-Konfiguration (Email:SiteUrl), sonst die Vorbelegung. Früher gewann die
    // Vorbelegung immer gegen SITE_URL, da SiteUrl nie null ist — frische Instanzen
    // verschickten dadurch localhost-Links, bis jemand das Feld von Hand setzte.
    public static string ResolveSiteUrl(SiteSettings? settings, string? configuredSiteUrl)
    {
        var fromSettings = settings?.SiteUrl?.Trim();
        var url = !string.IsNullOrEmpty(fromSettings) && fromSettings != DefaultSiteUrl
            ? fromSettings
            : !string.IsNullOrWhiteSpace(configuredSiteUrl) ? configuredSiteUrl.Trim() : DefaultSiteUrl;
        // "sektor-ludens.de" ohne Schema ergäbe in Mails keinen klickbaren Link
        if (!url.Contains("://")) url = "https://" + url;
        return url.TrimEnd('/');
    }

    public Guid Id { get; set; }
    public string SiteUrl { get; set; } = DefaultSiteUrl;
    public string? SocialLinksJson { get; set; }
    // JSON-Liste der Infobanner (Einstellungen → Infobanner), geprüft und gelesen von LarpArt.Api.Services.InfoBanners.
    // Null = keine Banner.
    public string? InfoBannersJson { get; set; }
    public string? GoogleAnalyticsId { get; set; }
    // JSON array of character type strings that do NOT require an application
    public string? ApplicationExemptTypesJson { get; set; }
    // JSON dict of email rules: key → { enabled, sendImmediately }
    public string? EmailConfigJson { get; set; }
    // JSON: PaymentRequestTemplate fields (Inhalt/Text — Kontodaten liegen separat in
    // PaymentRecipient, siehe DefaultPaymentRecipientId)
    public string? PaymentRequestTemplateJson { get; set; }
    // Zahlungsempfänger, der verwendet wird, solange keine Kategorie einen eigenen wählt
    // (siehe EventParticipantCategory.PaymentRecipientId).
    public Guid? DefaultPaymentRecipientId { get; set; }
    // Storno-Staffel für alle Veranstaltungen (Zahlungsdaten-Formular), JSON siehe LarpArt.Application.CancellationPolicy.
    // Null = keine Staffel: Selbst-Storno jederzeit, ohne Gebühr (Verhalten vor der Staffel). Event.CancellationPolicyJson
    // überschreibt sie für eine Veranstaltung.
    public string? CancellationPolicyJson { get; set; }
    // Öffentliche Veranstaltungsliste: vergangene Veranstaltungen im eingeklappten Bereich "Vergangene" zeigen
    // (Konfiguration → Events). Aus = GET /api/events liefert nur kommende und laufende.
    public bool ShowPastEvents { get; set; } = true;
    // Vorlage für neue Veranstaltungen (Konfiguration → Events): welche abschaltbaren Bereiche an sind, JSON-Objekt wie
    // Event.ModuleConfigJson plus "lateFees" (siehe EventModules). null = alle an außer Zielkonto je Ticketart und Spätzahlerzuschlag.
    public string? EventModuleDefaultsJson { get; set; }
    // JSON: Rechnungen und Quittungen (Rechnungssteller, Steuerhinweis, Nummernkreis, Schalter), siehe InvoiceSettings.
    // null = nie gespeichert, Rechnungen und Quittungen sind dann aus.
    public string? InvoiceSettingsJson { get; set; }
    // Sprache, wenn nichts gewählt ist (Besucher ohne Auswahl, Hintergrunddienste). Siehe LarpArt.Localization.Languages.
    public string DefaultLanguage { get; set; } = LarpArt.Localization.Languages.German;
    // JSON: { "extra": [{ "code": "pl", "name": "Polski" }], "disabled": ["en"] } – eigene und abgeschaltete Sprachen (siehe TextStore).
    public string? LanguagesJson { get; set; }
    // JSON: Kartendienste (Google Maps, OpenStreetMap, HERE WeGo, what3words) und eingebettete Karte, siehe MapSettings in
    // LarpArt.Api. null = nie gespeichert: Google Maps eingebettet und what3words-Link, wie vor dieser Einstellung.
    public string? MapSettingsJson { get; set; }

    // Fremde Seiten, die diese Instanz per <iframe> einbinden dürfen (Konfiguration → Webseite): https://-Ursprünge, durch
    // Leerzeichen getrennt, siehe EmbedOrigins. Der interne nginx holt sie über /api/embed/frame-ancestors und ergänzt damit
    // die CSP-Angabe frame-ancestors; EMBED_FRAME_ANCESTORS aus der .env gilt zusätzlich. null/leer = nicht einbettbar.
    public string? EmbedFrameAncestors { get; set; }
    public string? SiteName { get; set; }
    /// <summary>Standard-Location-Hub wurde einmal angelegt; danach nie wieder von selbst (auch wenn ein Admin ihn löscht).</summary>
    public bool DefaultLocationHubSeeded { get; set; }
    public string? NavbarLogoUrl { get; set; }
    public string? FooterLogoUrl { get; set; }
    public string? FaviconUrl { get; set; }
    // JSON-Objekt (key -> enabled) mit den Feature-Flags, die vom jeweiligen
    // FeatureFlagDefinition.DefaultEnabled abweichen (siehe FeatureFlagService).
    // Fehlt ein Key hier, gilt für ihn schlicht der codeseitige Default.
    public string? DisabledFeatureFlagsJson { get; set; }
    // JSON-Objekt ("<Addon-Key>:<Eintrag-Id>" -> sichtbar) mit den Andockpunkten der Addons (Menüeinträge, Dashboard-Kacheln),
    // die der Admin unter Einstellungen → Addons vom Vorgabewert des Addons abweichend geschaltet hat (siehe AddonDockController).
    // Einträge nicht (mehr) installierter Addons bleiben stehen, damit eine Neuinstallation die Wahl wieder findet.
    public string? AddonDockJson { get; set; }
    // JSON-Objekt mit Anordnung (Raster für breite Bildschirme und Handy) und Hintergrundfarben der Dashboard-Kacheln, vom Admin
    // festgelegt (siehe LarpArt.Api.Services.DashboardLayouts). Null = Vorgabe.
    public string? DashboardLayoutJson { get; set; }
    // Auto-Logoff im Admin-Bereich — 0 = deaktiviert. Inactivity greift ohne jede
    // Nutzerinteraktion, Absolute begrenzt die Sitzung unabhängig von Aktivität (das JWT
    // selbst läuft erst nach 7 Tagen ab, siehe AuthController.GenerateJwtAsync).
    public int AutoLogoffInactivityMinutes { get; set; } = 60;
    public int AutoLogoffAbsoluteMinutes { get; set; } = 480;
    public int AutoLogoffWarningSeconds { get; set; } = 60;
    // JSON-Liste der Rollen, deren Konten die Zwei-Faktor-Anmeldung einrichten müssen (Einstellungen → Benutzer). Wer eine
    // dieser Rollen hat und noch keinen zweiten Faktor, kann sich anmelden, aber bis zur Einrichtung nur sein Konto öffnen
    // (TwoFactorSetupEnforcementMiddleware). Leer/null = für niemanden Pflicht.
    public string? TwoFactorRequiredRolesJson { get; set; }

    // "off" | "medium" | "on" — siehe SettingsController.GetMaintenanceMode für die Bedeutung
    // der Stufen. "medium"/"on" sperren serverseitig zusätzlich Neuanmeldungen für alle außer
    // Admin/EventManager (RegistrationsController.Register), nicht nur die UI-Anzeige.
    public string MaintenanceMode { get; set; } = "off";

    // Serialisiertes DesignController.DesignSettings — Schriftarten, Farbschema, Schriftgrößen
    // fürs öffentliche Theme. Null/fehlende Felder bedeuten "eingebauten Code-Default
    // verwenden", siehe DesignController für die konkreten Defaults.
    public string? DesignSettingsJson { get; set; }

    // SMTP-Konfiguration, im Admin-UI unter Einstellungen -> Konfiguration -> Admin editierbar
    // (siehe SettingsController.GetEmail/UpdateEmail). Null/leer bedeutet "aus .env/secrets
    // übernehmen" (SmtpEmailService fällt dafür auf IConfiguration zurück) — so bricht eine
    // bestehende Installation ohne im UI gesetzte Werte nicht. EmailPasswordEncrypted ist per
    // ASP.NET Data Protection verschlüsselt, nie im Klartext in der DB (siehe SmtpEmailService).
    // Nicht zu verwechseln mit EmailConfigJson oben (das steuert WELCHE E-Mail-Typen versendet
    // werden, nicht die SMTP-Zugangsdaten selbst).
    public string? EmailHost { get; set; }
    public int? EmailPort { get; set; }
    public string? EmailUsername { get; set; }
    public string? EmailPasswordEncrypted { get; set; }
    public string? EmailFrom { get; set; }

    // Online-Zahlung über Stripe (Einstellungen → Online-Zahlung, StripeSettingsController). Geheimer Schlüssel und
    // Signaturgeheimnis des Webhooks sind wie das SMTP-Passwort per Data Protection verschlüsselt. Der wirksame Stand liegt
    // im Speicher (LarpArt.Api.Services.StripeConfig) und wirkt ohne Neustart.
    public bool StripeEnabled { get; set; }
    public string? StripeSecretKeyEncrypted { get; set; }
    public string? StripeWebhookSecretEncrypted { get; set; }

    // Bildspeicher der Galerien (Einstellungen → R2-Buckets, StorageSettingsController). Jeder Wert ist optional: null heißt,
    // es gilt der Wert aus der Server-Konfiguration (.env, Secret-Dateien), wie vor dieser Einstellung. Die beiden Schlüssel
    // sind wie das SMTP-Passwort per Data Protection verschlüsselt. Der wirksame Stand liegt im Speicher
    // (LarpArt.Api.Services.ObjectStorageConfig) und wirkt ohne Neustart.
    /// <summary>"cloudflare" (Cloudflare R2 über die Account-ID) oder "s3" (anderer Anbieter über eine S3-Adresse).</summary>
    public string? StorageProvider { get; set; }
    public string? StorageAccountId { get; set; }
    public string? StorageEndpoint { get; set; }
    public string? StorageRegion { get; set; }
    public string? StoragePublicBaseUrl { get; set; }
    public bool? StorageForcePathStyle { get; set; }
    public string? StorageAccessKeyEncrypted { get; set; }
    public string? StorageSecretKeyEncrypted { get; set; }

    // Rechtliches (Einstellungen → Rechtliches, LegalController): welche CMS-Seite Impressum, Datenschutzerklärung und
    // (optional) allgemeine Teilnahmebedingungen ist. null = nicht zugeordnet; dann gilt die veröffentlichte Seite mit dem
    // Slug "impressum" bzw. "datenschutz", falls es sie gibt. /impressum und /datenschutz leiten auf die zugeordnete Seite.
    public Guid? ImprintPageId { get; set; }
    public Guid? PrivacyPageId { get; set; }
    public Guid? TermsPageId { get; set; }
    // Einwilligung für Gesundheitsdaten am Feld „Wichtige Informationen“ der Anmeldung (Einstellungen → Rechtliches), siehe
    // HealthConsent in LarpArt.Api. Aus = Formular wie bisher.
    public bool HealthConsentEnabled { get; set; }
    // Meldestelle für Sicherheitslücken (E-Mail-Adresse oder https-Adresse), steht auf /rechtliches. null = keine.
    public string? SecurityContact { get; set; }

    // Letzte Bestätigung des Lizenzservers (signiertes Token, siehe LarpArt.PluginContracts.Licensing.LicenseGuard) — übersteht
    // einen Neustart, damit ein kurz nicht erreichbarer Lizenzserver beim Start nicht sofort "nicht lizenziert" bedeutet.
    public string? LicenseSnapshotJson { get; set; }

    // Lizenzschlüssel, im Admin-Bereich eingetragen (Einstellungen → Lizenz). Hat Vorrang vor secrets/Licensing__Key; null = die
    // Secret-Datei gilt. Klartext, weil Program.cs ihn vor app.Build() (ohne DataProtection) liest; das Token ist an die Domain
    // gebunden, ein kopierter Schlüssel nützt woanders nichts.
    public string? LicenseKey { get; set; }
}
