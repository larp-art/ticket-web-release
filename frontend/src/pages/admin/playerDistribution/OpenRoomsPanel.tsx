import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useDistribution } from './DistributionContext'
import { OPEN_ROOM_DRAG_TYPE, SELECTED_COLOR } from './helpers'
import { PlotBlock } from './PlotBlock'
import { RoomBlock } from './RoomBlock'
import type { Room } from './types'
import { useBlockProps } from './useBlockProps'

/** Geöffnete Zimmer: rechts über der Karte untereinander, eigener Scrollbereich. Neu geöffnete kommen nach oben,
 *  umsortieren per Griff ⠿. Darüber der markierte Platz. */
export function OpenRoomsPanel() {
  const { t } = useTranslation()
  const {
    roomMap, openRoomIds, selectedPlot, setSelectedPlotKey, selectedRoomId, overbookedRoomIds, toggleSelectedRoom,
    closeRoom, closeAllRooms, moveOpenRoom,
  } = useDistribution()
  const { roomBlockProps, plotBlockProps } = useBlockProps()
  const [dragOpenRoomId, setDragOpenRoomId] = useState<string | null>(null)
  const [openDrop, setOpenDrop] = useState<{ id: string; after: boolean } | null>(null)
  const openRooms = openRoomIds.map(id => roomMap.get(id)).filter((r): r is Room => !!r)

  if (openRooms.length === 0 && !selectedPlot) return null
  return (
    <div
      data-testid="open-rooms"
      onClick={e => e.stopPropagation()}
      className="absolute top-[12px] right-[12px] bottom-[12px] z-50 flex flex-col items-end pointer-events-none">
      <div data-testid="open-rooms-scroll" className="pointer-events-auto max-h-full overflow-y-auto overscroll-contain bg-[color:rgba(13,13,13,0.96)] border border-ac-line-soft rounded-[12px] shadow-[0_8px_32px_rgba(0,0,0,0.85)] [backdrop-filter:blur(4px)] pt-[8px] px-[10px] pb-[10px] flex flex-col gap-[10px]">
        {selectedPlot && <PlotBlock plot={selectedPlot} {...plotBlockProps} selected onSelect={() => {}} onClose={() => setSelectedPlotKey(null)} />}
        {openRooms.length > 0 && (
        <div className="flex justify-between items-center gap-[16px] sticky top-[-8px] z-3 bg-[color:rgb(13,13,13)] mt-[-8px] mx-[-10px] mb-0 pt-[8px] px-[10px] pb-[6px]">
          <span className="text-[11px] text-fg-subtle uppercase tracking-[0.07em]">
            {t('admin.playerDistribution.openRooms', { count: openRooms.length })}
          </span>
          {openRooms.length > 1 && (
            <button onClick={closeAllRooms}
              className="[background:none] border-0 text-fg-muted text-[11px] cursor-pointer p-0">
              {t('admin.playerDistribution.closeAll')}
            </button>
          )}
        </div>
        )}
        {openRooms.map(room => {
          const dropHere = openDrop?.id === room.id && dragOpenRoomId !== room.id
          return (
            <div key={room.id}
              data-open-room={room.id}
              onDragOver={e => {
                if (!e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)) return
                e.preventDefault()
                const r = e.currentTarget.getBoundingClientRect()
                setOpenDrop({ id: room.id, after: e.clientY > r.top + r.height / 2 })
              }}
              onDragLeave={() => setOpenDrop(prev => prev?.id === room.id ? null : prev)}
              onDrop={e => {
                if (!e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)) return
                e.preventDefault()
                const id = e.dataTransfer.getData(OPEN_ROOM_DRAG_TYPE)
                const r = e.currentTarget.getBoundingClientRect()
                if (id) moveOpenRoom(id, room.id, e.clientY > r.top + r.height / 2)
                setOpenDrop(null); setDragOpenRoomId(null)
              }}
              style={{
                opacity: dragOpenRoomId === room.id ? 0.4 : 1,
                borderTop: `2px solid ${dropHere && !openDrop?.after ? SELECTED_COLOR : 'transparent'}`,
                borderBottom: `2px solid ${dropHere && openDrop?.after ? SELECTED_COLOR : 'transparent'}`,
              }}>
              <div className="flex items-center gap-[8px] mb-[6px]">
                <span
                  draggable
                  data-open-room-handle={room.id}
                  onDragStart={e => {
                    e.dataTransfer.setData(OPEN_ROOM_DRAG_TYPE, room.id)
                    e.dataTransfer.effectAllowed = 'move'
                    setDragOpenRoomId(room.id)
                  }}
                  onDragEnd={() => { setDragOpenRoomId(null); setOpenDrop(null) }}
                  title={t('admin.playerDistribution.reorderRoom')}
                  className="cursor-grab text-fg-subtle text-[15px] leading-none select-none">
                  ⠿
                </span>
                <span className="flex-1 text-[11px] uppercase tracking-[0.07em] font-semibold" style={{ color: selectedRoomId === room.id ? 'var(--ac-fg-info)' : 'var(--ac-fg-muted)' }}>
                  {room.name}
                </span>
                <button
                  onClick={() => closeRoom(room.id)}
                  title={t('admin.playerDistribution.closeRoom')}
                  aria-label={t('admin.playerDistribution.closeRoom')}
                  className="[background:none] border-0 text-fg-subtle text-[18px] leading-none cursor-pointer p-0">
                  ×
                </button>
              </div>
              <RoomBlock
                room={room}
                {...roomBlockProps}
                layoutEdit={false}
                mapDraggable={false}
                overbooked={overbookedRoomIds.has(room.id)}
                selected={selectedRoomId === room.id}
                onSelect={toggleSelectedRoom}
              />
            </div>
          )
        })}
      </div>
    </div>
  )
}
