# Einzelne Seiten per Iframe auf einer fremden Seite einbetten

Für Orgas, die bereits eine eigene Webseite (z. B. WordPress) betreiben und nur Eventliste,
Eventseite und Anmeldeformular aus Larp Art einbinden wollen, ohne komplett auf Larp Art
umzuziehen.

## Was eingebettet werden kann

Unter `/embed/...` existieren dieselben Seiten wie normal, nur ohne Navbar und Footer:

- `/embed/events` — Eventliste
- `/embed/events/<slug>` — einzelne Eventseite
- `/embed/events/<slug>/register` — Anmeldeformular

Interne Links (z. B. „Zur Anmeldung", „Zurück zur Veranstaltung") bleiben innerhalb dieser
`/embed`-Routen, springen also nicht versehentlich auf die Vollversion mit Navbar/Footer.

## Einbinden erlauben

Standardmäßig ist eine Larp-Art-Instanz **nicht** einbettbar (CSP `frame-ancestors 'self'`).
Welche fremden Seiten sie per `<iframe>` laden dürfen, stellt ein Admin in der Oberfläche ein:

**Einstellungen → Webseite → „Einbinden per iframe“**: eine Adresse je Zeile, mit `https://`
und ohne Pfad, zum Beispiel `https://www.meine-orga.de`. `https://*.meine-orga.de` erlaubt alle
Unterdomains. Die Änderung wirkt nach spätestens 15 Sekunden, ein Neustart ist nicht nötig.

Erlaubt ist nur diese enge Schreibweise (kein `http://`, kein bloßes `*`, keine IP-Adressen),
höchstens 20 Adressen. Eine eingetragene Seite kann **jede** Seite der Instanz einbinden, nicht
nur die `/embed`-Seiten; deshalb nur Seiten eintragen, denen man vertraut.

### Wie es technisch läuft

Der interne nginx fragt die Liste bei der API ab (`/api/embed/frame-ancestors`, Antwort-Header
`X-Frame-Ancestors`), hält sie 15 Sekunden und setzt sie in die CSP-Angabe `frame-ancestors`
der Seiten (`nginx/nginx.conf.template`). Ist die API nicht erreichbar, gilt der letzte bekannte
Stand, sonst die leere Liste: Die Seite bleibt erreichbar und ist dann nur nicht einbettbar.

Nach dem Update auf die Version mit dieser Einstellung muss der nginx-Container **einmal neu
gestartet** werden (`docker compose restart nginx`), damit er die neue Vorlage liest. Bis dahin
läuft alles wie vorher, die Einstellung hat nur noch keine Wirkung.

Ein vorgeschalteter Proxy (Host-nginx, Traefik) darf selbst kein `X-Frame-Options` und keine
eigene `frame-ancestors`-Angabe setzen, sonst sperrt er das Einbinden wieder.

### Fest in der `.env` (weiterhin möglich)

```
EMBED_FRAME_ANCESTORS=https://tickets.greifenschule.de
```

Mehrere Domains per Leerzeichen getrennt. Der Eintrag gilt zusätzlich zur Liste aus der
Oberfläche und braucht wie bisher einen Neustart des nginx-Containers. Für neue Einträge ist
die Oberfläche der einfachere Weg.

## Snippet für die einbettende Seite (z. B. WordPress)

Fixe Iframe-Höhen führen entweder zu Scrollbalken oder abgeschnittenem Inhalt, da Eventliste/
Eventseite/Formular unterschiedlich lang sind. Larp Art meldet seine Höhe daher per
`postMessage` an die Elternseite — dafür muss dort ein kleines Script eingebunden werden
(z. B. im WordPress-Theme, in einem Custom-HTML-Block, oder per Plugin wie „Insert Headers
and Footers"):

```html
<iframe
  id="larp-art-embed"
  src="https://tickets.greifenschule.de/embed/events"
  style="width: 100%; border: 0; min-height: 400px;"
  title="Events"
></iframe>

<script>
  window.addEventListener('message', function (event) {
    if (event.data && event.data.type === 'larp-art-embed-height') {
      var iframe = document.getElementById('larp-art-embed');
      if (iframe) iframe.style.height = event.data.height + 'px';
    }
  });
</script>
```

Für die Eventseite bzw. das Anmeldeformular einfach `src` auf `/embed/events/<slug>` bzw.
`/embed/events/<slug>/register` ändern (jeweils eigenes `<iframe>` mit eigener `id`, falls
mehrere Seiten gleichzeitig eingebettet werden).

`postMessage`-Zielorigin ist bewusst `"*"` (nur eine Pixelzahl wird verschickt, keine
sensiblen Daten) — zur Build-Zeit von Larp Art ist nicht bekannt, welche Domain im jeweiligen
Deployment tatsächlich einbettet.
