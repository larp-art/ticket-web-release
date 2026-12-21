# Testplan — LarpArt Web

Vollständige Liste aller User Stories zur manuellen Verifikation vor jedem Production-Deployment.
Testsystem: https://testsystem.larp-art.eu

---

## 1. Öffentlicher Bereich (ohne Login)

### 1.1 Startseite
- [ ] Startseite lädt ohne Fehler
- [ ] Navigation (Events, Seiten, Galerien) ist sichtbar
- [ ] Links zu Events und CMS-Seiten funktionieren

### 1.2 Event-Liste
- [ ] Nur veröffentlichte, nicht-geheime Events werden angezeigt
- [ ] Geheime Events (`IsSecret`) erscheinen NICHT in der Liste
- [ ] Event-Karten zeigen Titel, Datum, Kurzbeschreibung

### 1.3 Event-Detailseite
- [ ] Event-Seite öffnet via Slug (`/events/{slug}`)
- [ ] Inhaltsbereich im Editor unter „Veranstaltungsseite“ vor die Beschreibung schieben: Er steht auch auf der Seite davor; ausblenden, neu anlegen (steht am Ende) und Veranstaltung duplizieren (Positionen bleiben)
- [ ] „Charakterdaten anpassen“ freischalten (mit und ohne Datum): Knopf unter „Meine Buchung“, Typ, Name, Gruppe und Beschreibung ändern; ohne Freischaltung kein Knopf, die Seite nennt den Grund
- [ ] Einzelnes Ticket freischalten, obwohl die Veranstaltung gesperrt oder die Frist vorbei ist, und ein Ticket sperren, obwohl sie offen ist
- [ ] Mit zugelassener Bewerbung den Typ wechseln: Warnung, Bewerbung wieder in Prüfung und ohne Zulassung, bei einem Typ mit Bewerbung kommt die Mail; nur den Namen ändern: Zulassung bleibt. Angenommene mit offener Zulassung: keine Warnung, Zusage bleibt
- [ ] Seite „Charakterdaten anpassen“ offen lassen, Bewerbung zulassen und dort den Typ wechseln: Es wird nichts gespeichert, der neue Stand erscheint, danach kommt die Warnung
- [ ] „Charakter geändert“ in der Ticketübersicht: Filter, Verlauf mit altem und neuem Wert, abhaken; Änderung der Orga steht im Verlauf, setzt aber keine Markierung
- [ ] Formular geöffnet lassen, währenddessen ändert die Orga das Ticket: Speichern weist darauf hin und überschreibt nichts
- [ ] Infomail mit {{ticket_button}} und {{charakter_button}}: Vorschau, Testmail und Versand; ohne Freischaltung fehlt der zweite Knopf; die Knöpfe führen ins richtige Ticket (auch am Handy im Mailprogramm prüfen)
- [ ] Seite duplizieren (Hauptseite, Unterseite, Startseite): Entwurf mit gleichem Inhalt, nicht im Menü oder Footer, Original unverändert
- [ ] Zusätzlicher Inhaltsbereich mit Absatz, Fettdruck, Liste und Link erscheint formatiert, ohne sichtbare HTML-Tags (auch in der Vorschau)
- [ ] Inhaltsblöcke (Text/HTML) werden in der richtigen Reihenfolge angezeigt
- [ ] Ticket-Auswahl ist sichtbar (wenn Tickets verfügbar)
- [ ] Anmelde-Button führt zur Registrierungsseite
- [ ] Abschnitte (Beschreibung, Karte, Dimensionen, Unterkunft, Preise, Verpflegung, Folgt uns, Hinweis, Anmeldeprozedere) erscheinen in der im Admin konfigurierten Reihenfolge
- [ ] Im Admin ausgeblendete Abschnitte erscheinen NICHT auf der Seite

### 1.4 Geheime Events
- [ ] Geheimes Event ist über direkten Link (`/events/{slug}`) erreichbar
- [ ] Geheimes Event erscheint nicht in der öffentlichen Event-Liste

### 1.5 Einladungs-Events
- [ ] Registrierungsseite für Einladungs-Event zeigt Hinweis bei nicht eingeladener E-Mail
- [ ] Registrierung mit eingeladener E-Mail funktioniert
- [ ] Registrierung mit nicht eingeladener E-Mail wird mit Fehlermeldung abgelehnt (403)

### 1.6 CMS-Seiten
- [ ] Events-Seite (`/events`): Ohne Änderung steht die Liste am Ende. Im Editor als Block nach oben schieben, Text darüber und darunter anlegen: Die Seite zeigt dieselbe Reihenfolge, das Kalender-Abo steht über der ersten Liste
- [ ] Zwei Blöcke „Veranstaltungsliste“ mit verschiedener Auswahl, auch auf einer normalen Seite: Jeder zeigt nur seine Veranstaltungen; der letzte Block der Events-Seite lässt sich nicht löschen
- [ ] Vergangene Veranstaltungen tragen in jeder Veranstaltungsliste „Vorbei“, kommende nicht
- [ ] Beträge auf Website und im Adminbereich: deutsch mit Komma, englisch mit Punkt; der PayPal-Link öffnet mit dem richtigen Betrag
- [ ] Ausgewählte Veranstaltung auf Entwurf stellen: Sie fehlt auf der Seite, der Editor weist darauf hin, nach dem Veröffentlichen ist sie wieder da
- [ ] Block „Galerie (Kacheln/Karussell)“ als Kacheln: am Handy zwei Spalten, am breiten Bildschirm die gewählte Zahl; quadratisch, Quer- und Hochformat schneiden zu, „Original“ zeigt die Bilder ganz; Bildunterschriften nur, wenn eingeschaltet
- [ ] Galerie als Karussell: Wischen, Pfeile, Punkte und Pfeiltasten blättern je ein Bild, nach dem letzten kommt das erste; ab 21 Bildern steht ein Zähler statt der Punkte; „Original“ zeigt jedes Bild ganz in gleich hoher Fläche
- [ ] Karussell mit „Automatisch“: blättert im gewählten Takt, hält unter der Maus, bei verdecktem Tab und per Pause-Knopf an; mit „Bewegung reduzieren“ am Gerät blättert es nicht von selbst
- [ ] Galerie mit Großansicht: Klick öffnet das angeklickte Bild, durchblätterbar, mit Bildunterschrift (wenn eingeschaltet); ohne den Haken ist kein Bild klickbar
- [ ] Galerie ohne Bilder erscheint auf der Seite nicht (auch nicht Überschrift oder Rahmen); Kacheln und Karussell im hellen und im dunklen Design ansehen
- [ ] Block „Addon-Widget“ (Addon mit Widgets installiert, z. B. Onlineshop): Das Widget erscheint in der Seite, so hoch wie sein Inhalt und ohne eigenen Bildlauf; die Höhe folgt, wenn sich der Inhalt ändert (Fenster schmaler ziehen); Links im Widget öffnen im ganzen Fenster
- [ ] Addon-Widget mit „Volle Breite“ auf einer Seite mit Bühne: von Rand zu Rand, Text davor und danach bleibt in der Inhaltsspalte; auf einer Seite mit schlichtem Layout steht es normal in der Spalte
- [ ] Addon entfernen (oder Widget, das es nicht mehr gibt): Auf der Seite fehlt der Block ohne Fehlermeldung, die Browser-Konsole zeigt keinen CSP-Verstoß
- [ ] Veröffentlichte Seiten sind unter ihrem Slug erreichbar
- [ ] Nicht veröffentlichte Seiten sind nicht öffentlich zugänglich (abgemeldet oder ohne Recht „Seiten bearbeiten“: Adresse eines Entwurfs führt auf die Startseite)
- [ ] HTML-Inhalt wird korrekt gerendert

### 1.7 Galerien
- [ ] Galerieübersicht zeigt verfügbare Galerien
- [ ] Galerie-Detailseite zeigt Bilder
- [ ] Galerie mit Passwort (privates Fenster, nicht angemeldet): Liste zeigt ein Schloss statt Titelbild; Detailseite zeigt Titel, Beschreibung und die Passwortabfrage, keine Bilder
- [ ] Falsches Passwort: „Das Passwort stimmt nicht.“; nach 10 Fehlversuchen in 15 Minuten „Zu viele Versuche“
- [ ] Richtiges Passwort: Bilder erscheinen; nach Neuladen und in einem neuen Tab ohne erneute Abfrage
- [ ] Nur Seite gesperrt („Bilder geschützt“ aus): Adresse eines Bildes (Rechtsklick → Bildadresse kopieren) öffnet sich in einem anderen Browser ohne Passwort
- [ ] „Bilder geschützt“ an: Bildadressen zeigen auf `…r2.cloudflarestorage.com/…?X-Amz-…`; dieselbe Adresse ohne den Teil ab `?` liefert einen Fehler; Lightbox zeigt die Originale
- [ ] Passwort in der Verwaltung ändern: ein schon freigeschalteter Browser sieht nach Neuladen wieder die Abfrage
- [ ] Block „Bildergalerie (aus Galerien)“ auf einer Seite mit einer Galerie mit Passwort: Abfrage an Stelle der Bilder; nach dem Passwort sind auch Galerieseite und Block freigeschaltet
- [ ] Linkvorschau einer Galerie mit Passwort: Titel und Beschreibung, kein Bild

### 1.8 Linkvorschau und Seitentitel (siehe docs/linkvorschau.md)
- [ ] Link auf eine veröffentlichte Seite in WhatsApp oder Signal teilen (mit angehängtem `?v=2`): Vorschau zeigt Seitentitel, Namen der Webseite, Textanfang und Titelbild statt „Larp Art“
- [ ] Ebenso für die Startseite (Name der Webseite, Text, Bild), eine Veranstaltung (Titel, Untertitel, Titelbild), deren Anmeldeseite und eine Galerie
- [ ] `curl -s https://<domain>/<seite> | grep -E '<title|og:'` zeigt `<title>Seitentitel – Name der Webseite</title>` und `og:url` mit der richtigen Adresse; Umlaute im Text erscheinen in der Vorschau richtig
- [ ] Entwurf, Adminseite und unbekannte Adresse: Vorschau und `<title>` nur mit dem Namen der Webseite, nichts vom Inhalt
- [ ] Browser-Tab zeigt „Seitentitel – Name der Webseite“ und wechselt beim Navigieren zwischen Seiten, Veranstaltungen und Galerien mit; Seiten in der anderen Sprache zeigen den übersetzten Titel
- [ ] API-Container kurz anhalten: Seiten laden weiter, Titel „Larp Art“ (fester Titel); danach wieder mit Seitentitel

---

## 2. Registrierung & Anmeldung (Portal ohne Login)

