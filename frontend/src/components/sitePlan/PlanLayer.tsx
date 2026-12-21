import { memo, useId, useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import type { CampGroup } from '../../types/campGroups'
import { computeGaps } from '../../utils/sitePlan/distances'
import { areaM2, flatten, labelPoint, lengthM, middleOfLine, shapePath } from '../../utils/sitePlan/geometry'
import { AREA_KINDS, KIND_COLORS, KIND_ORDER, takesPeople, type PlanShape, type SitePlanDoc } from '../../utils/sitePlan/types'
import { uiLocale } from '../../utils/format'

/** Zahlen in der Sprache der Oberfläche */
export function usePlanFormat() {
  // useTranslation lässt beim Sprachwechsel neu rendern, das Gebietsschema ist dann die Abhängigkeit der Formatierer
  useTranslation()
  const locale = uiLocale()
  return useMemo(() => {
    const num = (v: number, digits: number) => v.toLocaleString(locale, { minimumFractionDigits: digits, maximumFractionDigits: digits })
    return {
      area: (m2: number) => `${num(m2, 1)} m²`,
      length: (m: number) => `${num(m, m < 10 ? 2 : 1)} m`,
    }
  }, [locale])
}

export function shapeColor(s: PlanShape, camps: Map<string, CampGroup>): string {
  return (s.campGroupId ? camps.get(s.campGroupId)?.color : undefined) ?? s.color ?? KIND_COLORS[s.kind]
}

const FONT = 'Inter, system-ui, sans-serif'

/** Text mit hellem Rand, damit er auf jedem Bild lesbar ist */
function Halo({ x, y, size, px, bold, color = '#111111', rotate, children }: {
  x: number; y: number; size: number; px: number; bold?: boolean; color?: string; rotate?: number; children: React.ReactNode
}) {
  return (
    <text x={x} y={y} fontSize={size} fontFamily={FONT} fontWeight={bold ? 700 : 500} textAnchor="middle" dominantBaseline="central"
      fill={color} stroke="#ffffff" strokeWidth={3 * px} strokeLinejoin="round" paintOrder="stroke"
      transform={rotate ? `rotate(${rotate} ${x} ${y})` : undefined} className="pointer-events-none select-none">
      {children}
    </text>
  )
}

interface Props {
  doc: SitePlanDoc
  camps: Map<string, CampGroup>
  /** Planeinheiten je Bildschirmpixel: Schrift und Linien bleiben bei jedem Zoom gleich groß */
  px: number
  /** Personen je Platz (Spielerverteilung); ohne Angabe steht keine Belegung dabei */
  occupancy?: Map<string, number>
  highlightId?: string | null
  /** Welche Formen auf die Maus reagieren, sonst geht der Klick hindurch */
  interactive?: (s: PlanShape) => boolean
  onShapePointerDown?: (e: React.PointerEvent, s: PlanShape) => void
  onShapeClick?: (e: React.MouseEvent, s: PlanShape) => void
}

/** Inhalt eines gezeichneten Plans (für ein <svg> in Plankoordinaten, ohne Hintergrundbild): Editor, Spielerverteilung und PNG. */
export const PlanLayer = memo(function PlanLayer({ doc, camps, px, occupancy, highlightId, interactive, onShapePointerDown, onShapeClick }: Props) {
  const { t } = useTranslation()
  const format = usePlanFormat()
  const gridId = useId()
  const upm = doc.unitsPerMeter

  const ordered = useMemo(() => KIND_ORDER.flatMap(kind => doc.shapes.filter(s => s.kind === kind)), [doc.shapes])
  const { shapes, unitsPerMeter, neighborLimit } = doc
  // Nur was in die Rechnung eingeht: Schalter wie Raster oder Deckkraft lösen keine neue aus
  const gaps = useMemo(() => doc.show.distances ? computeGaps({ shapes, unitsPerMeter, neighborLimit }) : [],
    [shapes, unitsPerMeter, neighborLimit, doc.show.distances])

  const events = (s: PlanShape) => interactive?.(s)
    ? { onPointerDown: onShapePointerDown && ((e: React.PointerEvent) => onShapePointerDown(e, s)), onClick: onShapeClick && ((e: React.MouseEvent) => onShapeClick(e, s)), style: { cursor: 'pointer' } }
    : { style: { pointerEvents: 'none' as const } }

  const wayWidth = (s: PlanShape) => Math.max((s.width ?? 0) * (upm ?? 0), 2 * px)
  const step = upm ? doc.gridStep * upm : 0
  const ways = ordered.filter(s => s.kind === 'way')

  return (
    <g>
      {doc.show.grid && step > 4 * px && (
        <>
          <defs>
            <pattern id={gridId} width={step} height={step} patternUnits="userSpaceOnUse">
              <path d={`M${step} 0H0V${step}`} fill="none" stroke="#000000" strokeOpacity={0.25} strokeWidth={px} />
            </pattern>
          </defs>
          <rect width={doc.width} height={doc.height} fill={`url(#${gridId})`} className="pointer-events-none" />
        </>
      )}

      {ordered.map((s, i) => {
        if (s.kind !== 'way') {
          const color = shapeColor(s, camps), hi = highlightId === s.id
          return (
            <path key={s.id} data-shape={s.id} data-shape-name={s.name} d={shapePath(s)} fill={color} fillOpacity={hi ? 0.65 : s.kind === 'other' ? 0.25 : 0.4}
              stroke={hi ? '#ffffff' : color} strokeWidth={(hi ? 4 : 2) * px} strokeLinejoin="round" {...events(s)} />
          )
        }
        // Alle Wege gemeinsam an der Stelle des ersten: erst alle Ränder, dann alle Flächen — so verschmelzen Kreuzungen
        if (i > 0 && ordered[i - 1].kind === 'way') return null
        return (
          <g key="ways" fill="none" strokeLinejoin="round" strokeLinecap="round">
            {ways.map(w => <path key={w.id} d={shapePath(w)} stroke="#5d5138" strokeWidth={wayWidth(w) + 2 * px} className="pointer-events-none" />)}
            {ways.map(w => <path key={w.id} d={shapePath(w)} stroke={shapeColor(w, camps)} strokeWidth={wayWidth(w)} className="pointer-events-none" />)}
            {ways.map(w => (
              <path key={w.id} data-shape={w.id} data-shape-name={w.name} d={shapePath(w)} stroke="transparent"
                strokeWidth={Math.max(wayWidth(w), 12 * px)} pointerEvents="stroke" {...events(w)} />
            ))}
          </g>
        )
      })}

      {gaps.map(g => {
        const mid: [number, number] = [(g.from[0] + g.to[0]) / 2, (g.from[1] + g.to[1]) / 2]
        if (g.overlap) {
          return (
            <g key={`${g.a}-${g.b}`} data-gap="overlap">
              <circle cx={g.from[0]} cy={g.from[1]} r={5 * px} fill="#d62828" stroke="#ffffff" strokeWidth={1.5 * px} className="pointer-events-none" />
              <Halo x={g.from[0]} y={g.from[1] + 14 * px} size={10 * px} px={px} color="#b00020" bold>{t('admin.sitePlan.overlap')}</Halo>
            </g>
          )
        }
        const dx = g.to[0] - g.from[0], dy = g.to[1] - g.from[1], L = Math.hypot(dx, dy)
        // Quer stehende Enden wie bei einer Maßlinie
        const nx = L > 0 ? -dy / L * 4 * px : 0, ny = L > 0 ? dx / L * 4 * px : 0
        const ends = [g.from, g.to].map(p => `M${p[0] - nx} ${p[1] - ny}L${p[0] + nx} ${p[1] + ny}`).join('')
        const line = `M${g.from[0]} ${g.from[1]}L${g.to[0]} ${g.to[1]}${ends}`
        return (
          <g key={`${g.a}-${g.b}`} data-gap={g.meters.toFixed(2)} className="pointer-events-none">
            <path d={line} stroke="#ffffff" strokeWidth={3.5 * px} strokeLinecap="round" />
            <path d={line} stroke="#b8492c" strokeWidth={1.5 * px} strokeLinecap="round" />
            <GapLabel mid={mid} from={g.from} to={g.to} length={L} px={px}>{format.length(g.meters)}</GapLabel>
          </g>
        )
      })}

      {ordered.map(s => {
        const area = doc.show.areas ? areaM2(s, upm) : null
        if (s.kind === 'way') {
          if (!s.name && area === null) return null
          const { at, angle } = middleOfLine(flatten(s))
          const length = doc.show.areas ? lengthM(s, upm) : null
          return (
            <Halo key={s.id} x={at[0]} y={at[1]} size={10 * px} px={px} rotate={angle}>
              {[s.name, length !== null ? `${format.length(length)} × ${format.length(s.width ?? 0)}` : null].filter(Boolean).join(' · ')}
            </Halo>
          )
        }
        // Leere Plätze ohne Platzzahl: keine "0" an jeder Form
        const people = occupancy && takesPeople(s) && (s.capacity || occupancy.get(s.id))
          ? `${occupancy.get(s.id) ?? 0}${s.capacity ? `/${s.capacity}` : ''}`
          : null
        const second = [area !== null ? format.area(area) : null, people !== null ? t('admin.sitePlan.peopleShort', { count: people }) : null].filter(Boolean).join(' · ')
        const { at, radius } = labelPoint(flatten(s))
        // Schrift an die Form anpassen, aber lesbar lassen
        const widest = Math.max(s.name.length * 7, second.length * 6, 1)
        const k = Math.max(0.7, Math.min(1, (radius / px) * 2.2 / widest))
        return (
          <g key={s.id} data-label={s.name}>
            {s.name && <Halo x={at[0]} y={at[1] - (second ? 7 * k * px : 0)} size={12 * k * px} px={px} bold>{s.name}</Halo>}
            {second && <Halo x={at[0]} y={at[1] + (s.name ? 7 * k * px : 0)} size={11 * k * px} px={px}>{second}</Halo>}
          </g>
        )
      })}

      {upm && <PlanLegend doc={doc} px={px} />}
    </g>
  )
})

/** Zahl an der Maßlinie. In engen Lücken steht sie längs in der Lücke neben der Linie, statt in die Nachbarplätze zu ragen. */
function GapLabel({ mid, from, to, length, px, children }: {
  mid: [number, number]; from: [number, number]; to: [number, number]; length: number; px: number; children: string
}) {
  if (length >= 46 * px || length === 0) return <Halo x={mid[0]} y={mid[1]} size={10 * px} px={px} color="#8f3217" bold>{children}</Halo>
  const nx = -(to[1] - from[1]) / length, ny = (to[0] - from[0]) / length
  const offset = (children.length * 3 + 8) * px
  let angle = Math.atan2(ny, nx) * 180 / Math.PI
  if (angle > 90) angle -= 180
  if (angle <= -90) angle += 180
  return <Halo x={mid[0] + nx * offset} y={mid[1] + ny * offset} size={9 * px} px={px * 0.8} rotate={angle} color="#8f3217" bold>{children}</Halo>
}

/** Unten links im Plan: Maßstabsbalken und Gesamtflächen */
function PlanLegend({ doc, px }: { doc: SitePlanDoc; px: number }) {
  const { t } = useTranslation()
  const format = usePlanFormat()
  const upm = doc.unitsPerMeter!
  // Runde Länge, die etwa 120 Bildschirmpixel breit ist
  const target = 120 * px / upm, base = 10 ** Math.floor(Math.log10(target))
  const bar = [5, 2, 1].map(f => f * base).find(v => v <= target) ?? base

  const rows: string[] = []
  if (doc.show.totals) {
    for (const kind of AREA_KINDS) {
      const list = doc.shapes.filter(s => s.kind === kind)
      if (list.length > 0) rows.push(`${t(`admin.sitePlan.kinds.${kind}`)} (${list.length}): ${format.area(list.reduce((sum, s) => sum + areaM2(s, upm)!, 0))}`)
    }
    const ways = doc.shapes.filter(s => s.kind === 'way')
    if (ways.length > 0) rows.push(`${t('admin.sitePlan.kinds.way')} (${ways.length}): ${format.length(ways.reduce((sum, s) => sum + lengthM(s, upm)!, 0))}`)
  }
  const pad = 8 * px, line = 15 * px
  const barWidth = bar * upm
  const w = Math.max(barWidth, ...rows.map(r => r.length * 6.4 * px)) + 2 * pad
  const h = rows.length * line + 26 * px + pad
  const x = pad, y = doc.height - h - pad
  return (
    <g data-testid="plan-legend" className="pointer-events-none select-none">
      <rect x={x} y={y} width={w} height={h} rx={5 * px} fill="#ffffff" fillOpacity={0.88} stroke="#333333" strokeOpacity={0.4} strokeWidth={px} />
      {rows.map((r, i) => (
        <text key={r} x={x + pad} y={y + pad + (i + 0.5) * line} fontSize={11.5 * px} fontFamily={FONT} fill="#111111" dominantBaseline="central">{r}</text>
      ))}
      <path d={`M${x + pad} ${y + h - pad - 5 * px}v${5 * px}h${barWidth}v${-5 * px}`} fill="none" stroke="#111111" strokeWidth={1.5 * px} />
      <text x={x + pad + barWidth / 2} y={y + h - pad - 8 * px} fontSize={11 * px} fontFamily={FONT} fill="#111111" textAnchor="middle">
        {t('common.units.meters', { value: bar.toLocaleString(uiLocale(), { maximumFractionDigits: 2 }) })}
      </text>
    </g>
  )
}
