import { useMemo, useRef, useState, type Dispatch, type DragEvent, type SetStateAction } from 'react'
import { useTranslation } from 'react-i18next'
import { DetailOverlay, useDetailScene } from '../../../components/sitePlan/DetailOverlay'
import { PlanImage } from '../../../components/sitePlan/PlanImage'
import { PlanLayer } from '../../../components/sitePlan/PlanLayer'
import { flatten, pointInPolygon, polygonArea } from '../../../utils/sitePlan/geometry'
import { takesPeople } from '../../../utils/sitePlan/types'
import { DrawPlanButton, PlanError, PlanUploadButton, SearchInput } from './controls'
import { useDistribution } from './DistributionContext'
import { PLAN_WIDTH, ROOM_DRAG_TYPE, isPersonDrag, plotKey } from './helpers'
import { MapPerson, MiniMapRoomBlock, PlotPeople } from './mapItems'
import { OpenRoomsPanel } from './OpenRoomsPanel'
import { ParticipantListPanel } from './ParticipantListPanel'
import { RoomBlock } from './RoomBlock'
import { btnBase } from './styles'
import type { Plot } from './types'
import { useBlockProps } from './useBlockProps'

/** Kartenansicht (nur Computer): Areal-Reiter, Grundriss oder gezeichneter Plan, geöffnete Zimmer und Ablage */
export function MapView({ mapZoom, setMapZoom, onCreateAreas }: {
  mapZoom: number
  setMapZoom: Dispatch<SetStateAction<number>>
  onCreateAreas: () => void
}) {
  const { t } = useTranslation()
  const {
    slug, data, plots, plans, plotMap, camps, participantMap, selectedPosition, setSelectedPosId, layoutEdit, searchTerm,
    dragRegId, setDragRegId, endPersonDrag, draggingRoomId, setDraggingRoomId, dragPlotKey, setDragPlotKey,
    selectedRoomId, selectedPlot, overbookedRoomIds, openRoom, toggleSelectedRoom, toggleSelectedPlot, clearSelection,
    placeOnPlot, doPlaceOnMap, doAssign, updateRoomPosMut, clearRoomPosMut, detailView, detailRevision,
  } = useDistribution()
  const { roomBlockProps, participantListProps } = useBlockProps()
  const mapImageRef = useRef<HTMLDivElement>(null)
  const [hoveredMapRoomId, setHoveredMapRoomId] = useState<string | null>(null)
  const { data: detailScene } = useDetailScene(slug, selectedPosition?.id, detailRevision, detailView)

  const mapRooms = useMemo(() =>
    data.rooms.filter(r => r.positionId === selectedPosition?.id && r.x != null && r.y != null),
    [data.rooms, selectedPosition?.id])

  const stagingRooms = useMemo(() =>
    data.rooms.filter(r => r.positionId === selectedPosition?.id && (r.x == null || r.y == null)),
    [data.rooms, selectedPosition?.id])

  const plotOf = (shapeId: string | null | undefined, positionId: string) => shapeId ? plotMap.get(plotKey(positionId, shapeId)) : undefined
  const selectedPlan = selectedPosition && plans.get(selectedPosition.id)
  const mapOccupancy = new Map(plots.filter(p => p.position.id === selectedPosition?.id).map(p => [p.shape.id, p.people.length]))
  const highlighted = plotMap.get(dragPlotKey ?? '') ?? selectedPlot
  const highlightShapeId = highlighted && highlighted.position.id === selectedPosition?.id ? highlighted.shape.id : null

  /** Platz unter der Maus; liegen mehrere übereinander (Zimmer in einer Hütte), der kleinste */
  const plotAt = (e: DragEvent): Plot | undefined => {
    const doc = selectedPosition && plans.get(selectedPosition.id)
    if (!doc || !mapImageRef.current) return undefined
    const rect = mapImageRef.current.getBoundingClientRect()
    const at: [number, number] = [(e.clientX - rect.left) / rect.width * doc.width, (e.clientY - rect.top) / rect.height * doc.height]
    return plots
      .filter(p => p.position.id === selectedPosition.id && pointInPolygon(at, flatten(p.shape)))
      .sort((a, b) => polygonArea(flatten(a.shape)) - polygonArea(flatten(b.shape)))[0]
  }

  const handleMapDrop = (e: DragEvent) => {
    e.preventDefault()
    setDragPlotKey(null)
    const roomId = e.dataTransfer.getData(ROOM_DRAG_TYPE)
    const regId = isPersonDrag(e, dragRegId) ? dragRegId : null
    if ((!roomId && !regId) || !mapImageRef.current) return
    const rect = mapImageRef.current.getBoundingClientRect()
    const x = Math.max(0, Math.min(100, ((e.clientX - rect.left) / rect.width) * 100))
    const y = Math.max(0, Math.min(100, ((e.clientY - rect.top) / rect.height) * 100))
    if (regId) {
      setDragRegId(null)
      const plot = plotAt(e)
      if (plot) placeOnPlot(regId, plot, { x, y })
      else if (selectedPosition) doPlaceOnMap({ registrationId: regId, positionId: selectedPosition.id, x, y })
      return
    }
    updateRoomPosMut.mutate({ roomId, x, y })
    setDraggingRoomId(null)
  }

  return (
    <div className="flex-1 flex overflow-hidden">
      {/* Left: participant list (hidden in layout-edit mode for more map space) */}
      {!layoutEdit && (
        <ParticipantListPanel {...participantListProps} hint={t('admin.playerDistribution.mapDragHint')} />
      )}

      {/* Right: position tabs + map canvas */}
      <div className="flex-1 flex flex-col overflow-hidden">

        {/* Position tabs + search */}
        <div className="flex gap-[4px] py-[8px] px-[12px] border-b border-b-ac-raised shrink-0 overflow-x-auto items-center">
          {data.positions.map(p => (
            <button key={p.id}
              onClick={() => setSelectedPosId(p.id)}
              className="py-[5px] px-[14px] border-0 rounded-[6px] cursor-pointer text-[13px] whitespace-nowrap" style={{ background: selectedPosition?.id === p.id ? '#4466ff' : 'var(--ac-raised)', color: selectedPosition?.id === p.id ? '#fff' : 'var(--ac-fg-subtle)' }}>
              {p.name}
              {p.backgroundImageUrl && <span className="ml-[4px] opacity-60">🖼</span>}
            </button>
          ))}
          <div className="ml-auto shrink-0 flex gap-[6px] items-center">
            {selectedPlan && (
              <>
                <button onClick={() => setMapZoom(z => Math.max(0.5, z / 1.25))} style={btnBase} aria-label={t('admin.sitePlan.zoomOut')} title={t('admin.sitePlan.zoomOut')}>−</button>
                <button onClick={() => setMapZoom(1)} style={{ ...btnBase, minWidth: 66 }} title={t('admin.playerDistribution.zoomReset')}>{Math.round(mapZoom * 100)} %</button>
                <button onClick={() => setMapZoom(z => Math.min(5, z * 1.25))} style={btnBase} aria-label={t('admin.sitePlan.zoomIn')} title={t('admin.sitePlan.zoomIn')}>+</button>
              </>
            )}
            {selectedPosition && <DrawPlanButton />}
            <SearchInput />
          </div>
        </div>

        {/* Map canvas + staging */}
        <div className="flex-1 flex overflow-hidden">

          {/* Map area — outer div has no overflow so the overlay isn't clipped */}
          <div className="flex-1 relative">
            {/* Scrollable map content */}
            <div
              className="absolute inset-0 overflow-auto"
              onDragOver={(e) => {
                const person = isPersonDrag(e, dragRegId)
                if (person || e.dataTransfer.types.includes(ROOM_DRAG_TYPE)) e.preventDefault()
                if (person) setDragPlotKey(plotAt(e)?.key ?? null)
              }}
              onDragLeave={(e) => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDragPlotKey(null) }}
              onDrop={handleMapDrop}
              onClick={clearSelection}
            >
              {!selectedPosition ? (
                <div className="p-[40px] text-fg-muted flex flex-col items-center gap-[14px] text-center">
                  <p className="m-0 max-w-[460px] leading-[1.5]">{t('admin.playerDistribution.planIntro')}</p>
                  <PlanUploadButton />
                  <PlanError />
                  <DrawPlanButton />
                  <button onClick={onCreateAreas} style={btnBase}>{t('admin.playerDistribution.createAreas')}</button>
                </div>
              ) : selectedPosition.backgroundImageUrl || selectedPlan ? (
                <div ref={mapImageRef} data-testid="map" className="relative inline-block">
                  {selectedPlan ? (
                    <svg viewBox={`0 0 ${selectedPlan.width} ${selectedPlan.height}`} role="img" aria-label={selectedPosition.name}
                      className="block select-none" style={{ width: PLAN_WIDTH * mapZoom, height: PLAN_WIDTH * mapZoom * selectedPlan.height / selectedPlan.width }}>
                      <rect width={selectedPlan.width} height={selectedPlan.height} fill="#f4f1e8" />
                      {selectedPosition.backgroundImageUrl && <PlanImage doc={selectedPlan} href={selectedPosition.backgroundImageUrl} />}
                      <PlanLayer doc={selectedPlan} camps={camps} px={selectedPlan.width / (PLAN_WIDTH * mapZoom)}
                        occupancy={mapOccupancy} interactive={takesPeople} highlightId={highlightShapeId}
                        onShapeClick={(e, s) => { e.stopPropagation(); toggleSelectedPlot(plotKey(selectedPosition.id, s.id)) }} />
                      {detailView && detailScene && selectedPlan.unitsPerMeter && detailRevision != null && <DetailOverlay scene={detailScene} unitsPerMeter={selectedPlan.unitsPerMeter} />}
                    </svg>
                  ) : (
                  <img
                    src={selectedPosition.backgroundImageUrl}
                    alt={selectedPosition.name}
                    className="block select-none max-w-[1150px] h-auto"
                    draggable={false}
                  />
                  )}
                  {selectedPlan && plots.filter(p => p.position.id === selectedPosition.id && p.people.length > 0).map(p => (
                    <PlotPeople key={p.key} plot={p} doc={selectedPlan} participantMap={participantMap} searchTerm={searchTerm} />
                  ))}
                  {mapRooms.map(r => (
                    // Jeder Block ist eine eigene Stapelebene (transform): der Block unter der Maus muss als Ganzes nach oben,
                    // sonst liegt sein Hover-Fenster unter den Nachbarblöcken.
                    <div key={r.id}
                      onMouseEnter={() => setHoveredMapRoomId(r.id)}
                      onMouseLeave={() => setHoveredMapRoomId(prev => prev === r.id ? null : prev)}
                      className="absolute [transform:translate(-50%,-50%)]" style={{ left: `${r.x}%`, top: `${r.y}%`, zIndex: draggingRoomId === r.id ? 10 : hoveredMapRoomId === r.id ? 20 : selectedRoomId === r.id ? 15 : 1 }}>
                      <div className="relative">
                        <MiniMapRoomBlock
                          room={r}
                          assignments={data.assignments}
                          participantMap={participantMap}
                          searchTerm={searchTerm}
                          selected={selectedRoomId === r.id}
                          onDragStart={() => setDraggingRoomId(r.id)}
                          onDragEnd={() => setDraggingRoomId(null)}
                          onSelect={openRoom}
                          dragRegId={dragRegId}
                          onParticipantDropOnRoom={roomBlockProps.onParticipantDropOnRoom}
                        />
                        <button
                          onClick={e => { e.stopPropagation(); clearRoomPosMut.mutate(r.id) }}
                          title={t('admin.playerDistribution.removeFromMap')}
                          className="absolute top-[-7px] right-[-7px] w-[16px] h-[16px] bg-ac-line border border-ac-fill-dim rounded-[50%] text-fg-soft text-[9px] cursor-pointer flex items-center justify-center leading-none">
                          ✕
                        </button>
                      </div>
                    </div>
                  ))}
                  {data.markers.filter(m => m.positionId === selectedPosition.id && !plotOf(m.shapeId, m.positionId)).map(m => {
                    const person = participantMap.get(m.registrationId)
                    return person && (
                      <MapPerson key={m.registrationId} participant={person} marker={m}
                        dragging={dragRegId === m.registrationId} draggable={!layoutEdit} searchTerm={searchTerm}
                        onDragStart={() => setDragRegId(m.registrationId)}
                        onDragEnd={endPersonDrag}
                        onRemove={() => doAssign(m.registrationId, null, 0)} />
                    )
                  })}
                </div>
              ) : (
                <div className="flex flex-col items-center justify-center h-full gap-[12px] text-fg-dim">
                  <p className="text-[14px]">{t('admin.playerDistribution.noBackgroundImage', { name: selectedPosition.name })}</p>
                  <PlanUploadButton />
                  <PlanError />
                  <DrawPlanButton />
                </div>
              )}
            </div>

            <OpenRoomsPanel />
          </div>

          {/* Staging area */}
          {selectedPosition && data.rooms.length > 0 && (
            <div
              onDragOver={(e) => { if (e.dataTransfer.types.includes(ROOM_DRAG_TYPE)) e.preventDefault() }}
              onDrop={(e) => {
                e.preventDefault()
                const roomId = e.dataTransfer.getData(ROOM_DRAG_TYPE)
                if (roomId) { clearRoomPosMut.mutate(roomId); setDraggingRoomId(null) }
              }}
              className="w-[210px] border-l border-l-ac-raised overflow-y-auto p-[12px] bg-ac-bg shrink-0">
              <p className="text-[11px] text-fg-dim mt-0 mx-0 mb-[10px] uppercase tracking-[0.07em]">
                {t('admin.playerDistribution.notInArea')}
              </p>
              {stagingRooms.length === 0
                ? <p className="text-[12px] text-at-muted">{t('admin.playerDistribution.allRoomsPlaced')}</p>
                : stagingRooms.map(r => (
                    <div key={r.id} className="mb-[10px]">
                      <RoomBlock room={r} {...roomBlockProps} compact mapDraggable layoutEdit={false} overbooked={overbookedRoomIds.has(r.id)}
                        selected={selectedRoomId === r.id} onSelect={toggleSelectedRoom} />
                    </div>
                  ))
              }
            </div>
          )}
        </div>
      </div>
    </div>
  )
}
