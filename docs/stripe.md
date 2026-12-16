# Online-Zahlung über Stripe

Teilnehmer bezahlen den offenen Betrag ihrer Buchung auf **„Meine Buchung“** online. Die Bezahlseite liegt bei Stripe
(Stripe Checkout, Weiterleitung); auf den eigenen Seiten läuft kein Skript von Stripe, und Kartendaten berühren diese
Installation nie. Bezahlte Beträge werden automatisch auf die Anmeldung gebucht, mit Statuswechsel und Status-Mail wie bei
einer von Hand eingetragenen Zahlung.

Stripe ist eine **zusätzliche** Zahlungsart: Überweisung bzw. PayPal bleiben wie eingestellt, die Zahlungsaufforderung per
Mail nennt weiter diese. Der Knopf „Jetzt online bezahlen“ steht nur auf „Meine Buchung“.

## Lizenz

Stripe gehört zum Kern, ist aber **standardmäßig aus** und wird je Instanz auf dem Lizenzserver eingeschaltet
(`StripeConfig.LicenseKey` = `Stripe`, im Instanz-Addon das Häkchen „Stripe“ unter Funktionen an der Lizenz). So lässt es sich
auf einzelnen Produktivsystemen einschalten und testen, bevor es alle bekommen:

- Die gültige Lizenz muss `Stripe` **ausdrücklich** nennen. Der Platzhalter `*` (Probephase, alle Addons) zählt nicht; der
  Lizenzserver gibt `Stripe` in der Probephase auch nie von selbst aus.
- **Ohne Lizenzschlüssel** ist Stripe aus. Ausnahme nur für lokales Entwickeln: Entwicklungsumgebung
  (`ASPNETCORE_ENVIRONMENT=Development`) ohne Schlüssel.
- Ist das Token abgelaufen (Lizenzserver länger nicht erreichbar), ist Stripe aus, bis die Lizenz wieder gilt.
- Solange die Lizenz Stripe nicht freischaltet, sind neue Zahlungen aus, auch wenn Stripe in den Einstellungen eingeschaltet
  ist; die Einstellungsseite zeigt dann einen Hinweis. Schon begonnene Zahlungen verbuchen Webhook und Rückkehr weiter. Addons
  bekommen dann keinen Schlüssel (`Stripe:SecretKey` leer); der Shop sperrt auch seinen eigenen Stripe-Zugang.
- Eine Änderung der Lizenz übernimmt `StripeLicenseWatcher` jede Minute aus dem Lizenzstand im Speicher, ohne Neustart.

## Einrichten

Alles unter **Einstellungen → Online-Zahlung (Stripe)** (nur Admin). Die Seite führt Schritt für Schritt durch.

1. Im Stripe-Dashboard unter *Entwickler → API-Schlüssel* den **geheimen Schlüssel** kopieren (`sk_live_…` für echte
   Zahlungen, `sk_test_…` für den Testmodus) und eintragen. Eingeschränkte Schlüssel (`rk_…`) gehen auch; sie brauchen
   Schreibrecht für *Checkout Sessions* und Leserecht für das Konto (Verbindungstest). Der veröffentlichbare Schlüssel
   (`pk_…`) wird nicht gebraucht und abgelehnt.
2. **Verbindung testen**: zeigt den Namen des Stripe-Kontos, ob der Schlüssel ein Test- oder Live-Schlüssel ist, und warnt,
   wenn das Konto noch keine Zahlungen annehmen kann.
3. Im Stripe-Dashboard unter *Entwickler → Webhooks* ein Ziel anlegen. Adresse: `<Website>/api/stripe/webhook` (die Seite
   zeigt sie fertig zum Kopieren; Grundlage ist die Webseite-URL aus den Einstellungen). Ereignisse:
   - `checkout.session.completed`
   - `checkout.session.async_payment_succeeded`
   - `checkout.session.async_payment_failed`
   - `checkout.session.expired`
4. Das **Signaturgeheimnis** des Webhooks (`whsec_…`) eintragen.
5. **Online-Zahlung einschalten** und speichern.
6. Je Veranstaltung im Event-Editor unter **Beiträge/Zahlungen** die Zahlungsart **Online-Zahlung (Stripe)** ankreuzen.