### 2.1 Event-Registrierung
- [ ] Formular zeigt Pflichtfelder (Name, E-Mail, Ticket-Typ)
- [ ] Abschnitt "Name & Kontakt" (Vorname, Nachname, E-Mail, Geburtstag) ist immer sichtbar, lässt sich aber im Admin in der Reihenfolge verschieben (an beliebiger Stelle im Formular platzierbar)
- [ ] Bei Einladungs-Events erscheint direkt beim Eintippen der E-Mail-Adresse (kurze Verzögerung) ein Hinweis, falls sie nicht auf der Gästeliste steht — noch vor dem Absenden
- [ ] Dynamische Zusatzfelder werden angezeigt (Text, Textarea, Dropdown, Radio, Checkbox)
- [ ] Pflichtfelder im Anmeldeformular werden validiert
- [ ] Wohnort-Feld ist im Admin ausblendbar und sortierbar; wenn ausgeblendet, entfällt auch die Pflichtfeld-Validierung dafür
- [ ] Zusatzbuchungen sind als eigener Abschnitt (getrennt von der Ticketkategorie) ausblendbar und sortierbar
- [ ] AGB-Einverständnis ist als eigener Abschnitt ausblendbar und sortierbar; wenn ausgeblendet, entfällt die Pflicht zur AGB-Bestätigung beim Absenden
- [ ] Abschnitte Ticket / Zusatzbuchungen / Wichtige Informationen / Charakter / eigene Felder / AGB erscheinen in der im Admin konfigurierten Reihenfolge und können einzeln ausgeblendet werden (außer "Name & Kontakt")
- [ ] Doppelte Registrierung mit gleicher E-Mail wird abgelehnt (409)
- [ ] Erfolgreiche Registrierung zeigt Bestätigungsmeldung
- [ ] Ist bei der Veranstaltung ein MwSt.-Satz hinterlegt, zeigen Anmeldeformular (Ticketkategorie-Auswahl), Bestätigungs-E-Mail und "Meine Buchung"-Seite unter der Preisaufstellung "inkl. X % MwSt."; ohne hinterlegten Satz erscheint kein Hinweis
- [ ] Bestätigungs-E-Mail wird versendet (wenn konfiguriert)
- [ ] Mail „Anmeldung eingegangen“ (auch Warteliste, Bewerbung, „Bestätigung erneut senden“ in der Ticketverwaltung) und Mail „Ticket bestätigt“: über dem Titel der Veranstaltung steht der Name der Webseite (Einstellungen → Website), unten die Zeile „Veranstalter:“; ohne eingetragenen Namen fehlen beide; Vorschau unter Sprachen & Texte → E-Mails zeigt den Beispielnamen
- [ ] Preisstufen (Zahlungsart „Staffel“): Die Zeile unter jeder Ticketart nennt das Ende jeder Stufe mit Tag und Monat, das Jahr steht klein darunter (auch bei Stufen über den Jahreswechsel); die Zeile bleibt lesbar, auch am Handy und auf Englisch; die laufende Stufe ist fett, vergangene fehlen

### 2.2 Ticket-Bestellung
- [ ] Ticket-Typen werden mit Preis und Verfügbarkeit angezeigt
- [ ] Bestellung kann aufgegeben werden
- [ ] Rate-Limiting verhindert Spam-Bestellungen

### 2.3 Charakter-Bewerbung
- [ ] Bewerbungsformular ist erreichbar
- [ ] Bild-Upload funktioniert, mehrere auf einmal auswählen und einzeln entfernen
- [ ] „Bilder pro Bewerbung“ auf 5, 1 und 0 stellen: Das Formular lässt genau so viele zu, bei 0 gibt es keinen Bereich für Bilder
- [ ] Zahl unter die Anzahl schon angehängter Bilder senken: Beim Bearbeiten bleiben sie, neue gehen nicht
- [ ] Charakter-Typen stehen zur Auswahl (abhängig vom Event)
- [ ] Bewerbung wird erfolgreich eingereicht

### 2.4 Meine Buchung
- [ ] Buchungsübersicht über E-Mail + Token erreichbar
- [ ] Eigene Registrierung wird angezeigt
- [ ] Buchungsdetails sind korrekt
- [ ] Einzelpositionen (Ticket-Kategorie, Zusatzbuchungen) werden einzeln aufgelistet
- [ ] Gesamtpreis wird korrekt summiert
- [ ] Bereits gezahlter Betrag wird angezeigt, wenn eine Teilzahlung erfasst wurde
- [ ] Restbetrag unterhalb der Einzelpositionen ist korrekt berechnet (Gesamtpreis − gezahlter Betrag)
- [ ] Restbetrag zeigt 0,00 € / grün, wenn vollständig bezahlt
- [ ] Ticketnummer steht in der Buchungsübersicht
- [ ] Event mit Ticketkennung „Nur Ticketnummer“: kein Ticket-Bereich mit Code
- [ ] Event mit QR-Code / Strichcode / beidem: Bereich „Dein Ticket für den Einlass“ zeigt genau die eingestellten Codes und die Ticketnummer
- [ ] Unbezahltes Ticket: Code wird mit Hinweis „noch nicht vollständig bezahlt“ angezeigt
- [ ] Stornierte, übertragene oder auf der Warteliste stehende Anmeldung: kein Code
- [ ] „Ticket drucken (PDF)“ lädt ein A4-PDF mit Veranstaltung, Datum, Name, Ticketart, Charakter, Code(s) und Ticketnummer; Umlaute korrekt
- [ ] Ausgedrucktes PDF lässt sich am Einlass scannen (QR-Code und Strichcode)
- [ ] „Ticket als Bild speichern“ am Rechner: PNG wird heruntergeladen
- [ ] „Ticket als Bild speichern“ auf dem Handy (Android/iPhone): Teilen-Menü öffnet sich, „Bild sichern“ legt das Ticket in den Fotos ab
- [ ] Ticket-Bild vom Handy-Bildschirm lässt sich am Einlass scannen (Helligkeit hoch)
- [ ] Auf schmalem Handy-Bildschirm ragt der Code-Kasten nicht über die Karte hinaus
- [ ] Offene Zahlung (bestätigt, Zahlungsfrist gestartet): „Aktuelle Zahlungsaufforderung anzeigen“ zeigt offenen Betrag, Empfänger, IBAN (in Vierergruppen), BIC, Verwendungszweck, Zahlungsziel, „Stand: …“ und den QR-Code für die Überweisung
- [ ] QR-Code mit einer Banking-App scannen: Empfänger, IBAN, Betrag und Verwendungszweck sind ausgefüllt (nicht absenden)
- [ ] Teilzahlung erfasst: Betrag „Noch offen“ = Gesamtpreis − bezahlt, Zeile „Gesamtpreis …, bereits bezahlt …“
- [ ] Preis geändert (Preisstufe gewechselt oder Ticketpreis angepasst): „Neu laden“ zeigt den neuen Betrag und einen neuen QR-Code, die Buchungsübersicht darüber zieht mit
- [ ] „kopieren“ neben IBAN und Verwendungszweck legt den Text in die Zwischenablage
- [ ] Bezahltes Ticket: Bereich fehlt. Nur PayPal erlaubt: Betrag und PayPal-Knopf, keine Kontodaten, kein QR-Code
- [ ] Dunkles Design: QR-Code auf weißem Grund, scanbar

---

## 3. Auth

### 3.1 Login / Logout
- [ ] Login mit korrekten Daten funktioniert
- [ ] Login mit falschen Daten wird abgelehnt
- [ ] Logout beendet die Session korrekt
- [ ] Nach Logout sind Admin-Seiten nicht mehr zugänglich

### 3.2 Registrierung
- [ ] Registrierung mit Einladungslink funktioniert
- [ ] Einladungslink ist einmalig / läuft ab

### 3.3 Passwort
- [ ] "Passwort vergessen" sendet Reset-E-Mail
- [ ] Passwort-Reset-Link funktioniert
- [ ] Passwort ändern (eingeloggt) funktioniert
- [ ] Erster Login mit temporärem Passwort erzwingt Passwortänderung

### 3.4 Mein Konto (`/mein-konto`)
- [ ] Link "Mein Konto" ist für jeden eingeloggten Nutzer sichtbar (Navbar und Footer), unabhängig von der Rolle
- [ ] Profildaten (Vorname, Nachname, E-Mail) werden korrekt vorausgefüllt geladen
- [ ] Vorname/Nachname ändern und speichern funktioniert
- [ ] E-Mail-Adresse ändern und speichern funktioniert; Login mit der neuen E-Mail funktioniert danach
- [ ] Ändern auf eine bereits verwendete E-Mail-Adresse wird mit Fehlermeldung abgelehnt (409)
- [ ] Passwort ändern funktioniert direkt auf dieser Seite (ohne Umweg über "Passwort vergessen")
- [ ] Nach Profil-/Passwortänderung bleibt der Nutzer eingeloggt (kein ungewollter Logout)
- [ ] Eigene Rollen werden schreibgeschützt angezeigt
- [ ] Seite ist nicht unter `/admin/*` erreichbar (kein Rollenzwang, funktioniert für alle eingeloggten Nutzer gleichermaßen)

---

## 4. Admin — Dashboard

- [ ] Dashboard lädt nach Login
- [ ] Menüpunkt heißt "Dashboard" (nicht mehr "Admin") — Navbar, mobile Navigation und Footer-Link
- [ ] Kacheln (Events, Ticketkontingent, Seiten, Benutzer, Rollen, Locations, Infomails) erscheinen als einheitliches Raster mit Icon + Kurztext, feste Reihenfolge (kein Drag & Drop)
- [ ] Kachel "Events" zeigt ein Burg-Icon 🏰, Kachel "Seiten" zeigt ein Weltkugel-Icon 🌐
- [ ] Kachel "Ticketkontingent" führt zur Ticketkontingent-Übersicht
- [ ] Ticketauslastung- und Aktivitäts-Widget erscheinen als große Kacheln (4 Spalten breit, 3 Zeilen hoch) im selben Raster wie die kleinen Kacheln
- [ ] Ticketauslastung-Panel zeigt nur aktive Registrierungen (keine stornierten/gelöschten)
- [ ] Aktivitätschart (letzte 7 Tage) zählt keine stornierten Registrierungen mit
- [ ] Widget "Veranstaltung bearbeiten" (Liste zum Event-Bearbeiten) ist NICHT mehr auf dem Dashboard vorhanden

---

## 5. Admin — Events

