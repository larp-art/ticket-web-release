// Abstände zwischen benachbarten Plätzen: kürzeste Verbindung von Rand zu Rand.
import type { PlanShape, Point, SitePlanDoc } from './types'
import { bounds, closestOnSegment, dist, flatten, pointInPolygon, segmentsCross } from './geometry'

export interface Gap {
  /** Ids der beiden Formen */
  a: string
  b: string
  from: Point
  to: Point
  meters: number
  /** Die Flächen überschneiden sich (meters = 0) */
  overlap: boolean
}

type Relation =
  | { type: 'gap'; from: Point; to: Point; d: number }
  | { type: 'overlap'; at: Point }
  /** Eine Form liegt ganz in der anderen (Zimmer in der Hütte): kein Abstand */
  | { type: 'inside' }

// Formen sind unveränderlich (jede Änderung erzeugt neue Punktlisten): Beim Ziehen einer Form wird nur neu gerechnet, was sie
// betrifft.
const cache = new WeakMap<Point[], WeakMap<Point[], Relation>>()

function relation(a: Point[], b: Point[]): Relation {
  let inner = cache.get(a)
  if (!inner) cache.set(a, inner = new WeakMap())
  let r = inner.get(b)
  if (!r) inner.set(b, r = computeRelation(a, b))
  return r
}

function computeRelation(a: Point[], b: Point[]): Relation {
  const ba = bounds(a), bb = bounds(b)
  const size = Math.min(ba.x1 - ba.x0, ba.y1 - ba.y0, bb.x1 - bb.x0, bb.y1 - bb.y0)
  // Ab hier gilt es als Überschneidung, darunter als Berühren (z. B. Platz an Platz von Hand gezeichnet)
  const eps = Math.max(size * 0.01, 0.02)

  if (ba.x0 < bb.x1 && bb.x0 < ba.x1 && ba.y0 < bb.y1 && bb.y0 < ba.y1) {
    let at: Point | null = null
    for (let i = 0; i < a.length && !at; i++) {
      for (let j = 0; j < b.length; j++) {
        const a2 = a[(i + 1) % a.length], b2 = b[(j + 1) % b.length]
        if (segmentsCross(a[i], a2, b[j], b2)) { at = [(a[i][0] + a2[0] + b[j][0] + b2[0]) / 4, (a[i][1] + a2[1] + b[j][1] + b2[1]) / 4]; break }
      }
    }
    const deep = (pts: Point[], poly: Point[]) => pts.filter(p => pointInPolygon(p, poly) && edgeDistance(p, poly) > eps)
    const aIn = deep(a, b), bIn = deep(b, a)
    if (at) return { type: 'overlap', at: aIn[0] ?? bIn[0] ?? at }
    // Ohne Kreuzung der Umrisse: entweder liegt eine Form ganz in der anderen oder sie sind deckungsgleich oder getrennt
    if (aIn.length || bIn.length) return { type: 'inside' }
    if (pointInPolygon(middle(a), b) && pointInPolygon(middle(b), a)) return { type: 'overlap', at: middle(a) }
  }

  // Kürzeste Verbindung zweier Streckenzüge, die sich nicht kreuzen: ein Ende ist immer eine Ecke
  let bestSq = Infinity, from = a[0], to = b[0]
  const scan = (pts: Point[], poly: Point[], flip: boolean) => {
    const box = bounds(poly), n = poly.length
    for (const p of pts) {
      // Schon das Rechteck um die andere Form ist weiter weg als der bisher beste Abstand
      const ox = Math.max(0, box.x0 - p[0], p[0] - box.x1), oy = Math.max(0, box.y0 - p[1], p[1] - box.y1)
      if (ox * ox + oy * oy >= bestSq) continue
      // Wie closestOnSegment, aber ohne Zwischenobjekte (läuft bei vielen Formen millionenfach)
      for (let j = 0; j < n; j++) {
        const s = poly[j], e = poly[j + 1 === n ? 0 : j + 1]
        const dx = e[0] - s[0], dy = e[1] - s[1], L2 = dx * dx + dy * dy
        let t = L2 === 0 ? 0 : ((p[0] - s[0]) * dx + (p[1] - s[1]) * dy) / L2
        t = t < 0 ? 0 : t > 1 ? 1 : t
        const qx = s[0] + dx * t, qy = s[1] + dy * t, ex = p[0] - qx, ey = p[1] - qy, sq = ex * ex + ey * ey
        if (sq < bestSq) {
          bestSq = sq
          if (flip) { from = [qx, qy]; to = p } else { from = p; to = [qx, qy] }
        }
      }
    }
  }
  scan(a, b, false)
  scan(b, a, true)
  return { type: 'gap', from, to, d: Math.sqrt(bestSq) }
}

