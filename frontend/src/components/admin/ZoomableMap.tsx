import { useCallback, useEffect, useImperativeHandle, useLayoutEffect, useRef, useState, type ReactNode, type Ref } from 'react'

// Karte zum Zoomen und Verschieben: Mausrad oder zwei Finger zoomen an der Stelle, auf die man zeigt; Ziehen mit der Maus,
// Wischen oder die Scrollleisten verschieben. Zoom 1 = ganze Karte sichtbar. Der Inhalt füllt eine Fläche im Seitenverhältnis
// `aspect` (Breite durch Höhe) und darf darauf in Prozent platzieren: Markierungen behalten so ihre Größe in Pixeln. `children`
// bekommt die Breite der Fläche in Pixeln (z. B. für gleich große Schrift auf einem Plan).

export interface ZoomableMapHandle {
  zoomBy: (factor: number) => void
  fit: () => void
  /** Zoomt auf `zoom` und rückt den Punkt (Prozent der Fläche) in die Mitte */
  focus: (x: number, y: number, zoom?: number) => void
}

const MIN = 1, MAX = 12

export default function ZoomableMap({ aspect, children, handle, className, onZoom }: {
  aspect: number
  children: (width: number) => ReactNode
  handle?: Ref<ZoomableMapHandle>
  className?: string
  onZoom?: (zoom: number) => void
}) {
  const box = useRef<HTMLDivElement>(null)
  const [view, setView] = useState({ w: 0, h: 0 })
  const [zoom, setZoom] = useState(1)
  const zoomRef = useRef(1)
  // Nach dem nächsten Zeichnen: Punkt des Inhalts (Anteil 0–1) an diese Stelle im Ausschnitt (Pixel)
  const anchor = useRef<{ fx: number; fy: number; px: number; py: number } | null>(null)

  useLayoutEffect(() => {
    const el = box.current
    if (!el) return
    const measure = () => setView({ w: el.clientWidth, h: el.clientHeight })
    measure()
    const observer = new ResizeObserver(measure)
    observer.observe(el)
    return () => observer.disconnect()
  }, [])

  // Zoom 1: die ganze Karte passt in den Ausschnitt
  const fitWidth = view.w > 0 && view.h > 0 ? Math.min(view.w, view.h * aspect) : 0
  const width = fitWidth * zoom, height = width / aspect

  const zoomTo = useCallback((next: number, px?: number, py?: number) => {
    const el = box.current
    if (!el || fitWidth === 0) return
    const clamped = Math.min(MAX, Math.max(MIN, next))
    const w = fitWidth * zoomRef.current, h = w / aspect
    const x = px ?? el.clientWidth / 2, y = py ?? el.clientHeight / 2
    // Rand, solange der Inhalt kleiner als der Ausschnitt ist (dann steht er mittig)
    const offX = Math.max(0, (el.clientWidth - w) / 2), offY = Math.max(0, (el.clientHeight - h) / 2)
    anchor.current = {
      fx: Math.min(1, Math.max(0, (el.scrollLeft + x - offX) / w)),
      fy: Math.min(1, Math.max(0, (el.scrollTop + y - offY) / h)),
      px: x, py: y,
    }
    zoomRef.current = clamped
    setZoom(clamped)
  }, [fitWidth, aspect])

  useLayoutEffect(() => {
    const el = box.current, a = anchor.current
    if (!el || !a) return
    anchor.current = null
    el.scrollLeft = a.fx * width - a.px
    el.scrollTop = a.fy * height - a.py
  }, [width, height])

  useEffect(() => { onZoom?.(zoom) }, [zoom, onZoom])

  useImperativeHandle(handle, () => ({
    zoomBy: factor => zoomTo(zoomRef.current * factor),
    fit: () => zoomTo(1),
    focus: (x, y, target = Math.max(zoomRef.current, 3)) => {
      const el = box.current
      if (!el || fitWidth === 0) return
      const clamped = Math.min(MAX, Math.max(MIN, target))
      anchor.current = { fx: x / 100, fy: y / 100, px: el.clientWidth / 2, py: el.clientHeight / 2 }
      zoomRef.current = clamped
      setZoom(clamped)
      // Gleicher Zoom: kein neues Zeichnen, also gleich verschieben
      if (clamped === zoom) {
        const w = fitWidth * clamped
        el.scrollLeft = x / 100 * w - el.clientWidth / 2
        el.scrollTop = y / 100 * (w / aspect) - el.clientHeight / 2
        anchor.current = null
      }
    },
  }), [zoomTo, fitWidth, aspect, zoom])

  // Mausrad und zwei Finger: nicht passiv, sonst lässt sich das Zoomen der ganzen Seite nicht verhindern
  useEffect(() => {
    const el = box.current
    if (!el) return
    const local = (clientX: number, clientY: number) => {
      const r = el.getBoundingClientRect()
      return [clientX - r.left, clientY - r.top] as const
    }
    const onWheel = (e: WheelEvent) => {
      e.preventDefault()
      const [x, y] = local(e.clientX, e.clientY)
      zoomTo(zoomRef.current * Math.exp(-e.deltaY * (e.deltaMode === 1 ? 0.05 : 0.0015)), x, y)
    }
    let pinch: { dist: number; zoom: number } | null = null
    const distance = (t: TouchList) => Math.hypot(t[0].clientX - t[1].clientX, t[0].clientY - t[1].clientY)
    const onTouchStart = (e: TouchEvent) => {
      if (e.touches.length === 2) pinch = { dist: distance(e.touches), zoom: zoomRef.current }
    }
    const onTouchMove = (e: TouchEvent) => {
      if (!pinch || e.touches.length !== 2) return
      e.preventDefault()
      const [x, y] = local((e.touches[0].clientX + e.touches[1].clientX) / 2, (e.touches[0].clientY + e.touches[1].clientY) / 2)
      zoomTo(pinch.zoom * distance(e.touches) / pinch.dist, x, y)
    }
    const onTouchEnd = (e: TouchEvent) => { if (e.touches.length < 2) pinch = null }
    el.addEventListener('wheel', onWheel, { passive: false })
    el.addEventListener('touchstart', onTouchStart, { passive: true })
    el.addEventListener('touchmove', onTouchMove, { passive: false })
    el.addEventListener('touchend', onTouchEnd)
    el.addEventListener('touchcancel', onTouchEnd)
    return () => {
      el.removeEventListener('wheel', onWheel)
      el.removeEventListener('touchstart', onTouchStart)
      el.removeEventListener('touchmove', onTouchMove)
      el.removeEventListener('touchend', onTouchEnd)
      el.removeEventListener('touchcancel', onTouchEnd)
    }
  }, [zoomTo])

  // Ziehen mit der Maus (Finger scrollen von selbst)
  const drag = useRef<{ x: number; y: number; left: number; top: number } | null>(null)
  const onPointerDown = (e: React.PointerEvent) => {
    if (e.pointerType !== 'mouse' || e.button !== 0 || !box.current) return
    drag.current = { x: e.clientX, y: e.clientY, left: box.current.scrollLeft, top: box.current.scrollTop }
    box.current.setPointerCapture(e.pointerId)
  }
  const onPointerMove = (e: React.PointerEvent) => {
    const d = drag.current, el = box.current
    if (!d || !el) return
    el.scrollLeft = d.left - (e.clientX - d.x)
    el.scrollTop = d.top - (e.clientY - d.y)
  }
  const endDrag = () => { drag.current = null }

  return (
    <div ref={box} className={className} data-zoomable-map
      onPointerDown={onPointerDown} onPointerMove={onPointerMove} onPointerUp={endDrag} onPointerCancel={endDrag}
      style={{ overflow: 'auto', display: 'flex', touchAction: 'pan-x pan-y', cursor: drag.current ? 'grabbing' : 'grab', overscrollBehavior: 'contain' }}>
      {fitWidth > 0 && (
        <div className="relative flex-none m-auto" style={{ width, height }}>
          {children(width)}
        </div>
      )}
    </div>
  )
}
