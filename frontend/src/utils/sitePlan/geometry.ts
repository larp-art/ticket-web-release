// Geometrie der gezeichneten Pläne, alles in Planeinheiten. rdp, rectCorners, snapAngle, segDist und die Idee der
// Zeichenarten (Freihand, Linien, Rechteck, Ellipse) stammen aus der Kartenwerkstatt (larp-art-addons-kartenwerkstatt,
// storefront/src/kartenwerkstatt/engine.js). Anders als dort gehen weiche Kurven hier genau DURCH die Punkte: Ein gezogener
// Eckpunkt liegt immer auf dem Umriss, und Fläche und Abstände stimmen mit dem Bild überein.
import type { PlanShape, Point } from './types'
import { MAX_POINTS } from './types'

/** Bewusst ohne Math.hypot: Das ist um ein Vielfaches langsamer, und die Abstandssuche ruft dist millionenfach auf. */
export const dist = (a: Point, b: Point) => {
  const dx = a[0] - b[0], dy = a[1] - b[1]
  return Math.sqrt(dx * dx + dy * dy)
}
export const round2 = (p: Point): Point => [Math.round(p[0] * 100) / 100, Math.round(p[1] * 100) / 100]

/** Vereinfacht eine freie Linie (Ramer-Douglas-Peucker): Kein weggelassener Punkt lag weiter als eps daneben. */
export function rdp(pts: Point[], eps: number): Point[] {
  if (pts.length < 3) return pts
  const keep = new Uint8Array(pts.length)
  keep[0] = keep[pts.length - 1] = 1
  const stack: [number, number][] = [[0, pts.length - 1]]
  while (stack.length) {
    const [s, e] = stack.pop()!
    let far = 0, at = -1
    for (let i = s + 1; i < e; i++) {
      const d = segDist(pts[i], pts[s], pts[e])
      if (d > far) { far = d; at = i }
    }
    if (at >= 0 && far > eps) { keep[at] = 1; stack.push([s, at], [at, e]) }
  }
  return pts.filter((_, i) => keep[i])
}

/** Freihandlinie zu Eckpunkten: so genau wie eps, aber nie mehr Punkte, als der Server annimmt. */
export function simplifyFreehand(pts: Point[], closed: boolean, eps: number): Point[] {
  let src = pts
  // Geschlossen gezeichnet: Der letzte Punkt liegt meist fast auf dem ersten
  if (closed) while (src.length > 3 && dist(src[0], src[src.length - 1]) < eps * 2) src = src.slice(0, -1)
  // Bei geschlossenen Linien den Anfang mit anhängen, sonst hätte rdp keine sinnvolle Grundlinie. Die beiden Enden der
  // Grundlinie sind derselbe Punkt; segDist rechnet dann mit dem Abstand zu diesem Punkt.
  const run = (e: number) => closed ? rdp([...src, src[0]], e).slice(0, -1) : rdp(src, e)
  let e = eps, out = run(e)
  while (out.length > MAX_POINTS) { e *= 1.5; out = run(e) }
  return out.map(round2)
}

export const rectCorners = (a: Point, b: Point): Point[] => [[a[0], a[1]], [b[0], a[1]], [b[0], b[1]], [a[0], b[1]]]

/** 16 Punkte: Die Kurve hindurch weicht weniger als 0,1 % von der echten Ellipse ab. */
export function ellipsePoints(a: Point, b: Point, n = 16): Point[] {
  const cx = (a[0] + b[0]) / 2, cy = (a[1] + b[1]) / 2, rx = Math.abs(b[0] - a[0]) / 2, ry = Math.abs(b[1] - a[1]) / 2
  return Array.from({ length: n }, (_, k) => [cx + Math.cos(k / n * 2 * Math.PI) * rx, cy + Math.sin(k / n * 2 * Math.PI) * ry])
}

/** Richtung von a aus auf 15°-Schritte einrasten (Umschalttaste) */
export function snapAngle(a: Point, p: Point): Point {
  const L = dist(a, p), step = Math.PI / 12, ang = Math.round(Math.atan2(p[1] - a[1], p[0] - a[0]) / step) * step
  return [a[0] + Math.cos(ang) * L, a[1] + Math.sin(ang) * L]
}