/**
 * Liegen sich zwei Kanten parallel gegenüber (oder aneinander), ist der Abstand auf ganzer Länge gleich klein und die Suche
 * bleibt an einer Ecke stehen. Dann gehört die Maßlinie in die Mitte dieses Stücks. Der Abstand selbst ändert sich nicht.
 */
function centerLine(a: Point[], b: Point[], r: Relation & { type: 'gap' }): { from: Point; to: Point } {
  let line = lineCache.get(r)
  if (!line) lineCache.set(r, line = computeCenterLine(a, b, r.from, r.to))
  return line
}
// Nur für angezeigte Abstände nötig, deshalb nicht schon in computeRelation (dort für jedes Paar)
const lineCache = new WeakMap<Relation, { from: Point; to: Point }>()

function computeCenterLine(a: Point[], b: Point[], from: Point, to: Point): { from: Point; to: Point } {
  const d = dist(from, to)
  // Gleich weit, bis auf die Rundung beim Speichern (0,01 Einheiten)
  const tol = 0.03
  let best = { from, to }, longest = 0
  const consider = (f: Point, t: Point) => {
    const length = dist(f, from)
    if (length <= longest || Math.abs(dist(f, t) - d) > tol) return
    const mf: Point = [(f[0] + from[0]) / 2, (f[1] + from[1]) / 2], mt: Point = [(t[0] + to[0]) / 2, (t[1] + to[1]) / 2]
    // Auch dazwischen müssen beide Enden auf dem Rand liegen, sonst sind es zwei getrennte, zufällig gleich weite Stellen
    if (Math.abs(dist(mf, mt) - d) > tol || edgeDistance(mf, a) > tol || edgeDistance(mt, b) > tol) return
    longest = length
    best = { from: mf, to: mt }
  }
  const nearest = (p: Point, poly: Point[]): Point => {
    let q = poly[0], min = Infinity
    for (let i = 0; i < poly.length; i++) {
      const c = closestOnSegment(p, poly[i], poly[(i + 1) % poly.length]), l = dist(p, c)
      if (l < min) { min = l; q = c }
    }
    return q
  }
  // Das Stück endet immer an einer Ecke einer der beiden Formen. Nur Ecken, die nah genug an der anderen Form liegen könnten
  const reach = d + tol
  for (const [pts, poly, flip] of [[a, b, false], [b, a, true]] as const) {
    const box = bounds(poly)
    for (const p of pts) {
      if (p[0] < box.x0 - reach || p[0] > box.x1 + reach || p[1] < box.y0 - reach || p[1] > box.y1 + reach) continue
      const q = nearest(p, poly)
      if (flip) consider(q, p)
      else consider(p, q)
    }
  }
  return best
}

const middle = (pts: Point[]): Point => {
  const b = bounds(pts)
  return [(b.x0 + b.x1) / 2, (b.y0 + b.y1) / 2]
}

