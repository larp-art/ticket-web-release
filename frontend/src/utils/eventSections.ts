// Abschnitte der Veranstaltungsseite (Event.pageSectionsJson). Die freien Inhaltsbereiche stehen als "content:<Id>" in derselben
// Liste und lassen sich so zwischen die festen Abschnitte sortieren. Ob ein Inhaltsbereich sichtbar ist, steht an ihm selbst (isPublished).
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