### 5.1 Event-Verwaltung
- [ ] Event-Liste zeigt alle Events (inkl. unveröffentlichte)
- [ ] Neues Event erstellen (Titel, Datum, Slug, Beschreibung)
- [ ] Slug wird automatisch aus dem Titel generiert
- [ ] Event bearbeiten
- [ ] Liste nach unten scrollen, eine Veranstaltung „Bearbeiten“, zurück zur Liste, dieselbe noch einmal „Bearbeiten“: Die Seite beginnt oben (Titel/Grunddaten), nicht mitten im Formular
- [ ] Browser-Zurück aus der Bearbeitung führt an dieselbe Stelle der Liste; ein Wechsel über das Menü auf eine andere Seite beginnt oben
- [ ] Event ohne Anmeldungen löschen: Dialog erfordert einfache Bestätigung, kein Eintippen des Titels nötig
- [ ] Event MIT Anmeldungen löschen: Dialog warnt explizit mit Anzahl der Anmeldungen und verlangt Eintippen des exakten Event-Titels, bevor der Löschen-Button aktiv wird
- [ ] Nach dem Löschen ist das Event samt aller Anmeldungen, Ticketkategorien, Inhalte und Einladungen unwiderruflich weg (nur Admin-Rolle darf löschen)
- [ ] Event veröffentlichen / zurückziehen
- [ ] "Löschen"-Button ist nur für Admin sichtbar, nicht für andere Rollen mit Zugriff auf die Eventliste (Kassenwart, EventManager, Registrar, Observer)
- [ ] "+ Neu"- und "Veröffentlichen/Verstecken"-Buttons sind nur für Admin/Editor sichtbar; andere Rollen sehen bei "Bearbeiten" stattdessen "Ansehen" (nur lesend)

### 5.2 Event-Grunddaten (Detailseite)
- [ ] Alle Grunddaten (Titel, Datum, Zeiten, Preis, Beschreibung) speicherbar
- [ ] `IsSecret`-Checkbox funktioniert (Event verschwindet aus öffentlicher Liste)
- [ ] `IsInvitationOnly`-Checkbox funktioniert
- [ ] Charakter-Typen für das Event konfigurierbar
- [ ] Kachel „Check-In“ erscheint nur, wenn das Modul „Check-In“ in der Konfiguration aktiv ist
- [ ] Kachel „Check-In“ bündelt Ticketkennung, Check-In-Personal, Barzahlerzuschlag, Kaution und die Tabelle „Beträge pro Ticketart“; unter „Dimensionen“ und an den Ticketart-Zeilen steht kein Zuschlag mehr

### 5.3 Inhaltsblöcke
- [ ] Neuen Inhaltsblock hinzufügen (Text / HTML / RichText)
- [ ] Inhaltsblock bearbeiten
- [ ] Inhaltsblock löschen
- [ ] Reihenfolge per Drag & Drop oder Pfeile ändern

### 5.4 Einladungen (nur bei IsInvitationOnly)
- [ ] Einladungs-Abschnitt erscheint wenn `IsInvitationOnly` aktiv
- [ ] E-Mail-Adressen als Einladungen hinzufügen (einzeln oder mehrere)
- [ ] Einladung löschen
- [ ] Einladungs-E-Mail senden (alle / nur nicht gesendete / einzelne)
- [ ] Versantstatus (gesendet/ausstehend) wird angezeigt
- [ ] Optionale persönliche Nachricht in der Einladungs-E-Mail

### 5.5 Anmeldeformular
- [ ] Neues Feld hinzufügen (Text, Textarea, Dropdown, Radio, Checkbox)
- [ ] Feldtyp "Dropdown" / "Radio": Optionen hinterlegen
- [ ] Platzhalter setzen
- [ ] Feld als Pflichtfeld markieren
- [ ] Reihenfolge ändern (Pfeile)
- [ ] Feld bearbeiten
- [ ] Feld löschen
- [ ] Felder erscheinen im öffentlichen Registrierungsformular

### 5.5a Einwilligung für Gesundheitsdaten

- [ ] Einstellungen → Rechtliches: „Gesundheitsdaten“ aus (Vorgabe) → Anmeldeformular ohne Kästchen, Anmeldung mit Text im Feld
      „Wichtige Informationen“ geht wie bisher durch
- [ ] Einschalten und speichern → unter dem Feld steht das Kästchen mit dem Text aus den Einstellungen
- [ ] Text eintragen, Kästchen leer, absenden → Hinweis am Kästchen, keine Anmeldung; Feld leeren → Anmeldung geht ohne Kästchen
- [ ] Veranstaltung → Anmeldeformular → Pflichtfelder: „Wichtige Informationen“ einschalten. Mit eingeschalteter Einwilligung
      hat das Feld „Deine Hinweise“ im Formular keinen Stern und darf leer bleiben; mit ausgeschalteter Einwilligung ist es
      wieder Pflicht
- [ ] Text eintragen, Kästchen ankreuzen → Anmeldung geht durch; Ticketverwaltung → Details zeigt „Einwilligung
      Gesundheitsdaten“ mit Datum und Uhrzeit
- [ ] Englische Oberfläche → englischer Einwilligungstext; Datenauskunft der Person enthält Zeitpunkt und Wortlaut
- [ ] Wortlaut unter Sprachen & Texte ändern (`registrations.healthConsent.text`) → Formular und Einstellungen zeigen den neuen
      Text; eine frühere Anmeldung behält den alten Wortlaut
- [ ] Schnellanmeldung im Backend mit Text im Feld → geht ohne Kästchen, kein Einwilligungsvermerk
- [ ] Datenschutz-Bausteine: „Gesundheitsangaben bei der Anmeldung“ erscheint nur bei eingeschalteter Einwilligung

### 5.6 Konfigurierbare Abschnitte (Veranstaltungsseite & Anmeldeformular)
- [ ] Abschnitt "Veranstaltungsseite — Abschnitte" zeigt alle Info-Blöcke mit ▲/▼-Sortierung und Sichtbarkeits-Toggle
- [ ] Abschnitt "Anmeldeformular" zeigt Standard-Abschnitte (Name & Kontakt, Wohnort, Ticket, Zusatzbuchungen, Wichtige Informationen, Charakter, eigene Felder, AGB) mit ▲/▼-Sortierung
- [ ] "Name & Kontakt" zeigt statt eines Sichtbarkeits-Toggles den Hinweis "immer sichtbar" (nicht ausblendbar), ist aber trotzdem per ▲/▼ verschiebbar
- [ ] Alle übrigen Abschnitte (inkl. Zusatzbuchungen und AGB) haben einen funktionierenden Sichtbarkeits-Toggle
- [ ] Änderungen werden gespeichert (`PageSectionsJson` / `FormSectionsJson`) und bleiben nach Neuladen erhalten
- [ ] Neu angelegtes Event ohne gespeicherte Konfiguration zeigt alle Abschnitte in Standardreihenfolge (Rückwärtskompatibilität)

---

## 6. Admin — Registrierungen & Tickets

### 6.1 Registrierungen
- [ ] Registrierungsliste eines Events wird angezeigt
- [ ] Registrierungsdetails inkl. dynamischer Felder-Antworten
- [ ] Status einer Registrierung ändern (z.B. bestätigt, storniert)
- [ ] Registrierung löschen
- [ ] Registrierung mit überschrittenem Zahlungsziel wird gelb markiert (Zeile + Badge "ZAHLUNG ÜBERFÄLLIG")
- [ ] Registrierung mit mehr als 14 Tagen Zahlungsverzug wird rot markiert (Badge "ZAHLUNG >14T ÜBERFÄLLIG")
- [ ] Bezahlte / stornierte / übertragene / gelöschte Registrierungen werden NICHT als überfällig markiert
- [ ] Ticketkontingent-Kachel/Belegungsanzeige zählt stornierte und gelöschte Registrierungen nicht mit
- [ ] Zusatzbuchungs-Kapazität (Self-Service) zählt stornierte/gelöschte Buchungen nicht mit — neue Buchung wird bei freiem Kontingent nicht fälschlich auf die Warteliste gesetzt
- [ ] Check-in-Liste zeigt gelöschte Registrierungen nicht an
- [ ] Spielerverteilung zeigt gelöschte Registrierungen nicht an
- [ ] Druckvorlagen (Zimmerzettel/Teilnehmerlisten) enthalten keine gelöschten Registrierungen
- [ ] Infomail-Sammelversand erreicht keine stornierten/gelöschten Empfänger
- [ ] In der aufgeklappten Registrierungsdetail-Ansicht erscheint unterhalb von Endpreis/Gezahlt zusätzlich der Restbetrag (rot wenn offen, grün wenn vollständig beglichen)
- [ ] Check-In-Flag "E" neben B/€ in der Datumsspalte: grün = eingecheckt, blau = bezahlt & bereit für Check-In, grau = noch nicht bezahlt
- [ ] Klick auf das blaue "E" checkt direkt ein (kein Modal), Liste aktualisiert sich, Flag wird grün
- [ ] Blaues "E" ist nur für Admin/Registrar klickbar; bei anderen Admin-Rollen (Editor, Kassenwart, EventManager, Observer) reiner Statushinweis ohne Klickfunktion (kein 403 durch versehentlichen Klick)
- [ ] Check-In außerhalb dieser Seite (Web-Check-In-Ansicht, Offline-App) spiegelt sich hier nach Neuladen ebenfalls im Flag wider (gleicher Datensatz, gleicher Endpunkt)

### 6.2 Ticket-Typen
- [ ] Ticket-Typ erstellen (Name, Preis, Kontingent)
- [ ] Ticket-Typ bearbeiten
- [ ] Ticket-Typ löschen
- [ ] Verfügbarkeit / Kontingent wird korrekt berechnet

### 6.3 Bestellungen
- [ ] Bestellübersicht wird angezeigt
- [ ] Bestellstatus ändern
- [ ] Excel-Export der Bestellungen funktioniert

### 6.4 Zahlungsanforderungen
- [ ] Zahlungsanforderungs-Vorlagen erstellen / bearbeiten
- [ ] Zahlungsaufforderung (und Bestätigung mit Zahlungsdaten) enthält unter den Kontodaten „QR-Code für die Überweisung“ mit dem offenen Betrag; in Gmail, Outlook und Apple Mail sichtbar (eingebettetes Bild, nicht nachgeladen)
- [ ] QR-Code aus der Mail mit einer Banking-App scannen: Daten stimmen, Umlaute im Empfänger umschrieben (ä → ae, ß → ss)
- [ ] Konfiguration → Zahlungsdaten: Kontoinhaber „Müller & Söhne – Test“ bzw. Verwendungszweck mit „–“, „#“, „ü“, „€“, Emoji: unter dem Feld stehen die nicht erlaubten Zeichen, Speichern ist gesperrt; Platzhalter wie {{vorname}} werden nicht bemängelt
- [ ] „Zeichen ersetzen“: ü → ue, & → +, – → -, #/€/Emoji fallen weg, Platzhalter bleiben; danach lässt sich speichern
- [ ] Teilnehmer mit Umlaut im Namen (z. B. Zoë Müller): Verwendungszweck in Mail, Vorschau, „Meine Buchung“ und QR-Code einheitlich „Zoe Mueller“
- [ ] Block „Bankverbindung“ in Mail, Vorschau und „Meine Buchung“: alles in einer Schrift, keine Festbreitenschrift bei IBAN, BIC oder Verwendungszweck
- [ ] Ungültige IBAN im Zahlungsempfänger oder Veranstaltung nur mit PayPal: kein QR-Code in der Mail

