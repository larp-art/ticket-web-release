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

## Cloudflare R2 (Vorgabe)

Nichts einstellen außer den beiden Schlüsseln in `secrets/Cloudflare__R2AccessKey` und `secrets/Cloudflare__R2SecretKey`
(siehe README, „Cloudflare R2 einrichten“). `STORAGE_ENDPOINT`, `STORAGE_REGION` und `STORAGE_PUBLIC_URL` bleiben leer.

## Anderer S3-kompatibler Anbieter

In der `.env` der Instanz:

```
STORAGE_ENDPOINT=https://<S3-Adresse des Anbieters>
STORAGE_REGION=<Region laut Anbieter>
STORAGE_PUBLIC_URL=https://<öffentliche Adresse des Buckets>
```

Die Schlüssel des Anbieters kommen in dieselben Secret-Dateien wie bisher (`secrets/Cloudflare__R2AccessKey`,
`secrets/Cloudflare__R2SecretKey`); der Dateiname ist historisch. Danach `docker compose up -d` (der API-Container muss neu
starten).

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
