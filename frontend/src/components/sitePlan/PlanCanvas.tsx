import { useCallback, useEffect, useImperativeHandle, useMemo, useRef, useState, type Ref } from 'react'
import type { CampGroup } from '../../types/campGroups'
import {
  areaM2, closestOnSegment, dist, ellipsePoints, flatten, FRAME_HANDLES, framePoint, lengthM, localFrame, normalizeAngle, polygonArea,
  rectCorners, resizeByHandle, rotateShape, round2, shapePath, simplifyFreehand, snapAngle, translateShape, type FrameHandle,
} from '../../utils/sitePlan/geometry'
import { MAX_POINTS, type PlanShape, type Point, type ShapeKind, type SitePlanDoc } from '../../utils/sitePlan/types'
import { PlanImage } from './PlanImage'
import { PlanLayer, usePlanFormat } from './PlanLayer'

export type Tool = 'select' | 'draw' | 'scale' | 'measure'
export type DrawForm = 'rect' | 'ellipse' | 'poly' | 'free'

export interface PlanCanvasHandle {
  zoomBy: (factor: number) => void
  fit: () => void
  /** Angefangene Linie beenden (Enter), letzten Punkt zurücknehmen oder verwerfen; true = es war etwas zu tun */
  finishDraft: () => boolean
  undoDraftPoint: () => boolean
  cancelDraft: () => boolean
}

interface Draft { form: DrawForm | 'line'; points: Point[]; cursor: Point | null }

type Drag =
  | { type: 'pan'; x: number; y: number; view: View }
  | { type: 'move'; start: Point; orig: PlanShape; moved: boolean }
  | { type: 'vertex'; index: number; orig: PlanShape; moved: boolean }
  | { type: 'rotate'; start: Point; center: Point; orig: PlanShape }
  | { type: 'resize'; handle: FrameHandle; frame: ReturnType<typeof localFrame>; orig: PlanShape; moved: boolean }
  | { type: 'draw' }

interface View { x: number; y: number; z: number }

interface Props {
  doc: SitePlanDoc
  imageUrl?: string | null
  camps: Map<string, CampGroup>
  tool: Tool
  kind: ShapeKind
  form: DrawForm
  snap: boolean
  selectedId: string | null
  onSelect: (id: string | null) => void
  /** Geänderte Form (ein Schritt zum Rückgängigmachen) */
  onChange: (s: PlanShape) => void
  /** Fertig gezeichnete Punkte; keepShape: als Rechteck oder Ellipse gezeichnet (Form beibehalten vorbelegt) */
  onDrawn: (points: Point[], curved: boolean, keepShape: boolean) => void
  /** Gezogene Linie der Werkzeuge Maßstab und Messen, in Planeinheiten; null = verworfen */
  onLine: (line: [Point, Point] | null) => void
  line: [Point, Point] | null
  /** Ebene über den Formen, ohne Bedienung (Detailplan eines Addons), in Planeinheiten */
  overlay?: React.ReactNode
  ref?: Ref<PlanCanvasHandle>
}

const ACCENT = '#1d6cff'
const ZMIN = 0.02, ZMAX = 40