---

## 7. Admin — Charakter-Bewerbungen

- [ ] Bewerbungsübersicht zeigt alle eingereichten Bewerbungen
- [ ] Bewerbungsdetails öffnen
- [ ] Hochgeladenes Bild anzeigen (Lightbox)
- [ ] Bewerbung annehmen und ablehnen
- [ ] Zwei Bewerbungen einer Anmeldung annehmen: beide „Angenommen, Zulassung offen“, der Charaktertyp bleibt, weitere Bewerbungen sind möglich
- [ ] Eine davon zulassen: ihr Charaktertyp gilt, die andere bleibt offen und lässt sich nicht zulassen, neue Bewerbungen gehen nicht mehr; Mail zur Zulassung im Postausgang
- [ ] Zulassung zurücknehmen (Rückfrage, keine Mail, Typ bleibt), dann die andere zulassen: ihr Typ gilt
- [ ] „Annehmen und zulassen“: eine Mail, Typ gilt sofort; bei stornierten Tickets mit Meldung abgelehnt
- [ ] Status-Änderung löst E-Mail aus (wenn konfiguriert)
- [ ] Charakter-Typ-Optionen verwalten (Bezeichnung, Verfügbarkeit)
- [ ] "Aufforderungen"-Statistik in der Ticketübersicht zählt nur tatsächlich angeforderte Bewerbungen (nicht mehr jede Anmeldung mit gesetztem Charaktertyp)
- [ ] Bei bewerbungspflichtigem Charaktertyp wird `ApplicationRequestedAt` automatisch bei Anmeldung bzw. Charaktertyp-Wechsel gesetzt
- [ ] Manuelles "Bewerbung anfordern" (Ausnahmefall) setzt `ApplicationRequestedAt` ebenfalls und zeigt sofort das rote B-Symbol
- [ ] Rotes "B"-Symbol neben dem €-Testbutton erscheint, wenn eine Bewerbung angefordert, aber noch nicht eingereicht wurde
- [ ] Gelbes "B"-Symbol erscheint, wenn die Bewerbung eingereicht (offen) ist
- [ ] Blaues "B"-Symbol bei angenommener Bewerbung mit offener Zulassung (gelb, solange eine andere noch in Prüfung ist), grünes bei zugelassener
- [ ] Filter "Bewerbung: Offen" zeigt auch angeforderte, aber noch nicht eingereichte Bewerbungen (nicht nur eingereichte/Pending)
- [ ] Filter "Bewerbung: Keine" zeigt nur Anmeldungen ohne jede Anforderung (nicht angeforderte-aber-noch-nicht-eingereichte)

---

## 8. Admin — Spielerverteilung

- [ ] Verteilungsübersicht für ein Event öffnen
- [ ] Registrierungen werden in unzugeteilter Liste angezeigt
- [ ] Spieler per Drag & Drop einem Raum / Areal zuweisen
- [ ] Zuweisung wird auf der Registrierung gespeichert (`AssignedRoom`)
- [ ] Raum-Übersicht zeigt belegte Plätze
- [ ] Beim erstmaligen Sync eines Areals aus der Location übernimmt das neu angelegte Areal in der Spielerverteilung automatisch den dort bereits hinterlegten Grundriss
- [ ] Anmeldung mit neuer Gruppe: Sie erscheint unter Einstellungen → Tickets → Gruppen und bei der nächsten Anmeldung (auch einer anderen Veranstaltung) in der Auswahl
- [ ] Anmeldung mit bekannter Gruppe in anderer Schreibweise: kein zweiter Eintrag, zugeteilt ist die Schreibweise der Liste
- [ ] Gruppe in den Einstellungen löschen: kein Vorschlag mehr, im Ticket steht sie weiterhin; Ticket ohne Änderung der Gruppe speichern bringt sie nicht zurück
- [ ] Gruppe auf einen vorhandenen Namen umbenennen: Rückfrage, danach ein Eintrag, Tickets und Lagergruppen angepasst
- [ ] Lagergruppe anlegen, Farbcode, Symbol und eigenes Bild setzen; Gruppen per Auswahl und per Ziehen zuordnen
- [ ] Person im Ticket und in der Tabelle direkt einer Lagergruppe zuordnen; „Nach Gruppe“ stellt die automatische Zuordnung wieder her
- [ ] Personenkacheln (Liste, Betten, Karte) zeigen die Initialen der Person, mit Wappen das Wappen
- [ ] Kacheln umschalten: Lagergruppe Wappen / Lagergruppe Farbe / Gruppe Farbe; Filter nach Lagergruppe
- [ ] Person frei auf den Lageplan ziehen, verschieben, rückgängig machen, mit ×, Doppelklick oder Ziehen in die Liste herunternehmen; im Ticket steht das Areal
- [ ] Person vom Bett auf den Lageplan und vom Lageplan auf ein Zimmer ziehen: jeweils nur noch ein Platz; volles Zimmer meldet sich
- [ ] Veranstaltung ohne Areale und Räume: „Grundriss hochladen“ legt den Plan an, Personen lassen sich sofort darauf ziehen; eine unlesbare Datei meldet sich und lässt kein leeres Areal zurück
- [ ] „Plan zeichnen“ mit Kartenausschnitt: Maßstab über den Maßstabsbalken festlegen, eine bekannte Strecke mit „Messen“ gegenprüfen
- [ ] Maßstab über Breite oder Höhe eintragen: Gekoppelt folgt die andere Seite. Ohne Kopplung werden Bild und Formen zusammen gestreckt (auch auf der Karte, im PNG und in Vorlagen), Personen und Zimmer bleiben an ihrer Stelle; wieder koppeln oder „Rückgängig“ stellt es zurück
- [ ] Rechteck, Ellipse, Vieleck (z. B. 20 Ecken) und Freihand zeichnen; Eckpunkte verschieben, auf der Kante einfügen, per Doppelklick entfernen; gerade und runde Kanten
- [ ] Länge, Breite und Drehung eingeben: Fläche stimmt und steht im Plan; Summen unten links
- [ ] Weg zeichnen (2 m breit), Breite ändern, Vorgabe für neue Wege ändern
- [ ] Abstände benachbarter Plätze stehen im Plan und rechts in der Liste; Platz an Platz ergibt 0,00 m, Überlappung „Überschneidung“
- [ ] Plan in zwei Browsern öffnen und in beiden ändern: Der zweite bekommt die Rückfrage, nichts wird überschrieben
- [ ] Platz mit Platzzahl und Lagergruppe: Personen daraufziehen, voller Platz meldet sich (auch bei nach unten gescrollter Teilnehmerliste), im Ticket steht der Platzname; Platz umbenennen und löschen
- [ ] Handy: in der Blockansicht Platz und dann Personen antippen
- [ ] Planvorlage speichern, in einer anderen Veranstaltung laden, dort Bild und Formen ändern: Die erste Veranstaltung bleibt unverändert
- [ ] PNG herunterladen: Bild, Formen, Flächen, Abstände und Summen sind enthalten
- [ ] Locationupdates laden: Neues einzeln abwählen; bei Abweichungen „Keine“, „Auswahl“ und „Alle“ prüfen (beide Werte stehen da); weniger Betten: Personen rücken nach, sonst Haken zum Herausnehmen, Ticket stimmt
- [ ] „In Location übernehmen“: neues Areal mit Grundriss, Räumen und Plan als Vorlage; danach kein doppeltes Update, andere Veranstaltung bekommt es angeboten
- [ ] „In Location übernehmen“ bei gleichnamigem oder schon verknüpftem Areal: Überschrieben wird nur, was angehakt ist; ohne Recht für Locations oder ohne Location kein Knopf
- [ ] Location abgleichen, dann den Grundriss in der Veranstaltung ersetzen: Das Bild an der Location bleibt
- [ ] Lagergruppe löschen: Anmeldungen und Gruppen bleiben
- [ ] Rolle Ticketverwaltung kann über „Gruppen“ im Ticketkontingent Lagergruppen bearbeiten

---

## 9. Admin — Orte / Locations

- [ ] Locations-Liste wird angezeigt
- [ ] Neuen Ort erstellen (Name, Beschreibung)
- [ ] Datei zu einem Ort hochladen (z.B. Karte, Grundriss)
- [ ] Ort bearbeiten
- [ ] Ort löschen
- [ ] Verknüpfung zwischen Ort und Event
- [ ] Bei einem Areal einer Location einen Grundriss hochladen ("Grundriss hochladen")
- [ ] Grundriss eines Areals ersetzen ("Grundriss ersetzen")
- [ ] Grundriss eines Areals entfernen ("Grundriss entfernen")
- [ ] Thumbnail des hochgeladenen Grundrisses erscheint neben dem Arealnamen
- [ ] Areal mit Grundriss löschen entfernt auch die zugehörige Bilddatei (kein verwaister Upload)

### 9.1 Location-Hubs (z. B. larp-locations.eu)

- [ ] Einstellungen → Location: nur noch der Abschnitt „Location-Hubs“ (keine „Locationfreigabe“, kein „Location-Push“);
      Standard-Hub Larp-Locations mit „kein Schlüssel“ (auf dem Testsystem ggf. der Standardschlüssel der Entwicklung)
- [ ] Im Exchange Hub unter Anwendungen eine Anwendung mit Lese- und Schreibrecht auf `locations` anlegen, Schlüssel kopieren →
      „Schlüssel hinterlegen“ → „Speichern und prüfen“ → „verbunden“, Schlüsselanfang wird angezeigt; noch nicht freigegeben →
      „wartet auf Freigabe“; falscher Schlüssel (ohne „ehk_“) → Fehlermeldung
- [ ] „Schlüssel entfernen“ → beim Standard-Hub gilt wieder der Standardschlüssel (falls gesetzt), sonst „kein Schlüssel“
- [ ] Weiteren Hub mit `https://…/?key=ehk_…` anbinden → Schlüssel ist hinterlegt
- [ ] Locations → „Von Larp-Locations“: Liste mit Suche; „Übernehmen“ → Location angelegt und geöffnet, Abschnitt
      „Von Larp-Locations übernommen“ mit Hinweis aufs Infofeld, Areale/Räume/Grundriss/Dokumente sind da
- [ ] „+ Neu“ mit Adresse einer Location, die es beim Hub gibt (andere Schreibweise, z. B. „Str.“) → Treffer wird angeboten;
      „Diesen übernehmen“ → abweichende Felder einzeln wählen → übernommen, nicht gepusht
- [ ] „+ Neu“ ohne Treffer → „Push to Larp-Locations?“ → Ja → kommt im Hub an; spätere Änderung (Raum anlegen) → automatisch
      neue Version im Hub
