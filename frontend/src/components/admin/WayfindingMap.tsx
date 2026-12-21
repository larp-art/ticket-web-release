import { useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import { PlanImage } from '../sitePlan/PlanImage'
import { PlanLayer } from '../sitePlan/PlanLayer'
import type { SitePlanDoc } from '../../utils/sitePlan/types'
import { bounds, flatten } from '../../utils/sitePlan/geometry'
import type { CampGroup } from '../../types/campGroups'
import ZoomableMap, { type ZoomableMapHandle } from './ZoomableMap'
import { DetailOverlay, DetailToggle, useDetailView, type DetailScene } from '../sitePlan/DetailOverlay'

// Wegweiser im Check-In: Karte des Areals aus der Spielerverteilung mit dem Platz der Person (Server: CheckInWayfinding).
// X/Y in Prozent der Kartenfläche: mit gezeichnetem Plan dessen Fläche, sonst das Bild.

export interface WayfindingArea {
  id: string
  name: string
  imageUrl: string | null
  plan: SitePlanDoc | null
  rooms: { id: string; name: string; x: number; y: number }[]
  /** Detailplan eines Addons (Zeltplaner) als Szene in Metern, sonst null */
  detail?: DetailScene | null
}
export interface WayfindingPlace {
  registrationId: string
  areaId: string | null
  label: string
  x: number | null
  y: number | null
  roomId: string | null
  shapeId: string | null
}
export interface WayfindingData { areas: WayfindingArea[]; places: WayfindingPlace[] }

export const wayfindingQueryKey = (slug: string) => ['checkin-wayfinding', slug]

export function useWayfinding(slug: string | undefined, enabled: boolean) {
  return useQuery({
    queryKey: wayfindingQueryKey(slug ?? ''),
    queryFn: () => apiClient.get<WayfindingData>(`/checkin/${slug}/wayfinding`).then(r => r.data),
    enabled: !!slug && enabled,
    staleTime: 30_000,
  })
}

const NO_CAMPS = new Map<string, CampGroup>()
const btn = { padding: '0.4rem 0.75rem', borderRadius: 6, fontSize: '0.85rem', cursor: 'pointer', background: '#333333', border: '1px solid #444444', color: '#e8e8e8', whiteSpace: 'nowrap' } as const

export default function WayfindingMap({ slug, registrationId, name, onClose }: {
  slug: string
  registrationId: string
  name: string
  onClose: () => void
}) {
  const { t } = useTranslation()
  const data = useWayfinding(slug, true)
  const place = data.data?.places.find(p => p.registrationId === registrationId) ?? null
  const areas = data.data?.areas ?? []
  const [chosen, setChosen] = useState<string | null>(null)
  const areaId = chosen ?? place?.areaId ?? areas[0]?.id ?? null
  const area = areas.find(a => a.id === areaId) ?? null
  const target = place && area && place.areaId === area.id ? targetOf(place, area) : null

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopPropagation(); onClose() } }
    window.addEventListener('keydown', onKey, true)
    return () => window.removeEventListener('keydown', onKey, true)
  }, [onClose])

  return (
    <div role="dialog" aria-modal="true" aria-label={t('admin.eventCheckIn.map.title')} data-wayfinding
      onClick={e => { if (e.target === e.currentTarget) onClose() }}
      className="fixed inset-0 z-400 bg-[color:rgba(0,0,0,0.85)] flex items-center justify-center p-2">
      <div className="w-full max-w-[1200px] h-full max-h-[900px] bg-[#141414] border border-[#2a2a2a] rounded-[10px] p-3 text-[#e8e8e8] flex flex-col gap-2">
        <div className="flex items-center gap-3 flex-wrap">
          <div className="min-w-0">
            <strong className="text-[length:1rem]">{t('admin.eventCheckIn.map.title')} · {name}</strong>
            <div className="text-[length:0.9rem] wrap-anywhere" style={{ color: place ? '#f0c870' : '#999999' }} data-wayfinding-label>
              {data.isLoading ? t('admin.common.loading')
                : data.isError ? t('admin.eventCheckIn.map.failed')
                : place ? t('admin.eventCheckIn.map.place', { label: place.label }) : t('admin.eventCheckIn.map.noPlace')}
            </div>
          </div>
          <button onClick={onClose} style={{ ...btn, marginLeft: 'auto' }}>{t('admin.eventCheckIn.map.close')}</button>
        </div>

        {area && (
          <AreaMap key={area.id} area={area} target={target} highlightShapeId={place?.areaId === area.id ? place.shapeId : null}
            highlightRoomId={place?.areaId === area.id ? place.roomId : null}
            areaSelect={areas.length > 1 && (
              <select value={area.id} onChange={e => setChosen(e.target.value)} aria-label={t('admin.eventCheckIn.map.area')}
                className="py-[0.35rem] px-2 rounded-[6px] bg-[#0f0f0f]! border! border-[#444444]! text-[#e8e8e8]! text-[length:0.85rem]!">
                {areas.map(a => <option key={a.id} value={a.id}>{a.name}{a.id === place?.areaId ? ` · ${t('admin.eventCheckIn.map.targetArea')}` : ''}</option>)}
              </select>
            )}
            notOnMap={!!place && place.areaId === area.id && !target} />
        )}
        {data.data && !area && <p className="text-[#999999] text-[length:0.9rem]">{t('admin.eventCheckIn.map.noAreas')}</p>}
      </div>
    </div>
  )
}