/** Zeichenfläche des Plan-Editors: Ansicht, Zeichnen, Auswählen, Eckpunkte, Verschieben und Drehen. */
export function PlanCanvas({ doc, imageUrl, camps, tool, kind, form, snap, selectedId, onSelect, onChange, onDrawn, onLine, line, overlay, ref }: Props) {
  const format = usePlanFormat()
  const svgRef = useRef<SVGSVGElement>(null)
  const [view, setView] = useState<View | null>(null)
  const [draft, setDraft] = useState<Draft | null>(null)
  // Form, die gerade gezogen wird: erst beim Loslassen geht sie an die Seite (und damit in den Verlauf)
  const [live, setLive] = useState<PlanShape | null>(null)
  const [space, setSpace] = useState(false)
  const drag = useRef<Drag | null>(null)
  const lastVertexClick = useRef<{ id: string; index: number; time: number } | null>(null)
  // Finger auf dem Plan: Zwei verschieben und zoomen die Ansicht
  const touches = useRef(new Map<number, { x: number; y: number }>())
  const pinch = useRef<{ d: number; cx: number; cy: number; view: View } | null>(null)
  const upm = doc.unitsPerMeter
  const z = view?.z ?? 1, px = 1 / z

  const shown = useMemo(() => live ? { ...doc, shapes: doc.shapes.map(s => s.id === live.id ? live : s) } : doc, [doc, live])
  const selected = shown.shapes.find(s => s.id === selectedId) ?? null

  // ── Ansicht ────────────────────────────────────────────────────────────

  const fit = useCallback(() => {
    const box = svgRef.current?.getBoundingClientRect()
    if (!box || box.width === 0) return
    const nz = Math.min((box.width - 40) / doc.width, (box.height - 40) / doc.height)
    setView({ z: nz, x: (box.width - doc.width * nz) / 2, y: (box.height - doc.height * nz) / 2 })
  }, [doc.width, doc.height])
  useEffect(() => { fit() }, [fit])

  const zoomAt = useCallback((factor: number, sx: number, sy: number) => {
    setView(v => {
      if (!v) return v
      const nz = Math.min(ZMAX, Math.max(ZMIN, v.z * factor)), k = nz / v.z
      return { z: nz, x: sx - (sx - v.x) * k, y: sy - (sy - v.y) * k }
    })
  }, [])

  useEffect(() => {
    const svg = svgRef.current
    if (!svg) return
    // React hängt wheel passiv ein, preventDefault ginge dort nicht
    const onWheel = (e: WheelEvent) => {
      e.preventDefault()
      const box = svg.getBoundingClientRect()
      zoomAt(Math.exp(-e.deltaY * (e.deltaMode === 1 ? 0.05 : 0.0015)), e.clientX - box.left, e.clientY - box.top)
    }
    svg.addEventListener('wheel', onWheel, { passive: false })
    return () => svg.removeEventListener('wheel', onWheel)
  }, [zoomAt])

  useEffect(() => {
    const isField = (t: EventTarget | null) => t instanceof HTMLElement && !!t.closest('input, select, textarea, button, a')
    const down = (e: KeyboardEvent) => { if (e.code === 'Space' && !isField(e.target)) { e.preventDefault(); setSpace(true) } }
    const up = (e: KeyboardEvent) => { if (e.code === 'Space') setSpace(false) }
    const blur = () => setSpace(false)
    window.addEventListener('keydown', down)
    window.addEventListener('keyup', up)
    window.addEventListener('blur', blur)
    return () => { window.removeEventListener('keydown', down); window.removeEventListener('keyup', up); window.removeEventListener('blur', blur) }
  }, [])

  // Werkzeugwechsel verwirft Angefangenes
  useEffect(() => { setDraft(null); setLive(null); drag.current = null }, [tool, kind, form])

  const toPlan = (e: { clientX: number; clientY: number }): Point => {
    const box = svgRef.current!.getBoundingClientRect()
    return [(e.clientX - box.left - (view?.x ?? 0)) * px, (e.clientY - box.top - (view?.y ?? 0)) * px]
  }

  // ── Einrasten ──────────────────────────────────────────────────────────

  /** An Ecken und Kanten anderer Flächen (Platz an Platz), sonst am eingeblendeten Raster. Alt schaltet es ab. */
  const snapPoint = (p: Point, alt: boolean, exceptId?: string): Point => {
    if (!snap || alt) return p
    let corner: Point | null = null, cd = 9 * px
    let edge: Point | null = null, ed = 7 * px
    for (const s of doc.shapes) {
      if (s.id === exceptId || s.kind === 'way') continue
      for (const q of s.points) { const d = dist(p, q); if (d < cd) { cd = d; corner = q } }
      const flat = flatten(s)
      for (let i = 0; i < flat.length; i++) {
        const q = closestOnSegment(p, flat[i], flat[(i + 1) % flat.length]), d = dist(p, q)
        if (d < ed) { ed = d; edge = q }
      }
    }
    if (corner ?? edge) return (corner ?? edge)!
    return snapGrid(p)
  }
  const snapGrid = (p: Point): Point => {
    if (!snap || !doc.show.grid || !upm) return p
    const step = doc.gridStep * upm
    return [Math.round(p[0] / step) * step, Math.round(p[1] / step) * step]
  }

  // ── Zeichnen ───────────────────────────────────────────────────────────

  const closed = kind !== 'way'
  // Rechteck und Ellipse gibt es nur für Flächen
  const activeForm: DrawForm = closed || form === 'free' ? form : 'poly'

  const draftShape = (d: Draft): Pick<PlanShape, 'kind' | 'points' | 'curved'> | null => {
    if (d.form === 'line') return null
    if (d.form === 'rect' || d.form === 'ellipse') {
      if (!d.cursor) return null
      return { kind, curved: d.form === 'ellipse', points: d.form === 'rect' ? rectCorners(d.points[0], d.cursor) : ellipsePoints(d.points[0], d.cursor) }
    }
    return { kind, curved: false, points: d.form === 'poly' && d.cursor ? [...d.points, d.cursor] : d.points }
  }

  const complete = (d: Draft) => {
    setDraft(null)
    let points: Point[], curved = false
    if (d.form === 'rect' || d.form === 'ellipse') {
      if (!d.cursor || Math.abs(d.cursor[0] - d.points[0][0]) < 4 * px || Math.abs(d.cursor[1] - d.points[0][1]) < 4 * px) return
      points = d.form === 'rect' ? rectCorners(d.points[0], d.cursor) : ellipsePoints(d.points[0], d.cursor)
      curved = d.form === 'ellipse'
    } else if (d.form === 'free') {
      points = simplifyFreehand(d.points, closed, 2.5 * px)
      curved = true
    } else {
      points = d.points
    }
    points = points.map(round2)
    if (points.length < (closed ? 3 : 2)) return
    if (closed && polygonArea(points) < 30 * px * px) return
    onDrawn(points, curved, d.form === 'rect' || d.form === 'ellipse')
  }

  useImperativeHandle(ref, () => ({
    zoomBy: f => { const box = svgRef.current!.getBoundingClientRect(); zoomAt(f, box.width / 2, box.height / 2) },
    fit,
    finishDraft: () => {
      if (draft?.form !== 'poly') return false
      complete(draft)
      return true
    },
    undoDraftPoint: () => {
      if (draft?.form !== 'poly') return false
      setDraft(draft.points.length > 1 ? { ...draft, points: draft.points.slice(0, -1) } : null)
      return true
    },
    cancelDraft: () => {
      if (!draft && !live) return false
      setDraft(null)
      setLive(null)
      drag.current = null
      return true
    },
  }))

  // ── Maus, Stift, Finger ────────────────────────────────────────────────

  const begin = (e: React.PointerEvent, d: Drag) => {
    svgRef.current!.setPointerCapture(e.pointerId)
    drag.current = d
  }

  /** Vor allen Formen und Anfassern: Der zweite Finger beginnt das Zoomen, was der erste angefangen hat, zählt nicht */
  const onTouchDownCapture = (e: React.PointerEvent) => {
    if (e.pointerType !== 'touch' || !view) return
    const box = svgRef.current!.getBoundingClientRect()
    touches.current.set(e.pointerId, { x: e.clientX - box.left, y: e.clientY - box.top })
    if (touches.current.size !== 2) return
    e.stopPropagation()
    const [a, b] = [...touches.current.values()]
    drag.current = null
    setLive(null)
    if (draft && draft.form !== 'poly') setDraft(null)
    pinch.current = { d: Math.hypot(a.x - b.x, a.y - b.y) || 1, cx: (a.x + b.x) / 2, cy: (a.y + b.y) / 2, view }
  }

  const onPointerDown = (e: React.PointerEvent) => {
    if (drag.current || pinch.current || !view) return
    if (e.button === 1 || (e.button === 0 && space)) {
      e.preventDefault()
      begin(e, { type: 'pan', x: e.clientX, y: e.clientY, view })
      return
    }
    if (e.button !== 0) return
    const raw = toPlan(e)

    if (tool === 'select') {
      // Formen und Anfasser stoppen das Ereignis: hier ist nur noch der leere Plan, ihn zu ziehen verschiebt die Ansicht
      onSelect(null)
      begin(e, { type: 'pan', x: e.clientX, y: e.clientY, view })
      return
    }
    if (tool === 'scale' || tool === 'measure') {
      onLine(null)
      setDraft({ form: 'line', points: [raw], cursor: raw })
      begin(e, { type: 'draw' })
      return
    }

    if (activeForm === 'poly') {
      if (!draft) { const p = snapPoint(raw, e.altKey); setDraft({ form: 'poly', points: [p], cursor: p }); return }
      const last = draft.points[draft.points.length - 1]
      const p = e.shiftKey ? snapAngle(last, raw) : snapPoint(raw, e.altKey)
      // Klick auf den ersten Punkt schließt die Fläche, Doppelklick beendet Flächen und Wege
      if (closed && draft.points.length >= 3 && dist(raw, draft.points[0]) < 10 * px) { complete(draft); return }
      if (dist(p, last) < 4 * px) { if (draft.points.length >= (closed ? 3 : 2)) complete(draft); return }
      if (draft.points.length < MAX_POINTS) setDraft({ ...draft, points: [...draft.points, p], cursor: p })
      return
    }
    const p = activeForm === 'free' ? raw : snapPoint(raw, e.altKey)
    setDraft({ form: activeForm, points: [p], cursor: null })
    begin(e, { type: 'draw' })
  }

  const onPointerMove = (e: React.PointerEvent) => {
    if (e.pointerType === 'touch' && touches.current.has(e.pointerId)) {
      const box = svgRef.current!.getBoundingClientRect()
      touches.current.set(e.pointerId, { x: e.clientX - box.left, y: e.clientY - box.top })
      const p = pinch.current
      if (p && touches.current.size >= 2) {
        const [a, b] = [...touches.current.values()]
        const dNow = Math.hypot(a.x - b.x, a.y - b.y) || 1, cx = (a.x + b.x) / 2, cy = (a.y + b.y) / 2
        const nz = Math.min(ZMAX, Math.max(ZMIN, p.view.z * dNow / p.d)), k = nz / p.view.z
        setView({ z: nz, x: cx - (p.cx - p.view.x) * k, y: cy - (p.cy - p.view.y) * k })
        return
      }
    }
    const d = drag.current, raw = toPlan(e)
    if (d?.type === 'pan') {
      setView({ ...d.view, x: d.view.x + e.clientX - d.x, y: d.view.y + e.clientY - d.y })
    } else if (d?.type === 'move') {
      let dx = raw[0] - d.start[0], dy = raw[1] - d.start[1]
      if (!d.moved && Math.hypot(dx, dy) < 3 * px) return
      d.moved = true
      // Am Raster: die erste Ecke rastet ein, die Form bleibt, wie sie ist
      const first = d.orig.points[0]
      const target = e.altKey ? null : snapGrid([first[0] + dx, first[1] + dy])
      if (target) { dx = target[0] - first[0]; dy = target[1] - first[1] }
      setLive(translateShape(d.orig, dx, dy))
    } else if (d?.type === 'vertex') {
      const pts = d.orig.points, n = pts.length, i = d.index
      if (!d.moved && dist(raw, pts[i]) < 2 * px) return
      d.moved = true
      const prev = d.orig.kind !== 'way' || i > 0 ? pts[(i - 1 + n) % n] : pts[1]
      const p = round2(e.shiftKey ? snapAngle(prev, raw) : snapPoint(raw, e.altKey, d.orig.id))
      setLive({ ...d.orig, points: pts.map((q, k) => k === i ? p : q) })
    } else if (d?.type === 'resize') {
      if (!d.moved && dist(raw, framePoint(d.frame, d.orig.angle, d.handle)) < 2 * px) return
      d.moved = true
      // Wie ein Textfeld: Umschalt an einer Ecke hält das Seitenverhältnis
      const p = snapPoint(raw, e.altKey, d.orig.id)
      setLive(resizeByHandle(d.orig, d.frame, d.handle, p, e.shiftKey, 6 * px))
    } else if (d?.type === 'rotate') {
      const angle = (p: Point) => Math.atan2(p[1] - d.center[1], p[0] - d.center[0]) * 180 / Math.PI
      let deg = angle(raw) - angle(d.start)
      if (e.shiftKey) deg = Math.round((d.orig.angle + deg) / 15) * 15 - d.orig.angle
      setLive(rotateShape(d.orig, normalizeAngle(deg), d.center))
    } else if (draft && (d?.type === 'draw' || draft.form === 'poly')) {
      if (draft.form === 'free') {
        if (dist(raw, draft.points[draft.points.length - 1]) > 2 * px) setDraft({ ...draft, points: [...draft.points, raw] })
      } else if (draft.form === 'line') {
        setDraft({ ...draft, cursor: e.shiftKey ? snapAngle(draft.points[0], raw) : raw })
      } else if (draft.form === 'poly') {
        setDraft({ ...draft, cursor: e.shiftKey ? snapAngle(draft.points[draft.points.length - 1], raw) : snapPoint(raw, e.altKey) })
      } else {
        let p = snapPoint(raw, e.altKey)
        if (e.shiftKey) {
          // Quadrat bzw. Kreis
          const [sx, sy] = draft.points[0], m = Math.max(Math.abs(p[0] - sx), Math.abs(p[1] - sy))
          p = [sx + Math.sign(p[0] - sx || 1) * m, sy + Math.sign(p[1] - sy || 1) * m]
        }
        setDraft({ ...draft, cursor: p })
      }
    }
  }

  const onPointerUp = (e: React.PointerEvent) => {
    if (e.pointerType === 'touch') {
      touches.current.delete(e.pointerId)
      if (pinch.current) { if (touches.current.size < 2) pinch.current = null; return }
    }
    const d = drag.current
    drag.current = null
    if (d?.type === 'draw' && draft) {
      if (draft.form === 'line') {
        setDraft(null)
        if (draft.cursor && dist(draft.points[0], draft.cursor) > 5 * px) onLine([draft.points[0], draft.cursor])
      } else {
        complete(draft)
      }
    }
    if (live) { onChange(live); setLive(null) }
  }

  const onPointerCancel = (e: React.PointerEvent) => {
    touches.current.delete(e.pointerId)
    if (touches.current.size < 2) pinch.current = null
    drag.current = null; setLive(null); if (draft?.form !== 'poly') setDraft(null)
  }

  const onShapeDown = (e: React.PointerEvent, s: PlanShape) => {
    if (e.button !== 0 || space || tool !== 'select') return
    e.stopPropagation()
    // Erst ein Klick wählt aus, dann lässt sich die Form verschieben: So verrutscht keine große Fläche aus Versehen
    if (s.id !== selectedId) { onSelect(s.id); return }
    begin(e, { type: 'move', start: toPlan(e), orig: s, moved: false })
  }

  const onVertexDown = (e: React.PointerEvent, s: PlanShape, index: number) => {
    if (e.button !== 0) return
    e.stopPropagation()
    const last = lastVertexClick.current, now = Date.now()
    if (last && last.id === s.id && last.index === index && now - last.time < 350) {
      // Doppelklick entfernt den Punkt
      lastVertexClick.current = null
      if (s.points.length > (s.kind === 'way' ? 2 : 3)) onChange({ ...s, points: s.points.filter((_, i) => i !== index) })
      return
    }
    lastVertexClick.current = { id: s.id, index, time: now }
    begin(e, { type: 'vertex', index, orig: s, moved: false })
  }

  /** Griff am Rahmen (Form beibehalten): Länge und Breite ändern, die Silhouette bleibt */
  const onFrameDown = (e: React.PointerEvent, s: PlanShape, handle: FrameHandle) => {
    if (e.button !== 0) return
    e.stopPropagation()
    begin(e, { type: 'resize', handle, frame: localFrame(s), orig: s, moved: false })
  }

  /** Kleiner Punkt auf der Kante: Ziehen fügt dort eine Ecke ein, ein bloßer Klick ändert nichts */
  const onMidpointDown = (e: React.PointerEvent, s: PlanShape, index: number, at: Point) => {
    if (e.button !== 0 || s.points.length >= MAX_POINTS) return
    e.stopPropagation()
    const orig = { ...s, points: [...s.points.slice(0, index + 1), round2(at), ...s.points.slice(index + 1)] }
    begin(e, { type: 'vertex', index: index + 1, orig, moved: false })
  }

  // Gleichbleibende Funktionen: Beim Verschieben der Ansicht zeichnet sich PlanLayer (memo) nicht neu
  const interactive = useCallback(() => tool === 'select', [tool])
  const onShapeDownRef = useRef(onShapeDown)
  onShapeDownRef.current = onShapeDown
  const shapeDown = useCallback((e: React.PointerEvent, s: PlanShape) => onShapeDownRef.current(e, s), [])

  // ── Anzeige ────────────────────────────────────────────────────────────

  const preview = draft && draftShape(draft)
  const draftLine: [Point, Point] | null = draft?.form === 'line' && draft.cursor ? [draft.points[0], draft.cursor] : line

  return (
    <svg ref={svgRef} data-testid="plan-canvas" data-zoom={z}
      className="w-full h-full block touch-none select-none bg-ac-bg" style={{ cursor: space || drag.current?.type === 'pan' ? 'grab' : tool === 'select' ? 'default' : 'crosshair' }}
      onPointerDown={onPointerDown} onPointerMove={onPointerMove} onPointerUp={onPointerUp} onPointerCancel={onPointerCancel}
      // Sonst markiert der Browser Text und startet damit später sein eigenes Ziehen, das unseres abbricht (pointercancel).
      // Weil so auch kein Eingabefeld mehr den Fokus verliert, geschieht das hier von Hand: Es übernimmt dabei seinen Wert.
      onPointerDownCapture={e => { if (document.activeElement instanceof HTMLElement) document.activeElement.blur(); onTouchDownCapture(e) }}
      onMouseDown={e => e.preventDefault()}
      onDragStart={e => e.preventDefault()}>
      {view && (
        <g transform={`translate(${view.x} ${view.y}) scale(${view.z})`}>
          <rect width={doc.width} height={doc.height} fill="#f4f1e8" />
          {imageUrl && <PlanImage doc={doc} href={imageUrl} />}
          <PlanLayer doc={shown} camps={camps} px={px} interactive={interactive} onShapePointerDown={shapeDown} />
          {overlay}

          {selected && tool === 'select' && (
            <SelectionOverlay shape={selected} px={px} upm={upm} formatLength={format.length}
              onVertexDown={onVertexDown} onMidpointDown={onMidpointDown} onFrameDown={onFrameDown}
              onRotateDown={(e, center) => {
                if (e.button !== 0) return
                e.stopPropagation()
                begin(e, { type: 'rotate', start: toPlan(e), center, orig: selected })
              }} />
          )}

          {preview && preview.points.length > 1 && (
            <g className="pointer-events-none">
              {kind === 'way' && upm && <path d={shapePath(preview)} fill="none" stroke={ACCENT} strokeOpacity={0.3} strokeWidth={doc.wayWidth * upm} strokeLinejoin="round" strokeLinecap="round" />}
              <path d={shapePath(preview)} fill={closed ? ACCENT : 'none'} fillOpacity={0.15} stroke={ACCENT} strokeWidth={2 * px} strokeDasharray={`${6 * px} ${4 * px}`} />
              <DraftInfo shape={preview} draft={draft} upm={upm} px={px} width={doc.wayWidth} />
            </g>
          )}
          {draft?.form === 'poly' && draft.points.map((p, i) => (
            <circle key={i} cx={p[0]} cy={p[1]} r={(i === 0 && closed && draft.points.length >= 3 ? 7 : 4) * px}
              fill={i === 0 ? '#ffffff' : ACCENT} stroke={ACCENT} strokeWidth={2 * px} className="pointer-events-none" />
          ))}

          {draftLine && (
            <g data-testid="measure-line" className="pointer-events-none">
              {[5, 2.5].map(w => (
                <path key={w} d={`M${draftLine[0]}L${draftLine[1]}`} stroke={w === 5 ? '#ffffff' : '#d62828'} strokeWidth={w * px} strokeLinecap="round" />
              ))}
              {draftLine.map((p, i) => <circle key={i} cx={p[0]} cy={p[1]} r={4 * px} fill="#ffffff" stroke="#d62828" strokeWidth={2 * px} />)}
              {upm && tool === 'measure' && (
                <Tag x={(draftLine[0][0] + draftLine[1][0]) / 2} y={(draftLine[0][1] + draftLine[1][1]) / 2 - 16 * px} px={px}>
                  {format.length(dist(draftLine[0], draftLine[1]) / upm)}
                </Tag>
              )}
            </g>
          )}
        </g>
      )}
    </svg>
  )
}