/** Nächster Punkt zu p auf der Strecke a–b */
export function closestOnSegment(p: Point, a: Point, b: Point): Point {
  const dx = b[0] - a[0], dy = b[1] - a[1], L2 = dx * dx + dy * dy
  const t = L2 === 0 ? 0 : Math.max(0, Math.min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / L2))
  return [a[0] + dx * t, a[1] + dy * t]
}
export const segDist = (p: Point, a: Point, b: Point) => dist(p, closestOnSegment(p, a, b))

// ── Kurven ──────────────────────────────────────────────────────────────────

const isClosed = (s: Pick<PlanShape, 'kind'>) => s.kind !== 'way'

/** Steuerpunkte der Kurve von pts[i] zum nächsten Punkt (Catmull-Rom, als kubische Bézierkurve) */
function controls(pts: Point[], i: number, closed: boolean): [Point, Point, Point, Point] {
  const n = pts.length, at = (k: number) => closed ? pts[(k + n) % n] : pts[Math.max(0, Math.min(n - 1, k))]
  const p0 = at(i - 1), p1 = at(i), p2 = at(i + 1), p3 = at(i + 2)
  // Steuerpunkte auf ein Drittel der Kantenlänge begrenzen, sonst schlagen Kurven bei ungleich langen Kanten Schlaufen
  const L = dist(p1, p2)
  const arm = (from: Point, to: Point): Point => {
    const v: Point = [(to[0] - from[0]) / 6, (to[1] - from[1]) / 6], l = Math.hypot(v[0], v[1]), max = L * 0.4
    return l > max && l > 0 ? [v[0] * max / l, v[1] * max / l] : v
  }
  const a = arm(p0, p2), b = arm(p1, p3)
  return [p1, [p1[0] + a[0], p1[1] + a[1]], [p2[0] - b[0], p2[1] - b[1]], p2]
}

const fmt = (v: number) => Math.round(v * 100) / 100

/** SVG-Pfad des Umrisses (Flächen) bzw. der Mittellinie (Wege) */
export function shapePath(s: Pick<PlanShape, 'kind' | 'points' | 'curved'>): string {
  const { points: pts } = s, closed = isClosed(s)
  if (pts.length < 2) return ''
  let d = `M${fmt(pts[0][0])} ${fmt(pts[0][1])}`
  const edges = closed ? pts.length : pts.length - 1
  for (let i = 0; i < edges; i++) {
    const [, c1, c2, p] = s.curved && pts.length > 2 ? controls(pts, i, closed) : [pts[i], pts[i], pts[i], pts[(i + 1) % pts.length]]
    d += s.curved && pts.length > 2
      ? `C${fmt(c1[0])} ${fmt(c1[1])} ${fmt(c2[0])} ${fmt(c2[1])} ${fmt(p[0])} ${fmt(p[1])}`
      : `L${fmt(p[0])} ${fmt(p[1])}`
  }
  return closed ? d + 'Z' : d
}

const flatCache = new WeakMap<Point[], { curved: boolean; closed: boolean; flat: Point[] }>()

/** Umriss bzw. Mittellinie als Streckenzug; Grundlage für Fläche, Länge, Abstand und Treffertest. */
export function flatten(s: Pick<PlanShape, 'kind' | 'points' | 'curved'>, steps = 12): Point[] {
  const { points: pts } = s, closed = isClosed(s), curved = s.curved && pts.length > 2
  if (!curved) return pts
  const hit = flatCache.get(pts)
  if (hit && hit.curved === curved && hit.closed === closed && steps === 12) return hit.flat
  const flat: Point[] = []
  const edges = closed ? pts.length : pts.length - 1
  for (let i = 0; i < edges; i++) {
    const [a, b, c, d] = controls(pts, i, closed)
    for (let k = 0; k < steps; k++) {
      const t = k / steps, u = 1 - t
      const w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t
      flat.push([w0 * a[0] + w1 * b[0] + w2 * c[0] + w3 * d[0], w0 * a[1] + w1 * b[1] + w2 * c[1] + w3 * d[1]])
    }
  }
  if (!closed) flat.push(pts[pts.length - 1])
  if (steps === 12) flatCache.set(pts, { curved, closed, flat })
  return flat
}

// ── Maße ────────────────────────────────────────────────────────────────────

