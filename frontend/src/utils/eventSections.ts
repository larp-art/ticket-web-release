// Abschnitte der Veranstaltungsseite (Event.pageSectionsJson). Die freien Inhaltsbereiche stehen als "content:<Id>" in derselben
// Liste und lassen sich so zwischen die festen Abschnitte sortieren. Ob ein Inhaltsbereich sichtbar ist, steht an ihm selbst (isPublished).
import type { SectionConfigItem } from '../types/event'

const PREFIX = 'content:'

export const contentKey = (id: string) => PREFIX + id
export const contentIdOf = (key: string) => key.startsWith(PREFIX) ? key.slice(PREFIX.length) : null

interface SectionLike { key: string; label: string; visible: boolean; sortOrder: number }

// Alle Abschnitte samt Inhaltsbereichen in ihrer Reihenfolge. Noch nicht einsortierte Inhaltsbereiche kommen ans Ende (wie früher alle),
// Einträge gelöschter Inhaltsbereiche fallen weg.
export function withContents<S extends SectionLike>(sections: S[], contents: { id: string; sortOrder: number }[]): (S | SectionLike)[] {
  const ids = new Set(contents.map(c => c.id))
  const known = sections
    .filter(s => { const id = contentIdOf(s.key); return id === null || ids.has(id) })
    .sort((a, b) => a.sortOrder - b.sortOrder)
  const placed = new Set(known.map(s => s.key))
  let next = known.reduce((m, s) => Math.max(m, s.sortOrder), -1) + 1
  const missing = contents
    .filter(c => !placed.has(contentKey(c.id)))
    .sort((a, b) => a.sortOrder - b.sortOrder)
    .map(c => ({ key: contentKey(c.id), label: '', visible: true, sortOrder: next++ }))
  return [...known, ...missing]
}

// Ergänzt Abschnitte, die dem Standard-Set hinzugefügt wurden, nachdem ein Event seine Konfiguration bereits gespeichert hatte —
// sonst verschwänden neue Standardabschnitte (z. B. Name & Kontakt) komplett, statt mit ihrem Default zu erscheinen.
// Fehlende gesperrte Abschnitte kommen an den Anfang, alle anderen ans Ende.
export function reconcileSections(stored: SectionConfigItem[], defaults: SectionConfigItem[]): SectionConfigItem[] {
  const known = new Set(stored.map(s => s.key))
  const maxOrder = stored.reduce((m, s) => Math.max(m, s.sortOrder), -1)
  const missing = defaults
    .filter(d => !known.has(d.key))
    .map((d, i) => d.locked ? { ...d, sortOrder: -1 } : { ...d, sortOrder: maxOrder + 1 + i })
  return [...stored, ...missing]
}

// Gespeicherte Abschnitte (pageSectionsJson/formSectionsJson) mit den Standards abgeglichen; leer oder unlesbar = Standards.
// Gesperrte Abschnitte (Name & Kontakt, AGB) sind immer sichtbar, auch wenn sie früher ausgeblendet gespeichert wurden: der
// Server verlangt ihre Angaben trotzdem.
export function parseSections(json: string | null | undefined, defaults: SectionConfigItem[]): SectionConfigItem[] {
  let sections: SectionConfigItem[]
  try {
    const stored = json ? (JSON.parse(json) as SectionConfigItem[]) : []
    sections = stored.length === 0 ? defaults : reconcileSections(stored, defaults)
  }
  catch { sections = defaults }
  const locked = new Set(defaults.filter(d => d.locked).map(d => d.key))
  return sections.map(s => locked.has(s.key) ? { ...s, visible: true, locked: true } : s)
}