/**
 * Wohin die Nadel zeigt: bei einem gezeichneten Platz mittig an seine Oberkante (sein Name in der Mitte bleibt lesbar), sonst auf
 * den gespeicherten Punkt (Zimmer oder frei auf der Karte). Prozent der Kartenfläche.
 */
export function targetOf(place: WayfindingPlace, area: WayfindingArea): { x: number; y: number } | null {
  const shape = place.shapeId ? area.plan?.shapes.find(s => s.id === place.shapeId) : undefined
  if (shape && area.plan) {
    const b = bounds(flatten(shape))
    return { x: (b.x0 + b.x1) / 2 / area.plan.width * 100, y: b.y0 / area.plan.height * 100 }
  }
  return place.x != null && place.y != null ? { x: place.x, y: place.y } : null
}

/** Karte eines Areals mit Nadel, zoombar; auch in „Meine Buchung“ */
export function AreaMap({ area, target, highlightShapeId, highlightRoomId, areaSelect, notOnMap }: {
  area: WayfindingArea
  target: { x: number; y: number } | null
  highlightShapeId: string | null
  highlightRoomId: string | null
  areaSelect: React.ReactNode
  notOnMap: boolean
}) {
  const { t } = useTranslation()
  const map = useRef<ZoomableMapHandle>(null)
  const [imageAspect, setImageAspect] = useState<number | null>(null)
  const [zoom, setZoom] = useState(1)
  const plan = useMemo(() => area.plan && {
    // Für den Weg zählen nur Namen und Platz: keine Flächen, Summen, Abstände und kein Raster
    ...area.plan, show: { areas: false, totals: false, distances: false, grid: false },
  }, [area.plan])
  const aspect = plan ? plan.width / plan.height : imageAspect
  const [detailView, setDetailView] = useDetailView()
  const upm = plan?.unitsPerMeter ?? null
  const detail = area.detail && upm ? area.detail : null

  return (
    <>
      <div className="flex items-center gap-[0.4rem] flex-wrap">
        {areaSelect || <span className="text-[length:0.9rem] text-[#cccccc]">{area.name}</span>}
        <span className="ml-auto flex gap-[0.4rem] flex-wrap">
          {detail && <DetailToggle on={detailView} onChange={setDetailView} />}
          {target && <button style={btn} onClick={() => map.current?.focus(target.x, target.y)}>{t('admin.eventCheckIn.map.focus')}</button>}
          <button style={btn} onClick={() => map.current?.zoomBy(1 / 1.5)} aria-label={t('admin.eventCheckIn.map.zoomOut')} title={t('admin.eventCheckIn.map.zoomOut')}>−</button>
          <button style={{ ...btn, minWidth: 64 }} onClick={() => map.current?.fit()} title={t('admin.eventCheckIn.map.fit')}>{Math.round(zoom * 100)} %</button>
          <button style={btn} onClick={() => map.current?.zoomBy(1.5)} aria-label={t('admin.eventCheckIn.map.zoomIn')} title={t('admin.eventCheckIn.map.zoomIn')}>+</button>
        </span>
      </div>
      {notOnMap && <p className="text-[length:0.85rem] text-[#e6a700] m-0">{t('admin.eventCheckIn.map.notOnMap')}</p>}

      {!plan && !area.imageUrl ? (
        <p className="text-[#999999] text-[length:0.9rem]">{t('admin.eventCheckIn.map.noMap')}</p>
      ) : (
        <>
          {/* Seitenverhältnis des Bildes erst nach dem Laden bekannt */}
          {!plan && area.imageUrl && imageAspect == null && (
            <img src={area.imageUrl} alt="" className="hidden"
              onLoad={e => setImageAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight))} />
          )}
          {aspect != null && (
            <ZoomableMap handle={map} aspect={aspect} onZoom={setZoom}
              className="grow min-h-0 rounded border border-[#2a2a2a] bg-[#0d0d0d]">
              {pixelWidth => <>
              {plan ? (
                <svg viewBox={`0 0 ${plan.width} ${plan.height}`} role="img" aria-label={area.name}
                  className="absolute inset-0 w-full h-full block select-none">
                  <rect width={plan.width} height={plan.height} fill="#f4f1e8" />
                  {area.imageUrl && <PlanImage doc={plan} href={area.imageUrl} />}
                  <PlanLayer doc={plan} camps={NO_CAMPS} px={plan.width / Math.max(1, pixelWidth)} highlightId={highlightShapeId} />
                  {detailView && detail && upm && <DetailOverlay scene={detail} unitsPerMeter={upm} />}
                </svg>
              ) : (
                <img src={area.imageUrl!} alt={area.name} draggable={false}
                  className="absolute inset-0 w-full h-full block select-none" />
              )}
              {area.rooms.map(r => {
                const hit = r.id === highlightRoomId
                return (
                  <div key={r.id} data-wayfinding-room={hit ? 'target' : undefined}
                    // Das Ziel steht unter der Spitze der Stecknadel, sonst verdeckt sie den Namen
                    className="absolute pointer-events-none py-[1px] px-[6px] rounded-[4px] text-[11px] whitespace-nowrap text-white" style={{ left: `${r.x}%`, top: `${r.y}%`, transform: hit ? 'translate(-50%, 8px)' : 'translate(-50%, -50%)', zIndex: hit ? 6 : undefined, fontWeight: hit ? 700 : 500, background: hit ? '#8b0000' : 'rgba(20,20,20,0.8)', border: `1px solid ${hit ? '#ffffff' : '#555555'}` }}>
                    {r.name}
                  </div>
                )
              })}
              {target && <Pin x={target.x} y={target.y} />}
              </>}
            </ZoomableMap>
          )}
          <p className="text-[length:0.75rem] text-[#777777] m-0">{t('admin.eventCheckIn.map.hint')}</p>
        </>
      )}
    </>
  )
}

