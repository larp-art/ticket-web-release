# Bildspeicher der Galerien

Die Bildergalerien liegen nicht auf dem Server der Instanz, sondern in einem Objektspeicher mit S3-Schnittstelle. Vorgabe ist
Cloudflare R2. Jeder andere S3-kompatible Speicher geht ebenso, zum Beispiel ein Anbieter mit Servern in der EU.

## Was die Instanz vom Speicher braucht

| Angabe | Bedeutung |
|---|---|
| S3-Adresse (Endpoint) | Adresse der S3-Schnittstelle des Anbieters |
| Region | Region, mit der die Anfragen signiert werden. Manche Anbieter verlangen ihre eigene, andere nehmen jede |
| Access Key / Secret Key | Schlüssel mit Lese- und Schreibrecht auf den Bucket |
| Öffentliche Adresse | Adresse, unter der die Bilder ohne Anmeldung abrufbar sind. Die Galerie verlinkt die Bilder direkt dorthin |

Die Instanz liest die Dateiliste, erzeugt Vorschaubilder (schreibt sie in denselben Bucket) und setzt Cache-Header. Die Bilder
selbst lädt der Browser der Besucher direkt vom Speicher über die öffentliche Adresse. Der Bucket (oder eine Domain davor)
muss dafür öffentlich lesbar sein.

Alle Galerien einer Instanz liegen im selben Speicher. Die öffentliche Adresse gilt für einen Bucket; der Bucket-Name in der
Galerieverwaltung muss zu ihr passen.

## Einstellen im laufenden Betrieb (Admin → Einstellungen → R2-Buckets)

Alle Angaben dieser Seite lassen sich auch im Admin-Bereich eintragen: Anbieter (Cloudflare R2 oder anderer S3-Anbieter),
Account-ID bzw. S3-Adresse und Region, öffentliche Adresse, Access Key ID und Secret Access Key. Sie gelten sofort, ohne
Neustart, und haben Vorrang vor `.env` und Secret-Dateien. Ein leeres Feld übernimmt den Wert von dort; „Alles zurück auf die
Server-Konfiguration“ entfernt alle gespeicherten Werte. Die Schlüssel liegen verschlüsselt in der Datenbank (wie das
SMTP-Passwort) und werden nie angezeigt, nur Anfang und Ende zum Wiedererkennen.

- Gespeichert wird nur ein vollständiger Zugang. Fehlt etwas (z. B. die öffentliche Adresse), bleibt der bisherige Stand.
- „Verbindung testen“ liest aus jedem Bucket der Galerien (und einem eingegebenen) höchstens eine Datei und ruft ein Bild einer
  öffentlichen Galerie über die öffentliche Adresse ab. Mit geänderten Feldern werden die Eingaben getestet, ohne sie zu
  speichern.
- Die Seite listet die Buckets, die Galerien benutzen, mit der Zahl der Galerien und ob deren Bilder öffentlich oder geschützt
  sind. Welchen Bucket eine Galerie benutzt, steht weiter in der Galerieverwaltung.
- Ist kein vollständiger Zugang eingerichtet, läuft die Instanz trotzdem; nur Galerie-Zugriffe auf den Speicher scheitern.

## Cloudflare R2 (Vorgabe)

Nichts einstellen außer den beiden Schlüsseln in `secrets/Cloudflare__R2AccessKey` und `secrets/Cloudflare__R2SecretKey`
(siehe README, „Cloudflare R2 einrichten“) oder in den Einstellungen (siehe oben). `STORAGE_ENDPOINT`, `STORAGE_REGION` und
`STORAGE_PUBLIC_URL` bleiben leer.

## Anderer S3-kompatibler Anbieter

In der `.env` der Instanz:

```
STORAGE_ENDPOINT=https://<S3-Adresse des Anbieters>
STORAGE_REGION=<Region laut Anbieter>
STORAGE_PUBLIC_URL=https://<öffentliche Adresse des Buckets>
```

Die Schlüssel des Anbieters kommen in dieselben Secret-Dateien wie bisher (`secrets/Cloudflare__R2AccessKey`,
`secrets/Cloudflare__R2SecretKey`); der Dateiname ist historisch. Danach `docker compose up -d` (der API-Container muss neu
starten). Ohne Neustart geht es über die Einstellungen (siehe oben).

- `STORAGE_PUBLIC_URL` ist mit `STORAGE_ENDPOINT` Pflicht. Fehlt sie, verweigert die Galerie den Dienst, statt Bilder aus
  einem fremden Speicher zu zeigen.
- Ohne Docker heißen die Einstellungen `ObjectStorage:Endpoint`, `ObjectStorage:Region`, `ObjectStorage:PublicBaseUrl`,
  dazu optional `ObjectStorage:AccessKey`, `ObjectStorage:SecretKey` und `ObjectStorage:ForcePathStyle` (Vorgabe `true`:
  Bucket im Pfad statt als Subdomain).

Die Adressen stehen in der Dokumentation des Anbieters unter „S3 endpoint“. Bekannte Anbieter mit Rechenzentren in der EU
sind zum Beispiel Hetzner Object Storage, Scaleway Object Storage, OVHcloud Object Storage und IONOS Object Storage. Auch
Cloudflare R2 bietet Buckets mit EU-Bindung an (eigene S3-Adresse je Account). **Getestet ist bisher nur Cloudflare R2.**
Vor dem Umstieg mit einer Test-Galerie prüfen: „Scan“, „Thumbs“ und „Cache-Header“ in der Galerieverwaltung.

