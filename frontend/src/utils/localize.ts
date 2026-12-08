import { translateContent } from '../i18n/content'

// Wählt für ein Admin-gepflegtes Freitextfeld die zur aktuellen UI-Sprache passende Variante.
// Englisch hat bei Veranstaltungen und Seiten ein eigenes Feld (…En). Jede andere Sprache – und Englisch ohne eigenes
// Feld – kommt aus den Inhaltsübersetzungen (Einstellungen → Sprachen & Texte → Eigene Inhalte), gesucht über den
// deutschen Text. Fällt auf Deutsch zurück, wenn für die aktive Sprache (noch) keine Übersetzung gepflegt wurde —
// so bleiben Seiten/Events auch dann vollständig, wenn nur ein Teil der Felder übersetzt ist.
export function localize(lang: string, de?: string | null, en?: string | null): string | undefined {
  if (lang.startsWith('en') && en && en.trim() !== '') return en
  if (de && !lang.startsWith('de')) {
    const translated = translateContent(de, lang)
    if (translated !== de) return translated
    // Eigene Sprache ohne Übersetzung: lieber Englisch als Deutsch, wenn es das gibt
    if (!lang.startsWith('en') && en && en.trim() !== '') return en
  }
  return de ?? (en ?? undefined)
}

// Seiteninhalt (Blöcke): Die Texte der Blöcke übersetzt der BlockRenderer einzeln. Eine frühere eigene englische Fassung
// der ganzen Seite gilt weiter, solange sie nicht in die Inhaltsübersetzungen übernommen werden konnte.
export function localizeBlocks(lang: string, de?: string | null, en?: string | null): string | undefined {
  if (lang.startsWith('en') && en && en.trim() !== '') return en
  return de ?? undefined
}