/** Dunkles Schildchen mit fester Bildschirmgröße */
function Tag({ x, y, px, children }: { x: number; y: number; px: number; children: string }) {
  const w = (children.length * 6.8 + 12) * px
  return (
    <g className="pointer-events-none">
      <rect x={x - w / 2} y={y - 10 * px} width={w} height={20 * px} rx={4 * px} fill="#111111" fillOpacity={0.85} />
      <text x={x} y={y} fontSize={11.5 * px} fontWeight={600} fill="#ffffff" textAnchor="middle" dominantBaseline="central" fontFamily="Inter, system-ui, sans-serif">{children}</text>
    </g>
  )
}

/** Maße beim Zeichnen */
function DraftInfo({ shape, draft, upm, px, width }: {
  shape: Pick<PlanShape, 'kind' | 'points' | 'curved'>
  draft: Draft | null
  upm: number | null
  px: number
  width: number
}) {
  const format = usePlanFormat()
  if (!upm || !draft) return null
  const full: PlanShape = { id: '', name: '', angle: 0, assignable: false, distances: false, width, ...shape }
  const end = draft.cursor ?? shape.points[shape.points.length - 1]
  let text: string
  if (draft.form === 'rect' || draft.form === 'ellipse') {
    const [a, b] = [draft.points[0], end]
    text = `${format.length(Math.abs(b[0] - a[0]) / upm)} × ${format.length(Math.abs(b[1] - a[1]) / upm)} · ${format.area(areaM2(full, upm)!)}`
  } else {
    const parts = [draft.form === 'poly' ? format.length(dist(draft.points[draft.points.length - 1], end) / upm) : format.length(lengthM(full, upm)!)]
    if (shape.kind !== 'way' && shape.points.length > 2) parts.push(format.area(areaM2(full, upm)!))
    else if (draft.form === 'poly' && shape.points.length > 2) parts.push(`Σ ${format.length(lengthM(full, upm)!)}`)
    text = parts.join(' · ')
  }
  return <Tag x={end[0]} y={end[1] - 20 * px} px={px}>{text}</Tag>
}