/** Fläche eines geschlossenen Streckenzugs. Überkreuzt er sich selbst, heben sich Teile auf (siehe selfIntersects). */
export function polygonArea(pts: Point[]): number {
  let sum = 0
  for (let i = 0; i < pts.length; i++) {
    const a = pts[i], b = pts[(i + 1) % pts.length]
    sum += a[0] * b[1] - b[0] * a[1]
  }
  return Math.abs(sum) / 2
}

export function lineLength(pts: Point[], closed: boolean): number {
  let sum = 0
  for (let i = 1; i < pts.length; i++) sum += dist(pts[i - 1], pts[i])
  return closed && pts.length > 1 ? sum + dist(pts[pts.length - 1], pts[0]) : sum
}

/** Fläche in m², ohne Maßstab null. Wege: Länge × Breite. */
export function areaM2(s: PlanShape, unitsPerMeter: number | null): number | null {
  if (!unitsPerMeter) return null
  return s.kind === 'way' ? lengthM(s, unitsPerMeter)! * (s.width ?? 0) : polygonArea(flatten(s)) / (unitsPerMeter * unitsPerMeter)
}

/** Umfang (Flächen) bzw. Länge (Wege) in Metern, ohne Maßstab null */
export function lengthM(s: PlanShape, unitsPerMeter: number | null): number | null {
  return unitsPerMeter ? lineLength(flatten(s), isClosed(s)) / unitsPerMeter : null
}

export interface Box { x0: number; y0: number; x1: number; y1: number }

const boxCache = new WeakMap<Point[], Box>()
export function bounds(pts: Point[]): Box {
  let b = boxCache.get(pts)
  if (!b) {
    b = { x0: Infinity, y0: Infinity, x1: -Infinity, y1: -Infinity }
    for (const [x, y] of pts) { b.x0 = Math.min(b.x0, x); b.y0 = Math.min(b.y0, y); b.x1 = Math.max(b.x1, x); b.y1 = Math.max(b.y1, y) }
    boxCache.set(pts, b)
  }
  return b
}

