// Wählt für ein Admin-gepflegtes Freitextfeld die zur aktuellen UI-Sprache passende Variante.
// Fällt auf Deutsch zurück, wenn für die aktive Sprache (noch) keine Übersetzung gepflegt wurde —
// so bleiben Seiten/Events auch dann vollständig, wenn nur ein Teil der Felder übersetzt ist.
export function localize(lang: string, de?: string | null, en?: string | null): string | undefined {
  if (lang.startsWith('en') && en && en.trim() !== '') return en
  return de ?? (en ?? undefined)
}
