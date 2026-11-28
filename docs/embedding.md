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

## Deployment-seitige Voraussetzung

Standardmäßig ist eine Larp-Art-Instanz **nicht** einbettbar (CSP `frame-ancestors 'self'`).
Damit eine bestimmte fremde Domain die `/embed`-Seiten per `<iframe>` laden darf, muss in der
`.env` dieser Instanz die erlaubte Domain eingetragen werden:

```
EMBED_FRAME_ANCESTORS=https://tickets.greifenschule.de
```

Mehrere Domains sind per Leerzeichen getrennt möglich. Ohne diesen Eintrag bleibt die Seite
wie bisher gesperrt — das betrifft also nur Instanzen, die das explizit aktivieren.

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