Welche Zahlungsarten die Bezahlseite anbietet (Karte, SEPA-Lastschrift, Klarna …), bestimmt allein das Stripe-Dashboard
(*Einstellungen → Zahlungsmethoden*). Die Währung ist immer Euro. Gezahlt wird immer der gesamte offene Betrag; Gebühren von
Stripe werden nicht aufgeschlagen. Test- und Live-Modus haben in Stripe eigene Schlüssel **und** eigene Webhooks mit eigenem
Signaturgeheimnis.

Beide Geheimnisse liegen verschlüsselt in der Datenbank (Data Protection, wie das SMTP-Passwort) und werden nie wieder
angezeigt: Die Seite zeigt nur, ob sie gesetzt sind, und vom Schlüssel Anfang und Ende (`sk_test_…abcd`). Ein leeres Feld
beim Speichern heißt „unverändert“. Änderungen gelten sofort, ohne Neustart.

### Wann erscheint der Knopf?

„Jetzt online bezahlen“ steht auf „Meine Buchung“, wenn alles davon zutrifft:

- Stripe ist eingeschaltet und ein geheimer Schlüssel ist hinterlegt,
- die Veranstaltung bietet die Online-Zahlung an,
- die Anmeldung ist **bestätigt** oder teilbezahlt (nicht „Eingegangen“, Warteliste, storniert, übertragen oder bezahlt),
- für sie wurde zur Zahlung aufgefordert (Bestätigung oder Zahlungsaufforderung von Hand). Eine Zahlungsaufforderung an eine
  noch nicht bestätigte Anmeldung reicht nicht: Online bezahlt werden kann erst nach der Bestätigung,
- der offene Betrag liegt zwischen 0,50 € und 999.999,99 € (Grenzen von Stripe).

Der Event-Editor weist darauf hin, wenn die Zahlungsart angekreuzt, Stripe aber nicht eingerichtet oder ausgeschaltet ist.

## Ablauf einer Zahlung

1. Klick auf „Jetzt online bezahlen“: `POST /api/ticket-portal/my-booking/stripe-checkout` mit E-Mail und Zugangscode der
   Buchung. Der Server berechnet den offenen Betrag selbst (nie aus der Anfrage), legt bei Stripe eine Checkout-Session an
   und gibt deren Adresse zurück; die Seite leitet dorthin weiter.
2. Nach der Zahlung schickt Stripe die Person zurück auf `/meine-buchung?stripe=success&session_id=…` (Abbruch:
   `?stripe=cancel`). Die Seite ruft `POST /api/ticket-portal/my-booking/stripe-confirm` auf. Der Server liest die Session
   bei Stripe, prüft, dass sie zu genau dieser Buchung gehört, und bucht, wenn sie bezahlt ist.
3. Unabhängig davon meldet Stripe die Zahlung über den Webhook (`POST /api/stripe/webhook`). Der Server prüft die Signatur
   und bucht ebenfalls.

Schritt 2 und 3 dürfen in beliebiger Reihenfolge, gleichzeitig und mehrfach passieren: Gebucht wird **je Session genau
einmal**. Die Vorgangskennung der Buchung (`PaymentOperations.Id`) ist fest aus der Session-Id abgeleitet; die Datenbank
lässt sie nur einmal zu. Am Vorgang steht als Notiz die Stripe-Zahlung (`Stripe pi_…`), damit sie sich im Stripe-Dashboard
wiederfinden lässt (Spalte `PaymentOperations.Note`, auch in der DSGVO-Auskunft).

Der **Webhook ist dringend empfohlen**: Ohne ihn wird nur gebucht, wenn die Person nach dem Bezahlen zurückkehrt, und
Zahlungsarten, bei denen das Geld erst später eingeht (z. B. SEPA-Lastschrift), werden gar nicht gebucht. Bei solchen
Zahlungsarten zeigt „Meine Buchung“ nach der Rückkehr „Zahlung läuft noch“; gebucht wird beim Ereignis
`checkout.session.async_payment_succeeded`.

