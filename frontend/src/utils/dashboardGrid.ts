// Raster der Dashboard-Kacheln wie auf einem Handy-Startbildschirm: jede Kachel hat einen festen Platz (Spalte x, Zeile y, ab 0),
// Lücken sind erlaubt. Zwei Raster: breit (8 Spalten) und Handy (4 Spalten). Die Anordnung legt ein Admin fest
// (PUT /api/admin/dashboard/layout, geprüft von DashboardLayouts im Backend), sie gilt für alle. Reine Funktionen, getestet in
// scripts/dashboardGrid.test.mjs.

export interface TilePos { x: number; y: number }
export type TilePositions = Record<string, TilePos>

export interface DashboardLayout {
  /** null = Vorgabe (Reihenfolge des Codes) */
  wide?: TilePositions | null
  /** null = aus der breiten Anordnung abgeleitet (gleiche Reihenfolge, Zeile für Zeile) */
  narrow?: TilePositions | null
  tiles?: Record<string, { background?: string | null }> | null
  /** Hintergrund aller Kacheln ohne eigene Farbe; null = Fläche des Farbschemas */
  background?: string | null
}

export type GridView = 'wide' | 'narrow'
export const WIDE_COLUMNS = 8
export const NARROW_COLUMNS = 4
export const MAX_ROWS = 40
export const columnsOf = (view: GridView) => view === 'wide' ? WIDE_COLUMNS : NARROW_COLUMNS

const cell = (p: TilePos) => `${p.x},${p.y}`
const inGrid = (p: TilePos | undefined, columns: number): p is TilePos =>
  !!p && Number.isInteger(p.x) && Number.isInteger(p.y) && p.x >= 0 && p.x < columns && p.y >= 0 && p.y < MAX_ROWS

/** Schlüssel nach ihrem Platz in einer anderen Anordnung (Zeile für Zeile); ohne Platz in der Reihenfolge des Aufrufs dahinter. */
export function orderByPositions(keys: string[], source?: TilePositions | null): string[] {
  if (!source) return [...keys]
  const index = new Map(keys.map((k, i) => [k, i]))
  return [...keys].sort((a, b) => {
    const pa = source[a], pb = source[b]
    if (pa && pb) return pa.y - pb.y || pa.x - pb.x
    if (pa) return -1
    if (pb) return 1
    return index.get(a)! - index.get(b)!
  })
}

/**
 * Plätze der sichtbaren Kacheln. Gespeicherte Plätze gelten, solange sie im Raster liegen und frei sind; alle anderen Kacheln
 * kommen in ihrer Reihenfolge auf die erste freie Stelle. Ohne gespeicherte Anordnung bestimmt `orderSource` die Reihenfolge
 * (für das Handy-Raster: die breite Anordnung).
 */
export function placeTiles(keys: string[], saved: TilePositions | null | undefined, columns: number,
  orderSource?: TilePositions | null): TilePositions {
  const ordered = saved ? keys : orderByPositions(keys, orderSource)
  const result: TilePositions = {}
  const taken = new Set<string>()
  for (const key of ordered) {
    const p = saved?.[key]
    if (inGrid(p, columns) && !taken.has(cell(p))) {
      result[key] = { x: p.x, y: p.y }
      taken.add(cell(p))
    }
  }
  let next = 0
  for (const key of ordered) {
    if (result[key]) continue
    while (taken.has(cell({ x: next % columns, y: Math.floor(next / columns) }))) next++
    const p = { x: next % columns, y: Math.floor(next / columns) }
    if (p.y >= MAX_ROWS) break
    result[key] = p
    taken.add(cell(p))
  }
  return result
}

/** Kachel auf einen Platz setzen; steht dort schon eine, tauschen beide die Plätze (wie auf dem Handy). */
export function moveTile(positions: TilePositions, key: string, target: TilePos): TilePositions {
  const from = positions[key]
  if (!from || (from.x === target.x && from.y === target.y)) return positions
  const next: TilePositions = { ...positions, [key]: { x: target.x, y: target.y } }
  const other = Object.keys(positions).find(k => k !== key && positions[k].x === target.x && positions[k].y === target.y)
  if (other) next[other] = { x: from.x, y: from.y }
  return next
}

