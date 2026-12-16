import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

// Detailplan aus einem Addon (Zeltplaner) über dem Grundriss: Zelte, Dächer, Wege, Ausstattung. Das Addon liefert die Szene als
// einfache Bausteine in Metern (Server: PluginDetailPlans, Addon: OverlayRenderer), hier werden sie nur gezeichnet.
// Felder mit Standardwert lässt das Addon weg (Deckkraft 1, Schriftgewicht 400, sonst 0); SVG nähme für eine fehlende Strichstärke
// 1 an, also einen Meter, darum stehen die Standardwerte hier ausdrücklich.

export interface DetailItem {
  kind: 'path' | 'circle' | 'text'
  d?: string
  cx?: number; cy?: number; r?: number
  x?: number; y?: number; text?: string; size?: number; weight?: number; rotate?: number
  fill?: string; fillOpacity?: number
  stroke?: string; strokeOpacity?: number; strokeWidth?: number
  dash?: number[]; lineJoin?: string; lineCap?: string
  halo?: string; haloWidth?: number
}
export interface DetailScene { width: number; height: number; items: DetailItem[] }

const FONT = 'Inter, system-ui, -apple-system, "Segoe UI", sans-serif'
const COLOR = /^#[0-9a-fA-F]{6}$/
const color = (c: string | undefined) => (c && COLOR.test(c) ? c : undefined)
const join = (v: string | undefined) => (v === 'round' || v === 'bevel' || v === 'miter' ? v : undefined)
const cap = (v: string | undefined) => (v === 'round' || v === 'square' || v === 'butt' ? v : undefined)

/** Szene in Planeinheiten des Grundrisses: unitsPerMeter ist dessen Maßstab */
export function DetailOverlay({ scene, unitsPerMeter }: { scene: DetailScene; unitsPerMeter: number }) {
  return (
    <g data-testid="detail-overlay" transform={`scale(${unitsPerMeter})`} className="pointer-events-none">
      {scene.items.map((it, i) => {
        const paint = {
          fill: color(it.fill) ?? 'none', fillOpacity: it.fillOpacity,
          stroke: color(it.stroke), strokeOpacity: it.strokeOpacity, strokeWidth: it.strokeWidth ?? 0,
          strokeDasharray: it.dash?.length ? it.dash.join(' ') : undefined,
          strokeLinejoin: join(it.lineJoin), strokeLinecap: cap(it.lineCap),
        } as const
        if (it.kind === 'path' && it.d) return <path key={i} d={it.d} {...paint} />
        if (it.kind === 'circle') return <circle key={i} cx={it.cx ?? 0} cy={it.cy ?? 0} r={it.r ?? 0} {...paint} />
        if (it.kind === 'text' && it.text) {
          const x = it.x ?? 0, y = it.y ?? 0
          return (
            <text key={i} x={x} y={y} fontSize={it.size} fontWeight={it.weight} fill={color(it.fill) ?? '#2a2620'} fillOpacity={it.fillOpacity}
              textAnchor="middle" dominantBaseline="central" fontFamily={FONT}
              stroke={color(it.halo)} strokeWidth={it.halo ? it.haloWidth ?? 0 : undefined} strokeLinejoin="round" paintOrder="stroke"
              transform={it.rotate ? `rotate(${it.rotate} ${x} ${y})` : undefined}>{it.text}</text>
          )
        }
        return null
      })}
    </g>
  )
}

/** Liefert ein Addon Detailpläne, und welche Areale haben einen (Areal-Id → Stand)? */
export interface DetailPlans { available: boolean; plans: Record<string, number> }
export const detailPlansQuery = (slug: string | undefined) => ({
  queryKey: ['detail-plans', slug],
  queryFn: () => apiClient.get<DetailPlans>(`/events/${slug}/distribution/detail-plans`).then(r => r.data),
  enabled: !!slug,
  staleTime: 15_000,
  refetchInterval: 30_000,
})

/** Szene eines Areals für die Admin-Ansichten; lädt neu, sobald sich der Stand des Detailplans ändert */
export function useDetailScene(slug: string | undefined, positionId: string | undefined, revision: number | undefined, enabled: boolean) {
  return useQuery({
    queryKey: ['detail-scene', slug, positionId, revision],
    queryFn: () => apiClient.get<DetailScene>(`/events/${slug}/distribution/positions/${positionId}/detail`).then(r => r.data),
    enabled: enabled && !!slug && !!positionId && revision != null,
    staleTime: Infinity,
    // Beim Wechsel des Areals nicht kurz die Zelte des vorigen zeigen
    placeholderData: (prev, prevQuery) => prevQuery?.queryKey[2] === positionId ? prev : undefined,
  })
}

const STORAGE = 'sitePlan.detailView'

/** Einfache Ansicht oder Detailplan, gemerkt im Browser */
export function useDetailView(): [boolean, (on: boolean) => void] {
  const [on, setOn] = useState(() => { try { return localStorage.getItem(STORAGE) === '1' } catch { return false } })
  return [on, (next: boolean) => { setOn(next); try { localStorage.setItem(STORAGE, next ? '1' : '0') } catch { /* privat */ } }]
}

/** Umschalter „Detailplan“ */
export function DetailToggle({ on, onChange, style }: { on: boolean; onChange: (on: boolean) => void; style?: React.CSSProperties }) {
  const { t } = useTranslation()
  return (
    <button type="button" aria-pressed={on} data-testid="detail-toggle" onClick={() => onChange(!on)} title={t('common.detailPlan.hint')}
      style={{ padding: '0.35rem 0.75rem', borderRadius: 6, fontSize: '0.85rem', cursor: 'pointer', whiteSpace: 'nowrap',
        background: on ? '#4466ff' : 'var(--ac-overlay)', border: `1px solid ${on ? '#4466ff' : 'var(--ac-line-strong)'}`,
        color: on ? '#ffffff' : 'var(--ac-fg-normal)', ...style }}>
      {t('common.detailPlan.toggle')}
    </button>
  )
}
