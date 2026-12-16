import type { TFunction } from 'i18next'

// Bearbeitungsstand der Veranstaltungsseite, der automatisch gespeichert wird (ohne Inhaltsblöcke,
// eigene Felder und Einladungen — die speichern sich über eigene Knöpfe).
// _key ist eine Kennung nur im Browser: Darüber bekommen neu angelegte Zeilen nach dem Speichern ihre ID vom Server.
export type DraftRow = { id?: string; _key?: string; name: string }

export interface EventDraft<F, C extends DraftRow, B extends DraftRow, S> {
  form: F
  categories: C[]
  surchargeScope: string
  eventSurchargeAmount?: number
  bookings: B[]
  selectedCharTypes: string[]
  pageSections: S[]
  formSections: S[]
  requiredFields: string[]
  moduleConfig: Record<string, boolean>
}

export const newKey = () =>
  typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`

// IDs vom Server per _key eintragen
export function withIds<T extends DraftRow>(rows: T[], ids: Map<string, string>): T[] {
  let changed = false
  const next = rows.map(r => {
    const id = r._key ? ids.get(r._key) : undefined
    if (!id || id === r.id) return r
    changed = true
    return { ...r, id }
  })
  return changed ? next : rows
}

// Für Vergleiche: Felder, die vom Server oder aus anderen Bereichen kommen und nichts mit dem Bearbeiten zu tun haben
const IGNORED_FORM_KEYS = new Set(['contents', 'registrationFields', 'invitations', 'participantCategories', 'additionalBookings', 'discountOptions',
  'ticketTypes', 'location', 'totalCapacity'])

const plain = (v: unknown, t: TFunction): string => {
  if (v === null || v === undefined || v === '') return '—'
  if (typeof v === 'boolean') return t(v ? 'admin.eventDetail.autosave.on' : 'admin.eventDetail.autosave.off')
  let s = typeof v === 'string' ? v : JSON.stringify(v)
  s = s.replace(/<[^>]*>/g, ' ').replace(/&nbsp;/g, ' ').replace(/\s+/g, ' ').trim()
  return s.length > 40 ? `${s.slice(0, 39)}…` : s || '—'
}

const same = (a: unknown, b: unknown) => JSON.stringify(a ?? null) === JSON.stringify(b ?? null)

function describeRows<T extends DraftRow>(label: string, prev: T[], cur: T[], t: TFunction): string[] {
  const keyOf = (r: T) => r._key ?? r.id ?? r.name
  const prevByKey = new Map(prev.map(r => [keyOf(r), r]))
  const curKeys = new Set(cur.map(keyOf))
  const out: string[] = []
  for (const r of cur) {
    const p = prevByKey.get(keyOf(r))
    const name = r.name || p?.name || '?'
    if (!p) out.push(t('admin.eventDetail.autosave.rowAdded', { label, name }))
    else if (!same(p, r)) out.push(t('admin.eventDetail.autosave.rowChanged', { label, name }))
  }
  for (const p of prev)
    if (!curKeys.has(keyOf(p))) out.push(t('admin.eventDetail.autosave.rowRemoved', { label, name: p.name || '?' }))
  if (out.length === 0 && !same(prev.map(keyOf), cur.map(keyOf))) out.push(t('admin.eventDetail.autosave.rowsReordered', { label }))
  return out
}

// Was sich von prev nach cur geändert hat, für den Hinweis am Knopf "Rückgängig machen"
export function describeChange<F extends object, C extends DraftRow, B extends DraftRow, S>(
  prev: EventDraft<F, C, B, S>, cur: EventDraft<F, C, B, S>, t: TFunction, max = 3): string[] {
  const lines: string[] = []
  const field = (key: string) => t(`admin.eventDetail.autosave.fields.${key}`, { defaultValue: key })
  const pf = prev.form as Record<string, unknown>
  const cf = cur.form as Record<string, unknown>
  for (const key of new Set([...Object.keys(pf), ...Object.keys(cf)])) {
    if (IGNORED_FORM_KEYS.has(key) || same(pf[key], cf[key])) continue
    lines.push(`${field(key)}: „${plain(pf[key], t)}“ → „${plain(cf[key], t)}“`)
  }
  lines.push(...describeRows(field('categories'), prev.categories, cur.categories, t))
  lines.push(...describeRows(field('bookings'), prev.bookings, cur.bookings, t))
  const groups: [string, unknown, unknown][] = [
    ['surcharge', [prev.surchargeScope, prev.eventSurchargeAmount], [cur.surchargeScope, cur.eventSurchargeAmount]],
    ['characterTypes', prev.selectedCharTypes, cur.selectedCharTypes],
    ['pageSections', prev.pageSections, cur.pageSections],
    ['formSections', prev.formSections, cur.formSections],
    ['requiredFields', prev.requiredFields, cur.requiredFields],
    ['moduleConfig', prev.moduleConfig, cur.moduleConfig],
  ]
  for (const [key, a, b] of groups)
    if (!same(a, b)) lines.push(t('admin.eventDetail.autosave.groupChanged', { label: field(key) }))
  if (lines.length > max) return [...lines.slice(0, max), t('admin.eventDetail.autosave.more', { count: lines.length - max })]
  return lines
}