Weitere Einzelheiten:

- **Zahlungstag** ist der Tag, an dem die Bezahlseite geöffnet wurde (Ortszeit Berlin). Für Preisstufen zählt also der Preis
  dieses Tages, auch wenn eine Lastschrift erst Tage später als eingegangen gemeldet wird.
- Ein zweiter Klick auf den Knopf (auch in einem zweiten Fenster) öffnet dieselbe Bezahlseite statt einer zweiten: Die
  Anfrage an Stripe trägt einen `Idempotency-Key` aus ihren Angaben, und das Ende der Session ist auf halbe Stunden gerundet
  (sie läuft nach 60 bis 90 Minuten ab).
- Wird Stripe ausgeschaltet, verschwindet der Knopf. Schon begonnene Zahlungen werden trotzdem noch gebucht (Webhook und
  Rückkehr arbeiten weiter, solange Schlüssel bzw. Webhook-Geheimnis hinterlegt sind).
- Wird eine Buchung storniert, während die Bezahlseite offen ist, und danach bezahlt, wird der Betrag trotzdem gutgeschrieben
  (das Geld ist da), der Status bleibt „Storniert“. Die Erstattung ist dann Sache der Orga.
- **Erstattungen** macht die Orga im Stripe-Dashboard und trägt sie am Ticket von Hand nach. Das System erstattet nichts selbst.
- Eine Testzahlung (Ereignis aus dem Testmodus) wird nicht gebucht, solange ein Live-Schlüssel hinterlegt ist.

## Rückkehr ohne Zugangscode in der Adresse

Die Rückkehradresse geht an Stripe. Sie enthält deshalb **weder E-Mail noch Zugangscode**, nur `stripe=success` und die
Session-Id. Damit die Buchung nach der Zahlung trotzdem wieder offen ist, merkt sich der Browser-Tab E-Mail und Code für die
Dauer der Zahlung im `sessionStorage` (höchstens zwei Stunden, wird nach der Rückkehr gelöscht). Fehlt der Eintrag (anderer
Tab, anderes Gerät, privater Modus), fragt die Seite E-Mail und Code noch einmal ab und bestätigt die Zahlung danach.

An Stripe gehen: Betrag, eine Bezeichnung (Veranstaltung, Ticketnummer, Name), die E-Mail-Adresse der Buchung (vorausgefüllt
auf der Bezahlseite, für die Quittung von Stripe), die interne Kennung der Anmeldung und der Slug der Veranstaltung als
Metadaten. Stripe ist damit Auftragsverarbeiter bzw. eigener Verantwortlicher für die Zahlung; das gehört in die
Datenschutzerklärung der Instanz.

## Sicherheit

- Geheimnisse erscheinen nie in Antworten, Fehlermeldungen oder im Protokoll. Meldungen von Stripe werden vor der Weitergabe
  vom Schlüssel bereinigt; an Teilnehmer gehen nur allgemeine Meldungen.
- Beträge berechnet immer der Server. Beim Buchen zählt der Betrag der Session (`amount_total`), die Währung muss Euro sein.
- Der Webhook nimmt nur an, was mit dem hinterlegten Signaturgeheimnis signiert ist (`Stripe-Signature`, HMAC-SHA256 über
  `Zeitstempel.Inhalt`, Vergleich in konstanter Zeit, Zeitstempel höchstens fünf Minuten alt). Ohne Geheimnis antwortet er
  mit 503 und verarbeitet nichts. Der Inhalt ist auf 1 MB begrenzt.
- Die Rückkehr-Bestätigung verlangt E-Mail und Zugangscode der Buchung und bucht nur eine Session, deren Metadaten genau
  diese Anmeldung nennen. Eine fremde Session sieht von außen aus wie eine unbekannte.
- Checkout und Bestätigung sind je IP begrenzt (20 Aufrufe in 10 Minuten).
- Die Content-Security-Policy bleibt unverändert: kein Stripe.js, kein eingebetteter Rahmen, nur eine Weiterleitung.
- Anfragen an Stripe: nur `https://api.stripe.com`, feste API-Version, 20 Sekunden Zeitgrenze, keine Weiterleitungen.