/** Nächster Platz in Pfeilrichtung, im Raster begrenzt (für die Tastatur). */
export function stepFrom(p: TilePos, direction: 'left' | 'right' | 'up' | 'down', columns: number, rows: number): TilePos {
  const x = direction === 'left' ? p.x - 1 : direction === 'right' ? p.x + 1 : p.x
  const y = direction === 'up' ? p.y - 1 : direction === 'down' ? p.y + 1 : p.y
  return { x: Math.min(columns - 1, Math.max(0, x)), y: Math.min(Math.min(rows, MAX_ROWS) - 1, Math.max(0, y)) }
}

/** Ganz leere Zeilen fallen weg — wer nicht alle Kacheln sieht, bekommt keine leeren Streifen. Lücken in einer Zeile bleiben. */
export function compactRows(positions: TilePositions): TilePositions {
  const rows = [...new Set(Object.values(positions).map(p => p.y))].sort((a, b) => a - b)
  const map = new Map(rows.map((y, i) => [y, i]))
  return Object.fromEntries(Object.entries(positions).map(([k, p]) => [k, { x: p.x, y: map.get(p.y)! }]))
}

export const rowCount = (positions: TilePositions) =>
  Object.values(positions).reduce((max, p) => Math.max(max, p.y + 1), 0)

/** Platz unter dem Zeiger: Raster ab (left, top), Spaltenbreite aus der Gesamtbreite, feste Zeilenhöhe, gleicher Abstand. */
export function cellAt(point: { x: number; y: number }, grid: { left: number; top: number; width: number },
  columns: number, rows: number, rowHeight: number, gap: number): TilePos {
  const colWidth = (grid.width - gap * (columns - 1)) / columns
  const x = Math.floor((point.x - grid.left + gap / 2) / (colWidth + gap))
  const y = Math.floor((point.y - grid.top + gap / 2) / (rowHeight + gap))
  return { x: Math.min(columns - 1, Math.max(0, x)), y: Math.min(rows - 1, Math.max(0, y)) }
}

/**
 * Zum Speichern: Plätze der sichtbaren Kacheln, dazu gespeicherte Plätze von Kacheln, die gerade nicht zu sehen sind (z. B. ein
 * Addon, dessen Abruf fehlschlug) — aber nur, wenn ihr Platz frei geblieben ist.
 */
export function mergeHidden(visible: TilePositions, saved: TilePositions | null | undefined): TilePositions {
  const result = { ...visible }
  const taken = new Set(Object.values(visible).map(cell))
  for (const [key, p] of Object.entries(saved ?? {})) {
    if (key in result || taken.has(cell(p))) continue
    result[key] = p
    taken.add(cell(p))
  }
  return result
}

export const isColor = (v: unknown): v is string => typeof v === 'string' && /^#[0-9a-f]{6}$/i.test(v)

/** Schrift- und Iconfarbe für einen Hintergrund (#rrggbb): die mit dem höheren Kontrast, Schwarz oder Weiß (WCAG-Luminanz). */
export function textColorFor(background: string): string {
  const [r, g, b] = [1, 3, 5].map(i => parseInt(background.slice(i, i + 2), 16) / 255)
    .map(c => c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4)
  const l = 0.2126 * r + 0.7152 * g + 0.0722 * b
  return (l + 0.05) / 0.05 >= 1.05 / (l + 0.05) ? '#111111' : '#ffffff'
}

/** Hintergrund einer Kachel: eigene Farbe, sonst die für alle, sonst null (Fläche des Farbschemas). */
export function backgroundOf(layout: DashboardLayout | null | undefined, key: string): string | null {
  const own = layout?.tiles?.[key]?.background
  if (isColor(own)) return own
  return isColor(layout?.background) ? layout!.background! : null
}