/** Stecknadel auf dem Ziel, pulsierend, in fester Größe */
function Pin({ x, y }: { x: number; y: number }) {
  return (
    <div data-wayfinding-pin className="absolute w-0 h-0 pointer-events-none z-5" style={{ left: `${x}%`, top: `${y}%` }}>
      <style>{'@keyframes wayfinding-pulse { 0% { transform: translate(-50%, -50%) scale(0.4); opacity: 0.9 } 100% { transform: translate(-50%, -50%) scale(1.6); opacity: 0 } }'}</style>
      <span className="absolute left-0 top-0 w-[56px] h-[56px] rounded-[50%] border-[3px] border-[#ff3b30] [animation:wayfinding-pulse_1.4s_ease-out_infinite]" />
      <svg width="34" height="46" viewBox="0 0 34 46" className="absolute left-[-17px] top-[-44px] [filter:drop-shadow(0_2px_3px_rgba(0,0,0,0.6))]">
        <path d="M17 45 C17 45 2 27 2 16 A15 15 0 1 1 32 16 C32 27 17 45 17 45 Z" fill="#ff3b30" stroke="#ffffff" strokeWidth="2.5" />
        <circle cx="17" cy="16" r="5.5" fill="#ffffff" />
      </svg>
    </div>
  )
}