function edgeDistance(p: Point, poly: Point[]): number {
  let d = Infinity
  for (let i = 0; i < poly.length; i++) d = Math.min(d, dist(p, closestOnSegment(p, poly[i], poly[(i + 1) % poly.length])))
  return d
}

/** Untere Schranke für den Abstand: Abstand der umschließenden Rechtecke */
function boxGap(a: Point[], b: Point[]): number {
  const p = bounds(a), q = bounds(b)
  return Math.hypot(Math.max(0, q.x0 - p.x1, p.x0 - q.x1), Math.max(0, q.y0 - p.y1, p.y0 - q.y1))
}

function crosses(from: Point, to: Point, poly: Point[]): boolean {
  const b = bounds(poly)
  if (Math.max(from[0], to[0]) < b.x0 || Math.min(from[0], to[0]) > b.x1 || Math.max(from[1], to[1]) < b.y0 || Math.min(from[1], to[1]) > b.y1) return false
  if (pointInPolygon([(from[0] + to[0]) / 2, (from[1] + to[1]) / 2], poly)) return true
  for (let i = 0; i < poly.length; i++) if (segmentsCross(from, to, poly[i], poly[(i + 1) % poly.length])) return true
  return false
}

/**
 * Abstände, die der Plan zeigt: je Form zur nächsten anderen (egal wie weit) und zu allen weiteren Nachbarn bis
 * neighborLimit, zwischen denen keine dritte Form liegt. Überschneidungen werden immer gemeldet.
 */
export function computeGaps(doc: Pick<SitePlanDoc, 'shapes' | 'unitsPerMeter' | 'neighborLimit'>): Gap[] {
  const upm = doc.unitsPerMeter
  if (!upm) return []
  const items = doc.shapes
    .filter((s): s is PlanShape => s.distances && s.kind !== 'way' && s.points.length >= 3)
    .map(s => ({ id: s.id, flat: flatten(s) }))
  const limit = doc.neighborLimit * upm
  const gaps = new Map<string, Gap>()
  const add = (i: number, j: number, r: Relation) => {
    const [x, y] = i < j ? [i, j] : [j, i], key = `${x}-${y}`
    if (gaps.has(key) || r.type === 'inside') return
    const ids = { a: items[x].id, b: items[y].id }
    if (r.type === 'overlap') { gaps.set(key, { ...ids, from: r.at, to: r.at, meters: 0, overlap: true }); return }
    // Steht in der Mitte etwas im Weg, bleibt die Linie an der gefundenen Stelle
    const center = centerLine(items[x].flat, items[y].flat, r)
    const { from, to } = blocked(center, x, y) ? r : center
    gaps.set(key, { ...ids, from, to, meters: r.d / upm, overlap: false })
  }
  const blocked = (l: { from: Point; to: Point }, i: number, j: number) =>
    items.some((o, k) => k !== i && k !== j && crosses(l.from, l.to, o.flat))
  const rel = (i: number, j: number) => i < j ? relation(items[i].flat, items[j].flat) : relation(items[j].flat, items[i].flat)

  for (let i = 0; i < items.length; i++) {
    const others = items
      .map((o, j) => ({ j, min: j === i ? Infinity : boxGap(items[i].flat, o.flat) }))
      .filter(o => o.j !== i)
      .sort((x, y) => x.min - y.min)
    let nearest = Infinity, nearestAt = -1
    for (const { j, min } of others) {
      // Alle weiteren sind noch weiter weg als der bisher nächste und außerhalb der Grenze
      if (min > Math.max(limit, nearest)) break
      const r = rel(i, j)
      if (r.type === 'inside') continue
      if (r.type === 'overlap') { add(i, j, r); nearest = 0; continue }
      if (r.d < nearest) { nearest = r.d; nearestAt = j }
      if (j > i && r.d <= limit && !blocked(r, i, j)) add(i, j, r)
    }
    if (nearestAt >= 0) add(i, nearestAt, rel(i, nearestAt))
  }
  return [...gaps.values()]
}