/** Mauszeiger eines Rahmengriffs passend zur Drehung der Form */
function resizeCursor([hx, hy]: FrameHandle, angle: number): string {
  const deg = ((Math.atan2(hy, hx) * 180 / Math.PI + angle) % 180 + 180) % 180
  const step = Math.round(deg / 45) % 4
  return ['ew-resize', 'nwse-resize', 'ns-resize', 'nesw-resize'][step]
}

function SelectionOverlay({ shape, px, upm, formatLength, onVertexDown, onMidpointDown, onFrameDown, onRotateDown }: {
  shape: PlanShape
  px: number
  upm: number | null
  formatLength: (m: number) => string
  onVertexDown: (e: React.PointerEvent, s: PlanShape, index: number) => void
  onMidpointDown: (e: React.PointerEvent, s: PlanShape, index: number, at: Point) => void
  onFrameDown: (e: React.PointerEvent, s: PlanShape, handle: FrameHandle) => void
  onRotateDown: (e: React.PointerEvent, center: Point) => void
}) {
  const closed = shape.kind !== 'way', pts = shape.points, n = pts.length
  // Form beibehalten: Griffe am Rahmen statt einzelner Ecken
  const framed = closed && !!shape.keepShape
  const edges = closed ? n : n - 1
  const flat = flatten(shape)
  // Bei Kurven liegt die Mitte auf der Kurve, nicht auf der geraden Verbindung
  const perEdge = flat === pts ? 1 : 12
  const mid = (i: number): Point => {
    if (perEdge > 1) return flat[Math.min(flat.length - 1, i * perEdge + perEdge / 2)]
    const a = pts[i], b = pts[(i + 1) % n]
    return [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]
  }
  const frame = localFrame(shape)
  const up = (d: number): Point => {
    const a = (shape.angle - 90) * Math.PI / 180
    return [frame.center[0] + Math.cos(a) * d, frame.center[1] + Math.sin(a) * d]
  }
  const top = up(frame.h / 2), knob = up(frame.h / 2 + 48 * px)

  return (
    <g data-testid="selection">
      <path d={shapePath(shape)} fill="none" stroke={ACCENT} strokeWidth={2 * px} className="pointer-events-none" />

      {closed && (
        <>
          <path d={`M${top}L${knob}`} stroke={ACCENT} strokeWidth={1.5 * px} className="pointer-events-none" />
          <circle data-handle="rotate" cx={knob[0]} cy={knob[1]} r={8 * px} fill="#ffffff" stroke={ACCENT} strokeWidth={2 * px}
            className="cursor-grab" onPointerDown={e => onRotateDown(e, frame.center)} />
        </>
      )}

      {Array.from({ length: edges }, (_, i) => {
        const a = pts[i], b = pts[(i + 1) % n], len = dist(a, b), m = mid(i)
        // Sehr kurze Kanten: kein Einfügepunkt, er läge auf den Ecken
        const room = len > 26 * px
        // Kantenlänge neben der Kante, nach außen versetzt (vom Mittelpunkt der Form weg)
        const nx = len > 0 ? -(b[1] - a[1]) / len : 0, ny = len > 0 ? (b[0] - a[0]) / len : 0
        const side = (m[0] - frame.center[0]) * nx + (m[1] - frame.center[1]) * ny >= 0 ? 1 : -1
        const text = upm && !shape.curved && len > 45 * px ? formatLength(len / upm) : null
        // Das Schildchen ist breiter als hoch: neben senkrechten Kanten braucht es mehr Abstand, um den Punkt nicht zu verdecken
        const off = text ? (Math.abs(nx) * ((text.length * 6.8 + 12) / 2 + 10) + Math.abs(ny) * 20) * side * px : 0
        return (
          <g key={i}>
            {text && <Tag x={m[0] + nx * off} y={m[1] + ny * off} px={px}>{text}</Tag>}
            {room && !framed && (
              <circle data-handle="midpoint" cx={m[0]} cy={m[1]} r={4.5 * px} fill={ACCENT} fillOpacity={0.55} stroke="#ffffff" strokeWidth={1.5 * px}
                className="cursor-copy" onPointerDown={e => onMidpointDown(e, shape, i, m)} />
            )}
          </g>
        )
      })}

      {framed && (() => {
        const corners = ([[-1, -1], [1, -1], [1, 1], [-1, 1]] as FrameHandle[]).map(h => framePoint(frame, shape.angle, h))
        return (
          <>
            <path d={`M${corners.join('L')}Z`} fill="none" stroke={ACCENT} strokeWidth={1 * px} strokeDasharray={`${4 * px} ${3 * px}`} className="pointer-events-none" />
            {FRAME_HANDLES.map(h => {
              const p = framePoint(frame, shape.angle, h)
              return (
                <g key={h.join()}>
                  <circle data-handle="frame" data-frame={h.join()} cx={p[0]} cy={p[1]} r={11 * px} fill="transparent"
                    style={{ cursor: resizeCursor(h, shape.angle) }} onPointerDown={e => onFrameDown(e, shape, h)} />
                  <rect x={p[0] - 5 * px} y={p[1] - 5 * px} width={10 * px} height={10 * px} rx={1 * px}
                    fill="#ffffff" stroke={ACCENT} strokeWidth={2 * px} className="pointer-events-none" />
                </g>
              )
            })}
          </>
        )
      })()}

      {!framed && pts.map((p, i) => (
        <g key={i}>
          {/* Größere unsichtbare Fläche zum Treffen, auch mit dem Finger */}
          <circle data-handle="vertex" data-index={i} cx={p[0]} cy={p[1]} r={11 * px} fill="transparent" className="cursor-move"
            onPointerDown={e => onVertexDown(e, shape, i)} />
          <rect x={p[0] - 5 * px} y={p[1] - 5 * px} width={10 * px} height={10 * px} rx={(shape.curved ? 5 : 1) * px}
            fill="#ffffff" stroke={ACCENT} strokeWidth={2 * px} className="pointer-events-none" />
        </g>
      ))}
    </g>
  )
}
