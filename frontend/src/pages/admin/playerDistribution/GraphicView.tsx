import { useMemo, useRef } from 'react'
import { useTranslation } from 'react-i18next'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { DrawPlanButton, PlanError, PlanUploadButton, SearchInput } from './controls'
import { useDistribution } from './DistributionContext'
import { buildRoomsByPosition } from './derive'
import { SELECTED_COLOR } from './helpers'
import { ParticipantListPanel } from './ParticipantListPanel'
import { PlotBlock } from './PlotBlock'
import { RoomBlock } from './RoomBlock'
import { btnBase, primaryBtn, toggleBtn } from './styles'
import type { MobilePane } from './types'
import { useBlockProps } from './useBlockProps'

/** Blockansicht: Teilnehmerliste und alle Zimmer und Plätze je Areal; auf dem Handy abwechselnd statt nebeneinander */
export function GraphicView({ mobilePane, setMobilePane, onCreateRooms }: {
  mobilePane: MobilePane
  setMobilePane: (pane: MobilePane) => void
  onCreateRooms: () => void
}) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const {
    data, plots, filter, overbookedRoomIds, selectedRoomId, selectedPlotKey, selectedRoom, selectedPlot, toggleSelectedRoom,
    clearSelection, setView,
  } = useDistribution()
  const { roomBlockProps, participantListProps, plotBlockProps } = useBlockProps()
  const roomsByPosition = useMemo(() => buildRoomsByPosition(data, plots), [data, plots])
  const totalBeds = data.rooms.reduce((s, r) => s + r.bedCount, 0)
  const assignedCount = data.assignments.length

  const paneTopRef = useRef<HTMLDivElement>(null)
  // Beim Wechsel an den Anfang der Liste springen (sonst bleibt man mitten in der anderen Liste stehen)
  const switchPane = (pane: MobilePane) => {
    setMobilePane(pane)
    requestAnimationFrame(() => {
      const el = paneTopRef.current
      const scroller = document.querySelector('.admin-layout > div:last-child')
      if (el && scroller && el.getBoundingClientRect().top < scroller.getBoundingClientRect().top) el.scrollIntoView({ block: 'start' })
    })
  }

  return (
    <>
      {/* Handy: Umschalter Teilnehmer/Zimmer, bleibt beim Scrollen oben stehen */}
      {isMobile && <div ref={paneTopRef} aria-hidden="true" />}
      {isMobile && (
        <div role="tablist" className="sticky top-0 z-20 flex gap-[6px] py-[8px] px-[12px] bg-ac-sunken border-b border-b-ac-overlay">
          {(['participants', 'rooms'] as const).map(pane => (
            <button key={pane} role="tab" aria-selected={mobilePane === pane} onClick={() => switchPane(pane)}
              style={{ ...toggleBtn(mobilePane === pane), flex: 1, padding: '9px 8px' }}>
              {pane === 'participants'
                ? t('admin.playerDistribution.mobileParticipants', { count: filter.visibleCount })
                : data.rooms.length === 0 && plots.length > 0
                ? t('admin.playerDistribution.mobilePlots', { count: plots.length })
                : t('admin.playerDistribution.mobileRooms', { assigned: assignedCount, totalBeds })}
            </button>
          ))}
        </div>
      )}
      <div style={isMobile ? { display: 'flex', flexDirection: 'column' } : { flex: 1, display: 'flex', overflow: 'hidden' }}>
        {(!isMobile || mobilePane === 'participants') && (
          <ParticipantListPanel {...participantListProps} fullWidth={isMobile}
            hint={isMobile ? t('admin.playerDistribution.mobilePickRoomFirst') : null} />
        )}
        {(!isMobile || mobilePane === 'rooms') && (
        <div style={isMobile
          ? { padding: 12, display: 'flex', flexDirection: 'column', gap: 20 }
          : { flex: 1, overflowY: 'auto', padding: 20, display: 'flex', flexDirection: 'column', gap: 24 }}
          onClick={clearSelection}>
          {data.rooms.length + plots.length > 0 && (
            <div className="flex gap-[8px]" style={{ justifyContent: isMobile ? 'stretch' : 'flex-end', marginBottom: isMobile ? 0 : -12, flexDirection: isMobile ? 'column' : 'row' }} onClick={e => e.stopPropagation()}>
              <SearchInput />
              {isMobile && !selectedRoom && !selectedPlot && (
                <p className="m-0 text-[12px] leading-[1.4] text-fg-muted">{t('admin.playerDistribution.mobileAssignHint')}</p>
              )}
            </div>
          )}
          {data.rooms.length + plots.length === 0 && (
            <div className="text-fg-dim text-[14px] pt-[40px] text-center">
              <p>{t('admin.playerDistribution.noRoomsYet')}</p>
              <button onClick={onCreateRooms} className="py-[8px] px-[20px] bg-[#4466ff] border-0 rounded-[8px] text-white cursor-pointer mt-[8px]">
                {t('admin.playerDistribution.createRooms')}
              </button>
              {/* Der Lageplan ist ein Werkzeug für den Computer */}
              {!isMobile && (
                <div className="mt-[28px] flex flex-col items-center gap-[10px]">
                  <p className="m-0 max-w-[460px] leading-[1.5] text-fg-muted">{t('admin.playerDistribution.planInstead')}</p>
                  {data.positions.some(p => p.backgroundImageUrl)
                    ? <button onClick={() => setView('map')} style={btnBase}>{t('admin.playerDistribution.toMap')}</button>
                    : <PlanUploadButton />}
                  <PlanError />
                  <DrawPlanButton />
                </div>
              )}
            </div>
          )}
          {roomsByPosition.map(({ position, rooms, plots: areaPlots }) => (
            <div key={position?.id ?? '__none__'}>
              <h3 className="mt-0 mx-0 mb-[10px] text-[12px] text-fg-muted font-semibold uppercase tracking-[0.06em]">
                {position?.name ?? t('admin.playerDistribution.noArea')}
              </h3>
              <div className="flex flex-wrap gap-[12px]">
                {rooms.map(r => (
                  <RoomBlock key={r.id} room={r} {...roomBlockProps} overbooked={overbookedRoomIds.has(r.id)}
                    selected={selectedRoomId === r.id} onSelect={toggleSelectedRoom} />
                ))}
                {areaPlots.map(p => <PlotBlock key={p.key} plot={p} {...plotBlockProps} selected={selectedPlotKey === p.key} />)}
              </div>
            </div>
          ))}
        </div>
        )}
      </div>

      {/* Handy: Leiste zum markierten Zimmer — wechselt zwischen Zimmern und Teilnehmern, zeigt die Belegung */}
      {isMobile && (selectedRoom || selectedPlot) && (() => {
        const used = selectedPlot ? selectedPlot.people.length : data.assignments.filter(a => a.roomId === selectedRoom!.id).length
        const beds = selectedPlot ? selectedPlot.shape.capacity : selectedRoom!.bedCount
        const name = selectedPlot ? selectedPlot.shape.name || selectedPlot.position.name : selectedRoom!.name
        return (
          <div className="sticky bottom-0 z-20 mt-auto flex items-center gap-[8px] py-[10px] px-[12px] bg-ac-info-bg" style={{ borderTop: `2px solid ${SELECTED_COLOR}` }}>
            <div className="flex-1 min-w-0">
              <div className="text-fg-strong text-[14px] font-semibold overflow-hidden text-ellipsis whitespace-nowrap">{name}</div>
              <div className="text-[12px]" style={{ color: beds && used >= beds ? 'var(--ac-fg-danger-strong)' : 'var(--ac-fg-info)' }}>
                {!beds ? t('admin.playerDistribution.mobilePeople', { count: used })
                  : t(selectedPlot ? 'admin.playerDistribution.mobilePlaces' : 'admin.playerDistribution.mobileOccupancy', { used, beds })}
              </div>
            </div>
            <button onClick={() => switchPane(mobilePane === 'rooms' ? 'participants' : 'rooms')}
              style={{ ...primaryBtn, padding: '9px 14px' }}>
              {mobilePane === 'rooms' ? t('admin.playerDistribution.mobileAddPeople') : t('admin.playerDistribution.mobileDone')}
            </button>
            <button onClick={clearSelection}
              aria-label={t('admin.playerDistribution.mobileUnselect')} title={t('admin.playerDistribution.mobileUnselect')}
              style={{ ...btnBase, padding: '9px 12px' }}>×</button>
          </div>
        )
      })()}
    </>
  )
}