## Endpunkte

| Aufruf | Wer | Zweck |
| --- | --- | --- |
| `GET /api/settings/stripe` | Admin | Stand: eingeschaltet, Schlüssel gesetzt (mit Erkennungshinweis), Test/Live, Webhook-Geheimnis gesetzt, Webhook-Adresse, Ereignisse |
| `PUT /api/settings/stripe` | Admin | `enabled`, `secretKey`, `webhookSecret` (leer = unverändert), `clearSecretKey`, `clearWebhookSecret` |
| `POST /api/settings/stripe/test` | Admin | Verbindungstest mit dem eingegebenen, sonst dem gespeicherten Schlüssel |
| `GET /api/settings/stripe/available` | angemeldet | nur `available` (für den Hinweis im Event-Editor) |
| `GET /api/ticket-portal/my-booking` | E-Mail + Code | enthält `stripe: { amount }`, wenn online bezahlt werden kann, sonst `null` |
| `POST /api/ticket-portal/my-booking/stripe-checkout` | E-Mail + Code | legt die Bezahlseite an, Antwort `{ url }` |
| `POST /api/ticket-portal/my-booking/stripe-confirm` | E-Mail + Code + `sessionId` | Antwort `{ state }`: `paid`, `pending`, `open` oder `failed` |
| `POST /api/stripe/webhook` | Stripe (Signatur) | bucht bezahlte Sessions, reicht Ereignisse an Addons weiter |

Antworten des Webhooks: 200 verarbeitet (auch für Ereignisse, die niemanden betreffen), 400 Signatur oder Inhalt ungültig,
413 zu groß, 503 kein Webhook-Geheimnis hinterlegt, 500 Verarbeitung gescheitert (Stripe wiederholt das Ereignis dann bis zu
drei Tage lang).

## Server-Konfiguration (optional)

Im Normalfall steht alles in den Einstellungen. Zusätzlich liest die API beim Start `Stripe:SecretKey` und
`Stripe:WebhookSecret` aus der Konfiguration (Umgebungsvariablen `Stripe__SecretKey`, `Stripe__WebhookSecret`). Diese Werte
gelten, solange in den Einstellungen nichts gespeichert ist; eingeschaltet wird trotzdem immer in den Einstellungen. Die
mitgelieferte `docker-compose.yml` reicht diese Variablen nicht durch, wer das nutzen will, ergänzt sie dort selbst.
`Stripe:ApiBase` ersetzt die Adresse der Stripe-API und ist nur für Tests gedacht.

## Für Addons

Addons mit eigener Bezahlung (z. B. ein Shop) nutzen denselben Zugang und denselben Webhook, siehe
[addon-plugins.md](addon-plugins.md), Abschnitt „Stripe für Addons“.

## Fehlersuche

| Beobachtung | Ursache |
| --- | --- |
| Knopf fehlt auf „Meine Buchung“ | siehe „Wann erscheint der Knopf?“; häufig: Ticket noch nicht bestätigt, noch nicht zur Zahlung aufgefordert oder Zahlungsart an der Veranstaltung nicht angekreuzt |
| Stripe zeigt am Webhook 400 | Signaturgeheimnis passt nicht (Test-/Live-Webhook verwechselt, Geheimnis eines anderen Ziels) oder Uhr des Servers geht falsch |
| Stripe zeigt am Webhook 503 | kein Webhook-Geheimnis hinterlegt |
| Stripe zeigt am Webhook 500 | Verarbeitung gescheitert, Grund im Protokoll der API (Suchwort `Stripe:`); Stripe wiederholt |
| Bezahlt, aber nicht gebucht | Protokoll der API nach `Stripe:` durchsuchen. Gründe dort: Anmeldung gelöscht (bitte erstatten), falsche Währung, Testzahlung bei Live-Schlüssel |
| „Die Bezahlseite konnte nicht geöffnet werden“ | Stripe nicht erreichbar oder Schlüssel ungültig/ohne Recht; Verbindungstest in den Einstellungen und Protokoll der API |