- [ ] „+ Neu“ → „Nein, nur hier“ → nicht im Hub; „Push to Larp-Locations …“ (Mehrfachauswahl) → Location wählen → kommt an;
      übernommene Locations sind in der Auswahl gesperrt
- [ ] Im Hub eine übernommene Location ändern → „Neu ziehen“: unveränderte Felder werden übernommen, hier geänderte oder beim
      Übernehmen bewusst behaltene Felder einzeln abgefragt
- [ ] Location mit kommender Veranstaltung → „Neu ziehen“ fragt jede Änderung ab (Warnhinweis)
- [ ] „Alle von Larp-Locations ziehen“ → neue angelegt, eigene übersprungen, keine Doppelten; Abweichungen und mögliche Doppelte
      erscheinen als Liste zum Abarbeiten
- [ ] Location öffnen (eigene): Abschnitt „Location-Hubs“ zeigt „Im Hub · Version 1“, „Im Hub ansehen“ öffnet den Eintrag
- [ ] „Push to Larp-Locations“ (Haken) abschalten → im Hub zurückgezogen
- [ ] Location löschen (Admin): Rückfrage nennt Veranstaltungen, Berichte und den Hub → nach „Ja, löschen“ sind die Berichte weg,
      die Veranstaltung steht ohne Location da, der Eintrag bleibt im Hub mit Quelle „Larp-Locations“ (Exchange Hub ab 0.6.0)
- [ ] Im Hub: Location im Verzeichnis öffnen → „Kopie anlegen und erweitern“ → ergänzen und speichern → im Detailfenster
      „Fassung: Original · Erweitert von …“
- [ ] Hier: Liste zeigt „Neue Fassung“ an der gepushten Location (spätestens nach dem Öffnen); Abschnitt „Location-Hubs“ →
      „Vergleichen und übernehmen“: einzelne Angaben wählen → übernommen, Location bleibt eigen, neuer Stand kommt im Hub an
- [ ] „Komplett überschreiben“ → Rückfrage → alles wie in der Fassung; ein Dokument ohne Lizenz bleibt trotzdem stehen
- [ ] „Als Kopie laden“ → zusätzliche Location „… (Fassung von …)“, als übernommen gekennzeichnet; zweiter Klick öffnet dieselbe
- [ ] „Hinweis ausblenden“ → Marke weg; Fassung im Hub erneut ändern → Hinweis kommt wieder
- [ ] Fassung im Hub geändert → der eigene (erste) Datensatz behält hier „Vorrang“; „Vorrang abgeben“ → im Hub steht die Fassung
      oben und das Original als „Vorrang abgegeben“ in der Liste, die Location hier bleibt unverändert; „Vorrang wieder beanspruchen“
- [ ] Im Hub unter Mitmachen → „Versionen“: Kennung ändern, „Angaben übernehmen“ (Auswahl und komplett, auch aus einem Datensatz,
      der den Vorrang abgegeben hat), „Vorrang abgeben“ → Liste im Verzeichnis zeigt Datum, Kennung, „Vorrang“/„Vorrang abgegeben“
- [ ] Verzeichnis: Kachel einer Location mit Varianten hat einen deutlichen Rand und „n weitere Varianten“
- [ ] „Alle eigenen Locations zu Larp-Locations pushen“ pusht alle eigenen, nicht abgeschalteten Locations
- [ ] Google-Maps-Einbettung einfügen → Koordinaten werden ausgefüllt, „Auf der Karte prüfen: Google Maps“ zeigt den Ort; ungültige
      Koordinaten sperren „Speichern“
- [ ] Veranstaltung an einer Location nur mit Koordinaten (ohne Einbettung) → Veranstaltungsseite zeigt die Karte
- [ ] Dokument ohne Lizenz: „Keine Lizenz – geht nicht an Location-Hubs“, im Abschnitt Location-Hubs der Hinweis auf fehlende
      Lizenz; Lizenz + Urheber setzen → Dokument kommt im Hub an (mit Lizenz und Urheber)
- [ ] Grundriss: Lizenz setzen → geliefert; Grundriss ersetzen → Angaben leer, Grundriss verschwindet aus dem Hub
- [ ] Im Hub: Eintrag hat `sourceId` (`https://<instanz>/l/<id>`), Koordinaten, Kartenlink und den Stand der letzten Änderung

---

### 9.1b Kartendienste (Einstellungen → Location)

- [ ] Frische Instanz: Google Maps und what3words an, Einbettung „Google Maps“, „erst nach Klick laden“ aus → Veranstaltungsseite
      wie bisher, darunter „Ort öffnen in: Google Maps“
- [ ] OpenStreetMap einschalten und als Einbettung wählen → Veranstaltungsseite zeigt die OpenStreetMap-Karte mit Markierung
      (Browser-Konsole ohne CSP-Fehler), Links zu beiden Diensten
- [ ] HERE WeGo einschalten → Link „HERE WeGo“ öffnet den Ort; als Einbettung nicht wählbar
- [ ] „Karte erst nach Klick laden“ → Hinweis mit Knopf, im Netzwerk-Tab keine Anfrage an den Kartendienst; nach Klick lädt die
      Karte und bleibt im selben Tab auch auf anderen Veranstaltungen geladen
- [ ] Google Maps abwählen, während es eingebettet ist → Einbettung springt auf „Keine eingebettete Karte“; in der
      Location-Verwaltung fehlt das Feld für die Einbettung, eine gespeicherte Einbettung bleibt beim Speichern erhalten
- [ ] what3words abwählen → Feld in der Location-Verwaltung und Link auf der Veranstaltungsseite fehlen
- [ ] Alles abwählen → keine Karte, keine Links; Hinweis in den Einstellungen
- [ ] Abschnitt „Karte“ einer Veranstaltung ausblenden → weder Karte noch Links

### 9.1a what3words

