# Admin-Bereich auf dem Handy

Der Admin-Bereich muss ab 360 px Breite bedienbar sein. Unter 768 px (Tailwind-Breakpoint `md`) gilt die Handy-Ansicht.

## Grundregeln

- **Kein seitlicher Überlauf.** Die Seite scrollt nur senkrecht. Inhalte, die breiter sind als der Bildschirm, werden
  umgebaut (Karte statt Tabelle) oder liegen in einem eigenen, erkennbaren Scrollbereich (`overflow-x-auto`), z. B. eine
  Rollen-Matrix.
- **Seitenrand:** Seiten-Wrapper `p-4 sm:p-8` statt `p-8`.
- **Seitenkopf:** Überschrift und Aktionsknöpfe in `flex flex-wrap ... gap-3`, damit die Knöpfe unter die Überschrift
  rutschen. `h1` wird im Admin auf dem Handy per CSS kleiner (`index.css`).
- **Tabellen und Spaltenraster:** Auf dem Handy als Karte je Eintrag. Wichtigste Angabe (Name/Titel) oben links,
  Status/Datum oben rechts, Details darunter, Aktionen als Knöpfe in einer umbrechenden Zeile. Spaltenköpfe ausblenden,
  Sortierung bei Bedarf als Auswahlfeld.
- **Zwei Spalten nebeneinander** (`grid-cols-2`, `flex` mit festen Breiten) werden untereinander gestapelt:
  `grid-cols-1 md:grid-cols-2`, `flex-col md:flex-row`.
- **Bedienelemente:** Tippflächen mindestens etwa 36–40 px hoch. Eingabefelder bekommen auf dem Handy mindestens 16 px
  Schrift (sonst zoomt iOS beim Antippen), das regelt `index.css`.
- **Feste Breiten** (`width: 750`, `minWidth`, `w-[600px]`) nur ab `md`, auf dem Handy `w-full`/`max-w-full`.
- **Modale** auf dem Handy fast bildschirmfüllend (`max-w-[calc(100vw-2rem)]`, `max-h-[90dvh]`, Inhalt scrollt).

## Umschalten

- Bevorzugt über Klassen: `max-md:...` (nur Handy) und `md:...` (ab Tablet).
- Wo das Layout im `style`-Attribut steckt (z. B. `gridTemplateColumns`), den Hook `useIsMobile()` aus
  `frontend/src/hooks/useIsMobile.ts` nutzen.

## Prüfen

Jede Admin-Seite bei 390 px Breite aufrufen: Die Breite des Inhaltsbereichs (`.admin-layout > div:last-child`) darf
nicht über 390 px liegen, und alle Aktionen müssen erreichbar sein. Ausnahme sind ausdrücklich als Desktop-Werkzeug
gedachte Editoren (z. B. Spielerverteilung auf der Karte, Infomail-Designer, Diagramme); sie zeigen auf dem Handy einen
Hinweis und bleiben, soweit möglich, lesbar.