export function pointInPolygon([x, y]: Point, poly: Point[]): boolean {
  let inside = false
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const [xi, yi] = poly[i], [xj, yj] = poly[j]
    if ((yi > y) !== (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside
  }
  return inside
}

const cross = (o: Point, a: Point, b: Point) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

/** Kreuzen sich zwei Strecken wirklich? Berühren (gemeinsame Ecke, aufeinanderliegende Kanten) zählt nicht. */
export function segmentsCross(a: Point, b: Point, c: Point, d: Point): boolean {
  // Toleranz relativ zur Kantenlänge, damit Rundungen beim Speichern (0,01) nicht als Kreuzung gelten
  const tolAB = dist(a, b) * 0.02, tolCD = dist(c, d) * 0.02
  const s1 = cross(a, b, c), s2 = cross(a, b, d), s3 = cross(c, d, a), s4 = cross(c, d, b)
  return ((s1 > tolAB && s2 < -tolAB) || (s1 < -tolAB && s2 > tolAB)) && ((s3 > tolCD && s4 < -tolCD) || (s3 < -tolCD && s4 > tolCD))
}

const crossCache = new WeakMap<Point[], boolean>()
/** Überkreuzt sich der Umriss selbst? Dann stimmt die Fläche nicht. */
export function selfIntersects(flat: Point[]): boolean {
  const known = crossCache.get(flat)
  if (known !== undefined) return known
  const n = flat.length
  let hit = false
  for (let i = 0; i < n && !hit; i++) {
    for (let j = i + 2; j < n; j++) {
      if (i === 0 && j === n - 1) continue
      if (segmentsCross(flat[i], flat[i + 1], flat[j], flat[(j + 1) % n])) { hit = true; break }
    }
  }
  crossCache.set(flat, hit)
  return hit
}

const labelCache = new WeakMap<Point[], { at: Point; radius: number }>()
/**
 * Beste Stelle für die Beschriftung: der Punkt im Inneren mit dem größten Abstand zum Rand (wie "polylabel" von Mapbox). Der
 * Schwerpunkt läge bei einem U oder L außerhalb der Form. radius = dieser Abstand, also wie viel Platz dort ist.
 */
export function labelPoint(flat: Point[]): { at: Point; radius: number } {
  const known = labelCache.get(flat)
  if (known) return known
  const b = bounds(flat), w = b.x1 - b.x0, h = b.y1 - b.y0, size = Math.min(w, h)
  const score = (p: Point) => {
    let d = Infinity
    for (let i = 0; i < flat.length; i++) d = Math.min(d, segDist(p, flat[i], flat[(i + 1) % flat.length]))
    return pointInPolygon(p, flat) ? d : -d
  }
  const center: Point = [(b.x0 + b.x1) / 2, (b.y0 + b.y1) / 2]
  let best = { at: center, radius: score(center) }
  if (size > 0) {
    let cells: { c: Point; h: number; d: number }[] = []
    const cell = (c: Point, half: number) => {
      const d = score(c)
      if (d > best.radius) best = { at: c, radius: d }
      cells.push({ c, h: half, d })
    }
    for (let x = b.x0; x < b.x1; x += size) for (let y = b.y0; y < b.y1; y += size) cell([x + size / 2, y + size / 2], size / 2)
    const precision = size / 50
    for (let round = 0; round < 400 && cells.length; round++) {
      let k = 0
      for (let i = 1; i < cells.length; i++) if (cells[i].d + cells[i].h * Math.SQRT2 > cells[k].d + cells[k].h * Math.SQRT2) k = i
      const top = cells[k]
      cells = cells.filter((c, i) => i !== k && c.d + c.h * Math.SQRT2 > best.radius + precision)
      if (top.d + top.h * Math.SQRT2 <= best.radius + precision) break
      const q = top.h / 2
      for (const dx of [-q, q]) for (const dy of [-q, q]) cell([top.c[0] + dx, top.c[1] + dy], q)
    }
  }
  const result = { at: best.at, radius: Math.max(0, best.radius) }
  labelCache.set(flat, result)
  return result
}

/** Punkt auf halber Strecke eines Weges und die Richtung dort (Grad, immer lesbar von links nach rechts) */
export function middleOfLine(pts: Point[]): { at: Point; angle: number } {
  let rest = lineLength(pts, false) / 2
  for (let i = 1; i < pts.length; i++) {
    const L = dist(pts[i - 1], pts[i])
    if (L > 0 && (rest <= L || i === pts.length - 1)) {
      const t = Math.min(1, rest / L), a = pts[i - 1], b = pts[i]
      let angle = Math.atan2(b[1] - a[1], b[0] - a[0]) * 180 / Math.PI
      if (angle > 90) angle -= 180
      if (angle <= -90) angle += 180
      return { at: [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t], angle }
    }
    rest -= L
  }
  return { at: pts[0], angle: 0 }
}

// ── Verschieben, drehen, Größe ──────────────────────────────────────────────

const rad = (deg: number) => deg * Math.PI / 180
const rotatePoint = (p: Point, c: Point, deg: number): Point => {
  const cos = Math.cos(rad(deg)), sin = Math.sin(rad(deg)), x = p[0] - c[0], y = p[1] - c[1]
  return [c[0] + x * cos - y * sin, c[1] + x * sin + y * cos]
}

export const normalizeAngle = (deg: number) => {
  const a = ((deg % 360) + 360) % 360
  return Math.round((a > 180 ? a - 360 : a) * 10) / 10
}

export const translateShape = (s: PlanShape, dx: number, dy: number): PlanShape =>
  ({ ...s, points: s.points.map(p => round2([p[0] + dx, p[1] + dy])) })

/** Rahmen in der eigenen Ausrichtung der Form: Mitte, Länge und Breite in Planeinheiten */
export function localFrame(s: PlanShape): { center: Point; w: number; h: number } {
  const flat = flatten(s)
  const b = bounds(s.angle ? flat.map(p => rotatePoint(p, [0, 0], -s.angle)) : flat)
  return { center: rotatePoint([(b.x0 + b.x1) / 2, (b.y0 + b.y1) / 2], [0, 0], s.angle), w: b.x1 - b.x0, h: b.y1 - b.y0 }
}

export function rotateShape(s: PlanShape, deg: number, center = localFrame(s).center): PlanShape {
  return { ...s, points: s.points.map(p => round2(rotatePoint(p, center, deg))), angle: normalizeAngle(s.angle + deg) }
}

/** Länge und Breite setzen (Planeinheiten, entlang der eigenen Ausrichtung); die Mitte bleibt, wo sie ist. */
export function resizeShape(s: PlanShape, w: number, h: number): PlanShape {
  const f = localFrame(s)
  const sx = f.w > 0 ? w / f.w : 1, sy = f.h > 0 ? h / f.h : 1
  return {
    ...s,
    points: s.points.map(p => {
      const [x, y] = rotatePoint(p, f.center, -s.angle)
      return round2(rotatePoint([f.center[0] + (x - f.center[0]) * sx, f.center[1] + (y - f.center[1]) * sy], f.center, s.angle))
    }),
  }
}

/** Griff am Rahmen bei „Form beibehalten“, in der eigenen Ausrichtung der Form: x -1/0/1 = links/Mitte/rechts, y -1/0/1 =
 * oben/Mitte/unten. Ecken ändern Länge und Breite, Kantenmitten schieben nur diese Kante parallel. */
export type FrameHandle = [-1 | 0 | 1, -1 | 0 | 1]

export const FRAME_HANDLES: FrameHandle[] = [[-1, -1], [0, -1], [1, -1], [1, 0], [1, 1], [0, 1], [-1, 1], [-1, 0]]

/** Lage eines Griffs auf dem (gedrehten) Rahmen */
export function framePoint(f: { center: Point; w: number; h: number }, angle: number, [hx, hy]: FrameHandle): Point {
  return rotatePoint([f.center[0] + hx * f.w / 2, f.center[1] + hy * f.h / 2], f.center, angle)
}

/**
 * Größe über einen Griff am Rahmen ändern, wie bei einem Textfeld: Die gegenüberliegende Seite bleibt stehen, die Kanten
 * verschieben sich parallel, die Silhouette bleibt gleich (nur gestreckt). p = Ziel des Griffs in Planeinheiten.
 * keepRatio (nur Ecken): Seitenverhältnis bleibt. min: kleinste Länge bzw. Breite.
 */
export function resizeByHandle(s: PlanShape, frame: { center: Point; w: number; h: number }, handle: FrameHandle, p: Point,
  keepRatio = false, min = 1): PlanShape {
  const [hx, hy] = handle, c = frame.center
  const [lx, ly] = rotatePoint(p, c, -s.angle)
  const x0 = c[0] - frame.w / 2, x1 = c[0] + frame.w / 2, y0 = c[1] - frame.h / 2, y1 = c[1] + frame.h / 2
  let nx0 = x0, nx1 = x1, ny0 = y0, ny1 = y1
  if (hx === 1) nx1 = Math.max(x0 + min, lx)
  if (hx === -1) nx0 = Math.min(x1 - min, lx)
  if (hy === 1) ny1 = Math.max(y0 + min, ly)
  if (hy === -1) ny0 = Math.min(y1 - min, ly)
  let sx = frame.w > 0 ? (nx1 - nx0) / frame.w : 1, sy = frame.h > 0 ? (ny1 - ny0) / frame.h : 1
  if (keepRatio && hx !== 0 && hy !== 0) {
    const k = Math.max(sx, sy)
    sx = sy = k
    if (hx === 1) nx1 = nx0 + frame.w * k; else nx0 = nx1 - frame.w * k
    if (hy === 1) ny1 = ny0 + frame.h * k; else ny0 = ny1 - frame.h * k
  }
  // Fester Bezug: die gegenüberliegende Seite (bei einer Kantenmitte in der anderen Achse die Mitte)
  const ax = hx === 1 ? x0 : hx === -1 ? x1 : c[0], bx = hx === 1 ? nx0 : hx === -1 ? nx1 : c[0]
  const ay = hy === 1 ? y0 : hy === -1 ? y1 : c[1], by = hy === 1 ? ny0 : hy === -1 ? ny1 : c[1]
  return {
    ...s,
    points: s.points.map(q => {
      const [x, y] = rotatePoint(q, c, -s.angle)
      return round2(rotatePoint([bx + (x - ax) * sx, by + (y - ay) * sy], c, s.angle))
    }),
  }
}

/** Trifft der Punkt die Form? tolerance (Planeinheiten) hilft bei schmalen Wegen. */
export function hitShape(s: PlanShape, p: Point, unitsPerMeter: number | null, tolerance = 0): boolean {
  const flat = flatten(s)
  if (s.kind !== 'way') return pointInPolygon(p, flat)
  const half = Math.max((s.width ?? 0) * (unitsPerMeter ?? 0) / 2, tolerance)
  for (let i = 1; i < flat.length; i++) if (segDist(p, flat[i - 1], flat[i]) <= half) return true
  return false
}