- [ ] Location bearbeiten: what3words „///gelb.haus.baum“ speichern → bleibt erhalten, „Auf what3words ansehen“ öffnet die Stelle
- [ ] Eingabe als Link (https://what3words.com/gelb.haus.baum) wird zu drei Wörtern; „gelb haus“ → Warnung, Speichern gesperrt
- [ ] Veranstaltung mit dieser Location: Adresszeile zeigt „///gelb.haus.baum“ als Link
- [ ] Mit `What3Words__ApiKey`: „Aus Koordinaten ermitteln“ füllt die Wörter, „Koordinaten übernehmen“ füllt die Koordinaten
- [ ] An Larp-Locations pushen: Feld `what3words` kommt im Hub an; Ziehen einer Location mit what3words übernimmt es

### 9.2 Location-Berichte der Orga

- [ ] Location öffnen → Bereich „Berichte der Orga“ → „Bericht schreiben“: Titel, Aufenthalt, Sterne, Option mit Preis
      speichern → Bericht erscheint, Durchschnitt aktualisiert
- [ ] Bericht aufklappen: Belegung/Idealbelegung, Bewertungen, Optionen („genutzt“), Umgebung, Tipps sichtbar
- [ ] Einstellungen → Locations → Berichte: Aufschlüsseln nach Location, Autor, Jahr, Monat; Klick auf eine Zeile filtert
- [ ] Filter Location, Autor, Zeitraum; Adresse mit Filtern lässt sich teilen (Parameter in der URL)
- [ ] Bericht eines anderen Autors: kein „Bearbeiten“/„Löschen“ (außer als Admin)
- [ ] Location mit Berichten löschen → Hinweis „Bitte die Berichte zuerst löschen“
- [ ] Handy: Übersicht und Formular ohne seitliches Scrollen

## 10. Admin — Benutzerverwaltung

- [ ] Benutzerliste anzeigen
- [ ] Einladungslink für neuen Benutzer generieren und kopieren
- [ ] Einladung mit angegebener E-Mail-Adresse verschickt tatsächlich eine E-Mail an den Empfänger
- [ ] Rückmeldung "Einladung per E-Mail verschickt" erscheint, wenn eine E-Mail angegeben wurde
- [ ] Einladung ohne E-Mail-Adresse funktioniert weiterhin nur per kopiertem Link
- [ ] Rolle zuweisen (Admin, Editor, Registrar, Observer, EventManager, Kassenwart)
- [ ] Rolle entziehen
- [ ] `UnlimitedTickets`-Flag setzen
- [ ] Excel-Export der Benutzer funktioniert

---

## 11. Admin — E-Mail

### 11.1 Postausgang
- [ ] Postausgang zeigt ausstehende E-Mails
- [ ] Gesendete E-Mails werden angezeigt
- [ ] E-Mails manuell erneut senden

### 11.2 E-Mail-Konfigurator
- [ ] Jeder E-Mail-Typ (Registrierungsbestätigung, Zahlungsanforderung, etc.) aktivierbar / deaktivierbar
- [ ] Versandmodus: sofort oder Postausgang (manuell)

### 11.3 Infomail-Designer
- [ ] Infomail-Vorlagen erstellen / bearbeiten
- [ ] Infomail-Elemente verwalten
- [ ] Infomail an Empfänger senden
- [ ] Freigabe nur mit „Infomails“ (keine Teamrolle): „Infomails“ steht im Menü und öffnet die Versandseite, auch am Handy und auf Englisch; zur Auswahl stehen nur Veranstaltungen mit diesem Recht; Anlegen, Bearbeiten und Testmail gibt es dort nicht, die Adresse des Designers führt zurück
- [ ] Versandseite: Vorschau mit Betreff (auch für Personen außerhalb der Zielgruppe); an eine ausgewählte Person senden legt genau eine Mail in den Postausgang; nach dem Entzug der Freigabe ist die Seite zu
- [ ] Mit dem Recht „Infomails“ aus der Rollen-Matrix und als Admin öffnet sich wie bisher die Vorlagenliste mit dem Designer

---

## 12. Admin — Inhalte / CMS

### 12.1 Seiten
- [ ] Seite erstellen (Titel, Slug, Inhalt)
- [ ] Seite veröffentlichen / zurückziehen
- [ ] Seite bearbeiten
- [ ] Seite löschen
- [ ] „Vorschau“ bei einem Entwurf: öffnet den Entwurf im neuen Tab (nicht die Startseite), unten im Fenster der gelbe Hinweis „Vorschau: Diese Seite ist noch nicht veröffentlicht …“; auf Seiten mit Bühne bleibt das Bühnenbild oben unverändert
- [ ] „Vorschau“ bei einer veröffentlichten Seite: Seite ohne Hinweis
- [ ] Konto ohne Recht „Seiten bearbeiten“ (oder abgemeldet) ruft die Adresse des Entwurfs auf: Startseite, kein Hinweis
- [ ] Block „Galerie (Kacheln/Karussell)“: „Bilder aus der Mediathek“ mit Mehrfachauswahl (Reihenfolge der Auswahl, mehrere Dateien auf einmal hochladen), je Bild Alt-Text und Bildunterschrift, Reihenfolge ändern, entfernen; mehr als 60 Bilder gehen nicht
- [ ] Mediathek an anderer Stelle (Bild-Block, Titelbild, Text-Editor): wählt wie bisher mit einem Klick ein Bild
- [ ] Seite in einer anderen Sprache bearbeiten: Alt-Texte und Bildunterschriften der Galerie stehen zum Übersetzen da; mit abgeschalteten Bildunterschriften nur die Alt-Texte
- [ ] Der bisherige Block heißt „Bildergalerie (aus Galerien)“ und zeigt weiter die Galerie zum Slug
- [ ] Block „Addon-Widget“: fehlt in der Blockauswahl, solange kein installiertes Addon Widgets anbietet; mit einem solchen Addon Addon und Widget wählen, die Felder kommen aus dem Katalog (Auswahlliste, Zahl, Haken) und sind vorbelegt; Wechsel des Widgets setzt die Felder zurück
- [ ] Addon-Widget in einer anderen Sprache bearbeiten: nur die Überschrift steht zum Übersetzen, die Angaben des Widgets nicht (auch nicht unter Sprachen & Texte → Eigene Inhalte)
- [ ] Der Block „Shop“ ist unverändert (mit Shop-Addon in der Auswahl, zeigt drei Produkte)

### 12.2 Mediathek
- [ ] Datei hochladen
- [ ] Anzeigename setzen
- [ ] Sichtbarkeit steuern (öffentlich / intern)
- [ ] Datei löschen
- [ ] Link zur Datei kopieren

### 12.3 Galerien
- [ ] Galerie erstellen
- [ ] Bilder zu Galerie hinzufügen
- [ ] Galerie bearbeiten / löschen
- [ ] Passwort setzen: Marke „Passwort“ am Eintrag; Passwort mit 3 Zeichen lässt sich nicht speichern
- [ ] Bearbeiten ohne Eingabe im Passwortfeld behält das Passwort; „Passwort entfernen“ macht die Galerie wieder offen
- [ ] Als Admin angemeldet: Galerie mit Passwort ist ohne Abfrage sichtbar
- [ ] „Bilder geschützt“ mit privatem Bucket: Scan und Thumbs laufen, Marke „Bilder geschützt“; „Schutz prüfen“ meldet „nicht erreichbar“
- [ ] „Schutz prüfen“ bei einer Galerie, deren Bilder noch im öffentlichen Bucket liegen: Warnung „unter der öffentlichen Bildadresse abrufbar“

---

## 13. Admin — Einstellungen

- [ ] Site-URL speichern
- [ ] Social-Media-Links speichern
- [ ] Analytics-Einstellungen speichern
- [ ] E-Mail-Konfiguration (Host, Port, Absender) speichern
- [ ] Test-E-Mail senden
- [ ] "Pull erlauben" (Location-Sharing) ist standardmäßig deaktiviert — `GET /api/locations/share` liefert ohne explizite Aktivierung 403
- [ ] Nach Aktivieren von "Pull erlauben" liefert `GET /api/locations/share` die Location-Daten aus

---

## 13a. Online-Zahlung (Stripe)

Im **Testmodus** von Stripe prüfen (Schlüssel `sk_test_…`, eigener Webhook im Testmodus). Testkarten: `4242 4242 4242 4242`
(zahlt), `4000 0000 0000 9995` (abgelehnt), `4000 0025 0000 3155` (3-D Secure); beliebiges künftiges Ablaufdatum, beliebige
Prüfziffer. SEPA-Test-IBAN: `DE89 3704 0044 0532 0130 00`. Anleitung: `docs/stripe.md`.

- [ ] Lizenz ohne Funktion „Stripe“ (auch in der Probephase): Einstellungen → Online-Zahlung zeigt den Hinweis „nicht freigeschaltet“, auf Meine Buchung erscheint kein Bezahlknopf
- [ ] Im Instanz-Addon an der Lizenz unter Funktionen „Stripe“ anhaken: spätestens nach der nächsten Lizenzprüfung plus einer Minute ist der Hinweis weg, ohne Neustart
- [ ] Einstellungen → Online-Zahlung (Stripe): ohne Schlüssel lässt sich nicht einschalten; `pk_test_…` und beliebiger Text werden mit Meldung abgelehnt
- [ ] Testschlüssel speichern: Feld ist danach leer, darüber steht „Gespeichert: sk_test_…xxxx“, Marke „Testmodus“; Seite neu laden: Schlüssel erscheint nirgends (auch nicht in den Netzwerk-Antworten)
- [ ] „Verbindung testen“: Kontoname und „Testschlüssel“; mit falschem Schlüssel im Feld eine verständliche Fehlermeldung, der gespeicherte Schlüssel bleibt
- [ ] Webhook-Adresse kopieren, in Stripe (Testmodus) als Ziel mit den vier genannten Ereignissen anlegen, `whsec_…` eintragen, speichern: Marke „Webhook fehlt“ verschwindet
- [ ] Event-Editor → Beiträge/Zahlungen: „Online-Zahlung (Stripe)“ ankreuzen und speichern; bei ausgeschaltetem Stripe steht dort der Hinweis, dass der Knopf noch nicht erscheint
- [ ] „Meine Buchung“ ohne Zahlungsaufforderung, auf der Warteliste, storniert, bezahlt: kein Knopf. Nach Zahlungsaufforderung mit offenem Betrag: Knopf „Jetzt online bezahlen“ mit dem offenen Betrag
- [ ] Ticket „Eingegangen“ (nicht bestätigt) von Hand zur Zahlung auffordern: auf „Meine Buchung“ kein Stripe-Knopf. Ticket bestätigen: Knopf erscheint
- [ ] Mit `4242…` bezahlen: Bezahlseite zeigt Veranstaltung, Ticketnummer, Namen und den offenen Betrag; nach der Rückkehr ist die Buchung offen (ohne E-Mail/Code in der Adresse), Meldung „Zahlung ist eingegangen“, Status „Bezahlt“, Knopf weg, Status-Mail kommt genau einmal
- [ ] Ticketverwaltung: Betrag ist einmal gebucht (nicht doppelt, obwohl Webhook und Rückkehr beide melden); in Stripe steht am Webhook-Ziel 200
- [ ] Teilzahlung: von Hand einen Teil eintragen, dann online bezahlen: Bezahlseite nennt nur den Rest
- [ ] Mit Zusatzbuchung bzw. Rabatt: Betrag der Bezahlseite = „Restbetrag“ auf „Meine Buchung“
- [ ] Abbrechen auf der Bezahlseite („Zurück“): Hinweis „nicht abgeschlossen“, nichts gebucht, Knopf wieder nutzbar
- [ ] Abgelehnte Karte (`…9995`): Bezahlseite meldet den Fehler, nichts gebucht
- [ ] Doppelklick auf den Knopf bzw. Knopf in zwei Fenstern: es entsteht dieselbe Bezahlseite, nach der Zahlung meldet das zweite Fenster bei Stripe „bereits bezahlt“
- [ ] Bezahlen und das Fenster vor der Rückkehr schließen: Betrag ist trotzdem gebucht (Webhook), „Meine Buchung“ zeigt „Bezahlt“
- [ ] Rückkehr in einem anderen Browser/privaten Fenster (Adresse mit `session_id` kopieren): Hinweis über dem Formular, nach Eingabe von E-Mail und Code erscheint die Meldung zur Zahlung; mit E-Mail/Code einer **anderen** Buchung: „konnten wir nicht zuordnen“, nichts gebucht
- [ ] SEPA-Lastschrift (falls im Dashboard eingeschaltet): nach der Rückkehr „Zahlung läuft noch“, nichts gebucht; nach dem Ereignis `async_payment_succeeded` (im Testmodus nach kurzer Zeit) gebucht
- [ ] Webhook-Geheimnis falsch eintragen: Stripe zeigt am Ziel 400, nichts wird über den Webhook gebucht (Rückkehr bucht weiter). Geheimnis entfernen: 503
- [ ] Stripe ausschalten: Knopf verschwindet überall; eine vorher geöffnete Bezahlseite lässt sich noch bezahlen und wird gebucht
- [ ] Preisstufen: Bezahlseite am letzten Tag einer Stufe öffnen und bezahlen: Preis der Stufe bleibt gesichert
- [ ] Veranstaltung duplizieren: Haken „Online-Zahlung (Stripe)“ ist übernommen
- [ ] DSGVO-Auskunft der Buchung: die Zahlung steht mit Betrag, Zeitpunkt und Notiz „Stripe pi_…“ darin
- [ ] Vor dem Livegang: Live-Schlüssel und Live-Webhook eintragen, Marke „Live-Modus“ steht da, „Verbindung testen“ zeigt „Live-Schlüssel“; eine echte Kleinzahlung prüfen und im Stripe-Dashboard erstatten
- [ ] Addon mit eigener Bezahlung (falls installiert): bekommt die Ereignisse; ein Fehler darin führt zu 500 am Webhook-Ziel und Stripe wiederholt, die Ticketzahlung ist trotzdem genau einmal gebucht

---

## 14. Rollen & Berechtigungen

| Rolle | Erwarteter Zugriff |
|---|---|
| Admin | Vollzugriff auf alles |
| Editor | Events, Inhalte, Mediathek |
| Registrar | Registrierungen, Ticket-Status |
| Observer | Lesezugriff auf Event-Übersicht |
| EventManager | Dashboard, Events (Liste & Detail), Ticketkontingent, Registrierungsliste, Spielerverteilung, Locations |
| Kassenwart | Dashboard, Ticketkontingent, Zahlungsübersicht, Zahlungen markieren, Bestellungen/Zahlungen-Export |

- [ ] Rolle "Accountant" taucht nirgends mehr in der Rollenauswahl auf; ehemalige Accountant-Nutzer haben nach der Migration die Rolle Kassenwart und weiterhin Zugriff auf Bestellungen/Zahlungen/Export
- [ ] Jede Rolle nur die ihr zugewiesenen Bereiche sehen/bearbeiten
- [ ] Nach dem Update steht jede Rolle auf „Alle Veranstaltungen“ und kann dasselbe wie vorher
- [ ] Rolle auf „Nur eigene und freigegebene“ stellen, „Veranstaltungen anlegen“ anhaken: Die Person sieht nur ihre Veranstaltungen (Liste, Tickets, Dashboard, Check-In, Verteilung, Postausgang). Direkte Adressen fremder Veranstaltungen und Tickets zeigen keine Daten
- [ ] Rolle auf „Veranstaltungen der Rolle“: Eine Person legt eine Veranstaltung an, eine zweite mit derselben Rolle kann sie bearbeiten, sieht aber keine Freigaben. Mit „Nur ich“ angelegt sieht die zweite sie nicht
- [ ] Person mit zwei Rollen (eine für alle, eine eingeschränkt): Jede gilt nur für ihren Bereich
- [ ] Freigaben: Die Auswahl zeigt Name und E-Mail-Adresse, ohne Admins und bereits Eingetragene. Konto ohne Teamrolle als Eventmanager, Eventadmin und „Nur ansehen“ eintragen: Es kommt nur in diese Veranstaltung. Danach jedes Recht einzeln prüfen, nach dem Entfernen endet der Zugriff sofort und die Person steht wieder zur Auswahl
- [ ] Alle Eventadmins einer Veranstaltung haben dieselben Rechte und sehen dieselbe Personenauswahl: von einem Admin ernannt, von einem Eventadmin ernannt, Veranstaltung selbst angelegt, über eine Teamrolle
- [ ] Eventadmin ernennen: Er kann selbst freigeben und Eventadmins ernennen, aber weder Rollen noch den Eintrag der Erstellerin oder des Erstellers ändern
- [ ] Als Admin eine Rolle bei einer bestehenden Veranstaltung eintragen: Alle mit der Rolle sehen sie
- [ ] Zielkonto: Ohne das Recht „Zahlungsempfänger“ nur Anzeige, nach dem Speichern und Duplizieren bleibt das Konto
- [ ] Veröffentlichen mit „Bearbeiten“ möglich, Löschen nur als Admin
- [ ] Check-In-App mit einem Konto, das nur „Check-In“ hat: nur die freigegebene Veranstaltung; nach dem Entziehen keine neuen Daten
- [ ] Einstellungen → Benutzer: Zwei-Faktor-Pflicht für Konten mit persönlicher Event-Freigabe; nach einer neuen Freigabe muss die Person sie einrichten
- [ ] Kassenwart hat Zugriff auf Dashboard, Ticketkontingent-Übersicht und -Detail sowie Registrierungsliste
- [ ] Kassenwart kann Zahlungen als bezahlt markieren / Beträge erfassen, aber keine Events/Inhalte bearbeiten
- [ ] Kassenwart gelangt nach Klick auf den Menüpunkt "Dashboard" tatsächlich in den Admin-Bereich (wird nicht mehr zur Startseite umgeleitet)
- [ ] EventManager gelangt nach Klick auf "Dashboard" in den Admin-Bereich und sieht dort Events, Ticketkontingent, Registrierungsliste, Spielerverteilung und Locations
- [ ] EventManager kann in der Spielerverteilung Positionen/Räume löschen, aber keine Events anlegen/bearbeiten und keine Inhalte/Benutzer verwalten
- [ ] Rolle "Bewerbungsmanager" taucht nirgends mehr in der Rollenauswahl auf (verwaiste Konfigurationszeile wurde entfernt)
- [ ] Observer kann keine Änderungen vornehmen
- [ ] Observer sieht in der Ticketkontingentansicht Gruppe/Status/Bezahlt-Felder ausgegraut (nicht editierbar), da diese Steuerelemente jetzt anhand echter Berechtigungen (`/api/permissions`) gesperrt werden statt nur optisch normal auszusehen
- [ ] Observer sieht die Buttons "Bearbeiten", "Löschen", "Wiederherstellen", "Bestätigung erneut senden", "Bewerbung anfordern", "Zahlungsaufforderung senden" sowie den Charaktertyp-Editor in der Ticketkontingentansicht gar nicht erst (nicht nur inaktiv)
- [ ] Rolle mit `CanManageAllPayments`/`CanMarkPaid`-Berechtigung für eine einzelne Kategorie kann bei Anmeldungen dieser Kategorie weiterhin den Bezahlt-Betrag ändern, bei anderen Kategorien nicht
- [ ] Nicht eingeloggte Nutzer können keine Admin-Seiten aufrufen
- [ ] Rollen-Matrix zeigt „Check-In-App nutzen“, „Alle Ticketarten einchecken“, „Check-In-Konflikte lösen“; Haken werden gespeichert
- [ ] Nach dem Update: Rollen CheckIn, Registrar, Ticketverwaltung haben „Check-In-App nutzen“ + „Alle Ticketarten einchecken“, Registrar/Ticketverwaltung zusätzlich „Check-In-Konflikte lösen“
- [ ] Ticketart → Berechtigungen hat die Spalte „Einchecken“; „Alles“ setzt sie mit

---

## 15. Check-In (Web-Ansicht / Desktop-App / API)

- [ ] Check-In-API erreichbar
- [ ] Ticket kann per ID / Code eingecheckt werden
- [ ] Doppelter Check-In wird abgelehnt
- [ ] Check-In ohne Status "Bezahlt" wird mit `409 Conflict` abgelehnt (`POST .../checkin`), egal ob über Web-Ansicht, Offline-App oder direkten API-Aufruf
- [ ] `DELETE .../checkin` (Auschecken/Korrektur) bleibt vom Bezahlt-Gate unberührt

### 15.0 Web-Check-In-Ansicht (`/admin/checkin`)

- [ ] Index zeigt veröffentlichte Veranstaltungen mit Status-Badges (analog Ticketkontingent)
- [ ] Detailtabelle zeigt genau die Spalten Name, Charakter, Ticketart, Platz, Checkin
- [ ] Checkin-Button ist deaktiviert, solange Status ≠ "Bezahlt"
- [ ] Klick auf eine Zeile öffnet das Detail-Modal (nicht die Ticketverwaltungs-Akkordeon-Ansicht)
- [ ] "Als bezahlt markieren" im Modal setzt den Status und schaltet Checkin sofort frei (kein Reload nötig)
- [ ] Nutzer mit ausschließlich der Rolle `CheckIn` können sich einloggen, sehen in der Navigation aber nur den Check-In-Link (keine übrigen Admin-Links/Einstellungen)
- [ ] Nutzer mit Admin/Registrar/etc. sehen den Check-In-Link zusätzlich zu allen bestehenden Links
- [ ] Auschecken in der Web-Ansicht ist nur für Admin/Registrar aktiv, für reine CheckIn-Accounts nach dem Einchecken nur noch als Status sichtbar (kein 403 durch versehentlichen Klick)
- [ ] Checkbox "Auch nicht bestätigte & stornierte anzeigen" ist standardmäßig aus — Liste zeigt nur Confirmed/Paid/PartialPayment
- [ ] Checkbox aktiviert → Pending/Waitlisted/Cancelled/Transferred erscheinen zusätzlich, mit Status-Badge neben dem Namen; Checkin-Button bleibt für alle außer "Paid" deaktiviert
- [ ] "+ Neue Anmeldung" öffnet ein Formular (Vorname, Nachname, E-Mail, Geburtstag, Adresse, Ticketart, wichtige Info, AGB); legt eine neue Anmeldung mit Status "Eingegangen" an (`POST /events/{slug}/registrations`, öffentlicher Endpunkt) und erscheint danach in der Liste
- [ ] Rate-Limit (`429`, global 5/5min) beim Schnellformular zeigt eine verständliche Meldung statt eines generischen Fehlers
- [ ] Doppelte Anmeldung (gleicher Name/E-Mail, noch nicht storniert) über das Schnellformular wird mit `409` abgelehnt und zeigt die Servermeldung
- [ ] Detail-Modal zeigt Ticketpreis, ggf. Conzahlerzuschlag, "Zu zahlen" und "Bezahlt" — "Zu zahlen" aktualisiert sich live beim Umschalten der "Zuschlag erlassen"-Checkbox
- [ ] Nach "Als bezahlt markieren" zeigt "Bezahlt" den tatsächlich berechneten Betrag (inkl./exkl. Zuschlag je nach Erlass-Entscheidung), "Zu zahlen" bleibt danach unverändert als Referenz stehen

### 15.0.1 Conzahlerzuschlag

- [ ] Kachel „Check-In“ → Block „Barzahlerzuschlag“: Dropdown mit den Optionen "Kein Conzahlerzuschlag" (Standard), "Für alle Ticketarten", "Pro Ticketart"
- [ ] "Kein Conzahlerzuschlag": kein Betragsfeld sichtbar, speichert `HasOnSitePaymentSurcharge = false` auf allen Kategorien
- [ ] "Für alle Ticketarten": ein Betragsfeld erscheint direkt neben dem Dropdown in derselben Zeile; nach Speichern hat jede Ticketkategorie denselben Zuschlag (auch neu hinzugefügte Kategorien vor dem Speichern)
- [ ] "Pro Ticketart": kein Feld neben dem Dropdown, stattdessen eine Spalte „Barzahlerzuschlag“ in der Tabelle „Beträge pro Ticketart“ (leer/0 = kein Zuschlag für diese Kategorie)
- [ ] Nach Speichern mit "Für alle Ticketarten" und Neuladen der Seite ist wieder "Für alle Ticketarten" mit demselben Betrag vorausgewählt (kein eigenes Event-Feld — wird aus den identischen Kategoriewerten rekonstruiert)
- [ ] Unterschiedliche Zuschläge je Kategorie setzen ("Pro Ticketart") → nach Neuladen ist wieder "Pro Ticketart" vorausgewählt
- [ ] Kategorien ganz ohne Zuschlag → nach Neuladen ist "Kein Conzahlerzuschlag" vorausgewählt
- [ ] Wechsel zwischen den drei Optionen vor dem Speichern verwirft eingegebene Beträge nicht destruktiv (Zurückwechseln zeigt zuvor eingegebene Pro-Kategorie-Werte wieder)
- [ ] Web-Check-In-Modal zeigt bei Kategorien mit aktivem Zuschlag eine Checkbox "Zuschlag (X,XX €) erlassen", sonst nicht
- [ ] "Als bezahlt markieren" **ohne** Erlass-Häkchen: `PaidAmount` in der Ticketverwaltung = Kategoriepreis + Zuschlag
- [ ] "Als bezahlt markieren" **mit** Erlass-Häkchen: `PaidAmount` = Kategoriepreis, kein Zuschlag
- [ ] Bezahlt-E-Mail wird beim Markieren als bezahlt am Check-In ausgelöst (Postausgang prüfen), wie bei einer normalen Statusänderung
- [ ] Direkter `PATCH .../status {status:"Paid"}` (normale Ticketverwaltung, nicht über Check-In) berechnet **niemals** einen Zuschlag, auch wenn die Kategorie einen aktiven Conzahlerzuschlag hat
- [ ] Kategorie ohne aktivierten Zuschlag: kein Hinweis/Checkbox in Web-Check-In-Modal oder Offline-App-Detailansicht

### 15.0.2 Check-In-Konfiguration (Kaution + CheckIn-Rechte)

- [ ] Kachel „Check-In“ zeigt die Blöcke „Kaution“ und „Check-In-Personal“ (Neuanmeldungen vor Ort erlauben / Check-In darf Tickets bearbeiten) direkt, kein eigener Dialog mehr
- [ ] "Kaution aktivieren" schaltet ein Textfeld "Kaution einheitlich" sowie eine Spalte „Kaution“ in der Tabelle „Beträge pro Ticketart“ frei
- [ ] Kaution-Betrag pro Ticketart (falls gesetzt) überschreibt den einheitlichen Betrag; leer = einheitlicher Betrag gilt (Fallback, keine exklusive Auswahl wie beim Conzahlerzuschlag)
- [ ] Speichern + Neuladen: Kaution-Einstellungen (aktiviert, einheitlich, Pro-Ticketart-Overrides) bleiben erhalten
- [ ] Web-Check-In-Modal und Offline-App-Detailansicht zeigen bei aktiver Kaution eine "Kaution"-Zeile zwischen Conzahlerzuschlag und "Zu zahlen" — **ohne** Erlass-Checkbox
- [ ] "Als bezahlt markieren" addiert Ticketpreis + Conzahlerzuschlag (falls nicht erlassen) + Kaution zu `PaidAmount`
- [ ] "Check-In darf Tickets anlegen" deaktiviert: reiner `CheckIn`-Account sieht "+ Neue Anmeldung" (Web) bzw. "+ Neues Ticket" (Offline-App) nicht mehr; Admin/Registrar sehen es unabhängig davon immer
- [ ] "Check-In darf Tickets bearbeiten" deaktiviert: reiner `CheckIn`-Account sieht "Als bezahlt markieren"/Status-Dropdown/Zahlung-manuell-erfassen nicht mehr (Web + Offline-App), Einchecken/Auschecken bleiben unverändert bedienbar
- [ ] Beide Schalter wirken **nicht** auf Admin/Registrar — für sie bleiben beide Funktionen immer verfügbar, unabhängig von der Event-Konfiguration
- [ ] Direkter API-Aufruf (`PATCH .../status`, `.../paid-amount`, `POST .../mark-paid`) mit einem reinen CheckIn-Token bei deaktiviertem "Tickets bearbeiten" → `403`
- [ ] Bestehende Veranstaltungen (vor dieser Migration) verhalten sich unverändert (beide Schalter defaulten auf erlaubt)

### 15.0.3 Wegweiser (Platz auf der Karte)

- [ ] Kachel „Check-In“, Block „Wegweiser“: zwei Schalter (Webseite, App), beide neu aus; Speichern + Neuladen behält sie
- [ ] Web aus: kein Knopf „Auf der Karte zeigen“ am Ticket; `GET /api/checkin/{slug}/wayfinding` → 404 `wayfinding_off`
- [ ] Web an, Person mit Bett in einem Zimmer auf der Karte: Knopf am Ticket öffnet das Areal, Nadel am Zimmer, Zimmername rot darunter, oben „Platz: Areal / Zimmer (n/m)“
- [ ] Person auf einem gezeichneten Platz (Lageplan): Platz weiß umrandet, Nadel an seiner Oberkante, Name lesbar; ohne Flächen, Summen, Abstände und Raster
- [ ] Person frei auf der Karte: Nadel an ihrem Punkt; Person ohne Platz: Hinweis „kein Platz eingetragen“, Karte des ersten Areals
- [ ] Zimmer ohne Punkt auf der Karte: Hinweis „nicht auf der Karte dieses Areals“
- [ ] Auswahl „Areal“ wechselt die Karte, das Zielareal ist mit „Ziel“ markiert
- [ ] Zoomen per Mausrad (am Zeiger), mit −/+, „Ganze Karte“ (Prozentknopf), „Zum Platz“; Verschieben per Ziehen und Scrollleisten; Escape schließt die Karte
- [ ] Am Handy (iPhone/Safari): Wischen verschiebt, zwei Finger zoomen nur die Karte (nicht die Seite)
- [ ] App: Schalter „In der Check-In-App“, siehe Testplan der App (Wegweiser); `GET /api/checkin/v2/events/{slug}/wayfinding` mit `If-None-Match` → 304

### 15.1 Alter Offline-Check-In entfernt (siehe docs/offline-checkin.md)

- [ ] `GET /api/checkin/{slug}/snapshot` antwortet mit 404
- [ ] Die Anwendung startet ohne `Jwt:OfflineSecret`
- [ ] Web-Check-In mit normalem Login: Einchecken, „Als bezahlt markieren“, Check-In zurücknehmen und Auschecken funktionieren
- [ ] Gelöschtes Ticket mit Status „Bezahlt“ (Ticketverwaltung → „Gelöschte anzeigen“ → Einchecken): Meldung „Das Ticket ist nicht gültig (Status: gelöscht)“, kein Check-In
- [ ] Storniertes oder übertragenes Ticket in der Web-Check-In-Ansicht: Einchecken und „Als bezahlt markieren“ werden mit derselben Meldung abgelehnt
- [ ] Wiederholte Check-In-Aufrufe für dieselbe Person bleiben idempotent

### 15.2 Ticketkennung (QR-Code / Strichcode)

- [ ] Kachel „Check-In“ → „Ticketkennung“: Auswahl Nur Ticketnummer (Standard) / QR-Code / Strichcode / QR-Code und Strichcode; speichern + neu laden behält die Auswahl
- [ ] Bei QR/Strichcode erscheint die Wahl „Nur unter Meine Buchung anzeigen“ / „Zusätzlich mit der Mail Zahlung eingegangen verschicken“
- [ ] Mail „Zahlung eingegangen“ mit Zustellung per Mail: Code(s) als Bild sichtbar (Gmail, Outlook, Handy-Mail-App), Ticketnummer darunter
- [ ] Ohne Zustellung per Mail oder bei „Nur Ticketnummer“: Mail ohne Code
- [ ] Andere Statusmails (Bestätigt, Storniert …) enthalten nie einen Code
- [ ] Im Postausgang steht nur der Verweis auf das Bild, nicht der Code selbst
- [ ] Gedruckter/abfotografierter Code wird von Handscanner (Tastatur-Modus, deutsches Layout) korrekt als 40 Ziffern übertragen
- [ ] „Neu ausstellen“ (`POST …/registrations/{id}/reissue-check-in-token`): alter Code ungültig, neuer Code unter „Meine Buchung“; bei bezahltem Ticket + Zustellung per Mail geht die Mail erneut raus
- [ ] Bestehende Anmeldungen haben nach dem Update jeweils einen eigenen Code (keine Dubletten)

### 15.3 Check-In-App: Schnittstelle v2 (siehe docs/checkin-app-api.md)

Die App selbst hat ein eigenes Repository (`Larp-Art-Desktop`) — hier die Serverseite:

- [ ] Nutzer ohne „Check-In-App nutzen“ bekommt auf `/api/checkin/v2/*` `403`
- [ ] Gerät einrichten (`POST …/v2/events/{slug}/devices`) liefert Geräte-Id + Geheimnis; ohne bzw. mit falschem Header `X-CheckIn-Device` → `401`
- [ ] Sitzung (`POST …/sessions`) liefert Rechte je Ticketart: Einchecken nur für freigegebene Ticketarten („Stapel“), Bearbeiten/Neuanmeldung gemäß Kachel „Check-In“
- [ ] Snapshot enthält alle Anmeldungen der Veranstaltung mit Code, Preis, Ticketarten mit Zuschlag/Kaution/Belegung
- [ ] Änderungen seit Cursor: Änderungen aus der Ticketverwaltung (Web) kommen beim nächsten Abruf an; gelöschte Anmeldungen unter `removed`; kaputter/zu alter Cursor → `410`
- [ ] Online einchecken: zweiter Check-in desselben Tickets → abgelehnt (`DoubleCheckIn`), unbezahlt → `NotPaid`, fremde Ticketart → `NoPermission`
- [ ] Gleiche Operation zweimal gesendet → gleiches Ergebnis, kein doppelter Eintrag
- [ ] Zwei Geräte checken gleichzeitig dasselbe Ticket ein → genau eines kommt durch
- [ ] Bezahlen an der Tür (`MarkPaid`): Betrag = Preis + Zuschlag (außer erlassen) + Kaution, sonst `AmountMismatch`; Mail „Zahlung eingegangen“ wird eingereiht
- [ ] Offline hochgeladene Aktionen: Doppel-Check-in, inzwischen geänderte Felder, voll gewordene Ticketart erscheinen als Konflikte; Uhrzeit des Check-ins = Uhrzeit am Gerät
- [ ] Aktion einer Person ohne Sitzung auf dem Gerät (oder vor Sitzungsbeginn) → abgelehnt (`NoSession`)
- [ ] Neuanmeldung vor Ort nur bei erlaubter Neuanmeldung; bezahlt + eingecheckt in einem Schritt; Ticketnummer wird vergeben
- [ ] Konflikte: nur mit „Check-In-Konflikte lösen“ sichtbar; „apply“ wendet an (z.B. Überbuchung zulassen), „discard“ verwirft; zweimal lösen → `409`
- [ ] Gerät sperren (eigenes Gerät oder mit Konflikt-Recht): danach `401 device_revoked`
- [ ] Alte Check-In-API (`/api/checkin/{slug}/…`) und Web-Check-In funktionieren unverändert

### 15.4 Web-Check-In: Verwaltung der Check-In-App

- [ ] Mit „Check-In-Konflikte lösen“ (oder Admin) zeigt `/admin/checkin/{slug}` die Reiter Teilnehmende / Konflikte / Geräte / Protokoll; ohne das Recht nur die Teilnehmerliste
- [ ] Reiter „Konflikte“ zeigt die Anzahl offener Konflikte als Zahl
- [ ] Konflikt zeigt Ticket, Art, Meldung (Uhrzeit in deutscher Zeit), Änderungen bzw. Betrag, Gerät, Person, Zeitpunkt
- [ ] „Trotzdem übernehmen“ / „Geprüft, erledigt“ / „Verwerfen“ mit Notiz; danach verschwindet der Konflikt; „Gelöste anzeigen“ zeigt Entscheidung und Notiz
- [ ] Reiter „Geräte“: Name, zuletzt aktiv, eingerichtet von, angemeldete Personen, Zahl der Aktionen/Konflikte/Ablehnungen
- [ ] „Sperren“ mit Rückfrage → Gerät als gesperrt markiert, die App meldet „Gerät gesperrt“
- [ ] Reiter „Protokoll“: alle App-Aktionen mit Zeit (⚡ = offline), Ticket, Ergebnis, Gerät, Person; Filter nach Name/Gerät/Person
- [ ] Teilnehmerliste: gescannter Ticketcode (USB-Handscanner ins Suchfeld) findet genau das Ticket, Enter öffnet es

---

## 16. Druckvorlagen

- [ ] Druckvorlagen-Übersicht öffnet
- [ ] PDF-Ausgabe (Teilnehmerliste, Raumblätter) funktioniert

---

## Hinweise

- Alle Tests auf **https://testsystem.larp-art.eu** durchführen
- Testdaten nicht auf Produktion übernehmen
- Nach erfolgreichem Testdurchlauf: `deploy-sidequest` in GitLab manuell auslösen