## Umzug bestehender Bilder

Die Instanz zieht keine Bilder um. Bucket-Inhalt beim neuen Anbieter mit gleichem Bucket-Namen und gleichen Pfaden anlegen
(z. B. mit `rclone sync`), dann die drei Einstellungen setzen. Die Datenbank speichert nur Bucket, Pfad und Dateinamen, keine
Adressen des alten Anbieters.

## Galerien mit Passwort

Je Galerie lässt sich in der Galerieverwaltung ein Passwort setzen. Es gibt zwei Stufen:

| Einstellung | Seite | Bilder |
|---|---|---|
| Passwort | Titel und Beschreibung für alle, Bilder erst nach dem Passwort | bleiben im öffentlichen Bucket; wer die Adresse eines Bildes kennt, öffnet es ohne Passwort |
| Passwort + „Bilder geschützt“ | wie oben | liegen in einem Bucket ohne öffentlichen Zugang und gehen nur als signierte Links hinaus, die nach 6 Stunden ablaufen |

- Nach dem richtigen Passwort gilt die Freigabe im Browser 12 Stunden. Ein neues oder entferntes Passwort beendet alle
  Freigaben. Fehlversuche sind auf 10 je 15 Minuten und IP begrenzt.
- Admins sehen jede Galerie ohne Passwort. Zum Ausprobieren der Abfrage ein privates Fenster ohne Anmeldung nehmen.
- Die Galerieliste zeigt bei Galerien mit Passwort ein Schloss statt des Titelbilds, die Linkvorschau kein Bild.
- Der Block „Bildergalerie (aus Galerien)“ auf Seiten fragt das Passwort an seiner Stelle ab.

### Privaten Bucket einrichten (Cloudflare R2)

1. Cloudflare → Storage & databases → R2 Object Storage → „Create bucket“, zum Beispiel `larp-art-bilder-privat`. Im Reiter
   „Settings“ nichts einschalten: keine Custom Domain, „Public Development URL“ bleibt „disabled“.
2. Der API-Token der Instanz braucht Lesen und Schreiben auch auf diesen Bucket: R2-Übersicht → „Manage API Tokens“ → beim
   Token „⋯“ → **„Edit“** → unter „Specify bucket(s)“ den Bucket dazuwählen. Ein Token nur für den öffentlichen Bucket reicht
   nicht: dann scheitert der Scan mit „Access Denied“. **Nie „Roll“**: Das erzeugt ein neues Secret, danach lädt keine
   Instanz mit dem alten mehr Bilder. Unter Einstellungen → R2-Buckets zeigt der Bucket danach „lesbar“.
3. Bilder in den privaten Bucket hochladen (im Bucket → „Objects“ einen Ordner hineinziehen, oder `rclone copy`), bei der
   Galerie diesen Bucket und den Ordnernamen eintragen, „Bilder geschützt“ anhaken, speichern, dann „Scan“ und „Thumbs“.
4. Lag die Galerie vorher im öffentlichen Bucket: dort die Bilder **und** den Ordner `thumbs/` löschen und in Cloudflare den
   Cache der Bild-Domain leeren (Caching → Configuration → Purge). Die Bilder waren mit einem Jahr Cache-Dauer ausgeliefert
   und können sonst noch eine Weile abrufbar sein.
5. „Schutz prüfen“ in der Galerieverwaltung ruft das erste Bild über die öffentliche Bildadresse der Instanz ab und warnt,
   wenn es dort noch erreichbar ist. Eine eigene öffentliche Adresse des privaten Buckets (r2.dev, Custom Domain) kennt die
   Instanz nicht; die muss in Cloudflare aus bleiben.

**Wenn es hakt**

- „Ohne Schlüssel“ unter Einstellungen → R2-Buckets, beim Scan „Authorization“: Es ist gar kein Schlüssel eingetragen, weder
  dort noch in `.env`/Secret-Dateien. Öffentliche Bilder erscheinen trotzdem (sie kommen ohne Schlüssel über die öffentliche
  Adresse), Scan und Thumbs nicht.
- „Zugriff verweigert“/„Access Denied“ nur bei einem Bucket: Der Token darf nicht auf diesen Bucket (Schritt 2).
- Scan findet 0 Bilder: Ordner der Galerie und Ordner im Bucket heißen verschieden (Groß- und Kleinschreibung zählen).
- Testsystem: einen eigenen Token nur für Test-Buckets anlegen und unter Einstellungen → R2-Buckets eintragen. Dann kann es nie
  in den Bucket der Live-Seite schreiben; „Zugriff verweigert“ beim Live-Bucket ist dort gewollt.

Die signierten Links führen über die S3-Adresse des Anbieters (`<account>.r2.cloudflarestorage.com`), nicht über die
Bild-Domain, und gehen deshalb am Cache von Cloudflare vorbei. Bei R2 kostet der Abruf keine Datenübertragung, nur Lesezugriffe.
Bei anderen S3-Anbietern gilt dasselbe Vorgehen mit deren Bucket-Rechten.
