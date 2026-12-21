# Linkvorschau und Seitentitel

Messenger (WhatsApp, Signal, Telegram), soziale Netzwerke und Suchmaschinen lesen für die Vorschau eines Links nur das rohe HTML
und führen kein JavaScript aus. Die Oberfläche ist eine Single-Page-App, deshalb setzt der Server Titel und Open-Graph-Tags
schon beim Ausliefern der `index.html` ein.

## Ablauf

1. `frontend/index.html` enthält statt eines festen Titels eine SSI-Zeile:
   `<!--# include virtual="/_meta" stub="meta_fallback" -->`, dazu den Block `meta_fallback` mit `<title>Larp Art</title>`.
2. Der nginx im Frontend-Container (`frontend/nginx.conf`) verarbeitet SSI nur für `/index.html`. Die Unteranfrage `/_meta`
   (nur intern) geht an `api:8080/api/meta/head`, die aufgerufene Adresse steht im Header `X-Original-URI`.
3. `MetaController` baut den Kopf: `<title>`, `description`, `og:type`, `og:site_name`, `og:title`, `og:description`, `og:url`,
   `og:image`, `twitter:card`. Text wird maskiert, Bildadressen werden absolut (Mediathek-Pfade relativ zur Website-URL aus den
   Einstellungen bzw. `SITE_URL`, sonst nur http(s)).
4. Antwortet die API nicht oder mit einem Fehler, setzt SSI den festen Titel ein. Die Seite lädt also immer.

## Was wofür

| Adresse | Titel | Beschreibung | Bild |
| --- | --- | --- | --- |
| `/` | Name der Webseite | erster Text der Startseite | Titelbild bzw. erstes Bild |
| `/<seite>` | Seitentitel | erster Text-Baustein | Titelbild bzw. erstes Bild- oder Portrait-Baustein |
| `/events/<slug>` (auch `/register`, `/embed/…`) | Veranstaltung | Untertitel, sonst Beschreibung | Titelbild |
| `/galerien/<slug>` | Galerie | Beschreibung | Titelbild der Galerie |
| `/events`, `/galerien`, `/downloads` | Bereichsname | – | – |

Nur Veröffentlichtes. Entwürfe, Adminseiten und unbekannte Adressen bekommen nur den Namen der Webseite, die Vorschau verrät also
nicht, ob es eine Seite gibt. Sprache: die Standardsprache der Instanz (englische Felder, wenn sie Englisch ist und es sie gibt).

Im Browser setzt die App den Tab-Titel nach demselben Muster „Seitentitel – Name der Webseite“ (`hooks/useDocumentTitle.ts`).

## Prüfen

```bash
curl -s https://<domain>/<seite> | grep -E '<title|og:'
```

Messenger speichern Vorschauen eine Weile; für einen frischen Abruf hilft ein angehängtes `?v=2`.
