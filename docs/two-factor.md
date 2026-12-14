# Zwei-Faktor-Anmeldung

Seit 2026-11. Optional je Konto, für ausgewählte Rollen als Pflicht. Kein Addon, Teil des Kerns.

## Verfahren

| Methode | Speicherung | Anmerkung |
|---|---|---|
| `app` — Einmalcode (TOTP, RFC 6238) | Schlüssel per DataProtection verschlüsselt in `AspNetUserTokens` (`LarpArt2FA` / `AuthenticatorKey`) | Nur Standardwerte: 6 Ziffern, 30 s, SHA-1 — sonst zeigen manche Apps (Google Authenticator) falsche Codes. Ein Zeitschritt Abweichung erlaubt; ein benutzter Schritt gilt nicht noch einmal (`LastTotpStep`). |
| `email` — Code per Mail | nur im Speicher (Hash, an die Anmeldung gebunden) | 10 Minuten gültig, neu anfordern frühestens nach 30 s, höchstens dreimal je Anmeldung. |
| Wiederherstellungscodes | SHA-256-Hashes in `AspNetUserTokens` (`RecoveryCodes`) | 10 Stück, je einmal; unabhängig von den DataProtection-Schlüsseln. |
| Gemerkte Geräte | Tabelle `TrustedDevices`, nur SHA-256 des Tokens | 30 Tage, höchstens 20 je Konto. Das Token liegt im Browser (`localStorage.trusted_devices`, je Adresse) bzw. in der Check-In-App. |

Google-Login und SMS sind bewusst nicht dabei.

## Ablauf

1. `POST /api/auth/login` — Passwort richtig, 2FA an, kein gültiges `deviceToken`: Antwort
   `{ twoFactorRequired, challenge, method, email }` statt eines Tokens. Bei `email` geht der Code sofort raus.
2. `POST /api/auth/login/two-factor` `{ challenge, code, rememberDevice, deviceLabel? }` — `code` ist der 6-stellige Code
   oder ein Wiederherstellungscode. Antwort wie ein normaler Login, dazu `deviceToken` und ggf. `recoveryCodesLeft`.
   Fehler: `wrongCode` (400), `expired` (400, neu anmelden), `lockedOut` (401).
3. `POST /api/auth/login/two-factor/resend` `{ challenge }` — Mailcode erneut.

Die Anmeldung (`challenge`) liegt 10 Minuten im Speicher der API und gilt nur, solange sich der SecurityStamp nicht ändert.
Nach einem Neustart der API muss man sich neu anmelden. Fünf falsche Codes innerhalb von 15 Minuten sperren das Konto für
15 Minuten — eigener Zähler, weil ein richtiges Passwort den Identity-Zähler zurücksetzen würde.

Eigenes Konto: `GET/POST /api/auth/two-factor/…` (`TwoFactorController`) — `app/start`, `app/confirm`, `email/start`,
`email/confirm`, `recovery-codes`, `disable`, `DELETE devices[/{id}]`. Einschalten, Wechseln, neue Codes und Abschalten
verlangen das aktuelle Passwort; jede Änderung rotiert den SecurityStamp (andere Sitzungen fliegen raus) und schickt einen
Hinweis an die eigene Adresse.

## Pflicht für Rollen

Der Eintrag `@EventAccess` (`TwoFactorService.EventAccessKey`) ist keine Rolle. Er gilt für alle Konten, denen eine Veranstaltung
persönlich freigegeben ist. Eine neue persönliche Freigabe meldet Konten ohne zweiten Faktor dann überall ab, beim nächsten Login
müssen sie ihn einrichten.

`SiteSettings.TwoFactorRequiredRolesJson` (Einstellungen → User). Wer eine der Rollen hat und keinen zweiten Faktor, bekommt
beim Login ein Token mit der Claim `2fa_setup`. `TwoFactorSetupEnforcementMiddleware` lässt damit nur `/api/auth/me` (lesen),
`/api/auth/change-password` und `/api/auth/two-factor/…` zu; alles andere mit `[Authorize]` antwortet 403
`{ requiresTwoFactorSetup: true }`, das Frontend leitet auf `/mein-konto/zwei-faktor`. Abschalten ist dann nicht möglich,
Wechseln schon.

## Notfall

- **Nutzer hat Handy und Codes verloren:** Benutzerverwaltung → „2FA zurücksetzen“ (Admin).
- **Einziger Admin ausgesperrt:** Wiederherstellungscode verwenden. Geht das nicht, direkt in der Datenbank zurücksetzen
  (vorher sichern):

  ```sql
  update "AspNetUsers" set "TwoFactorEnabled" = false, "TwoFactorMethod" = null where "Email" = 'admin@example.org';
  delete from "AspNetUserTokens" where "LoginProvider" = 'LarpArt2FA'
    and "UserId" = (select "Id" from "AspNetUsers" where "Email" = 'admin@example.org');
  delete from "TrustedDevices" where "UserId" = (select "Id" from "AspNetUsers" where "Email" = 'admin@example.org');
  ```

- **DataProtection-Schlüssel verloren** (Volume `dataprotection_keys`): App-Schlüssel sind nicht mehr lesbar, die Codes aus
  der App passen nicht mehr. Wiederherstellungscodes funktionieren weiter; danach die App neu einrichten.
