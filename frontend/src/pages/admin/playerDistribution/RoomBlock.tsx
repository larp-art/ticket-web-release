import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { OPEN_ROOM_DRAG_TYPE, ROOM_DRAG_TYPE, isPersonDrag, markColor, markShadow, matchesSearch } from './helpers'
import { ParticipantCard } from './ParticipantCard'
import type { Assignment, Participant, Room } from './types'

export interface RoomBlockProps {
  room: Room
  assignments: Assignment[]
  participantMap: Map<string, Participant>
  dragRegId: string | null
  draggingRoomId: string | null
  layoutEdit: boolean
  mapDraggable?: boolean
  compact?: boolean
  overbooked?: boolean
  onParticipantDrop: (roomId: string, slotIndex: number) => void
  /** Person auf das Zimmer gezogen, ohne ein Bett zu treffen: nächstes freies Bett */
  onParticipantDropOnRoom: (roomId: string) => void
  onParticipantDragStart: (regId: string) => void
  onParticipantDragEnd: () => void
  onRoomDragStart?: (roomId: string) => void
  onRoomDragEnd?: () => void
  onParticipantDoubleClick?: (regId: string) => void
  /** Kleines × oben rechts an jeder Person: nimmt sie aus dem Zimmer */
  onParticipantRemove?: (regId: string) => void
  selected?: boolean
  searchTerm?: string
  onSelect?: (roomId: string) => void
}

/** Zimmer mit seinen Betten: Blockansicht, geöffnete Zimmer auf der Karte und Ablage */
export function RoomBlock({
  room, assignments, participantMap, dragRegId, draggingRoomId, layoutEdit, mapDraggable, compact, overbooked,
  onParticipantDrop, onParticipantDropOnRoom, onParticipantDragStart, onParticipantDragEnd, onRoomDragStart, onRoomDragEnd,
  onParticipantDoubleClick, onParticipantRemove, selected, searchTerm = '', onSelect,
}: RoomBlockProps) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const [slotDragOver, setSlotDragOver] = useState<number | null>(null)
  const [roomDragOver, setRoomDragOver] = useState(false)

  const slotMap = useMemo(() => {
    const m = new Map<number, string>()
    assignments.filter(a => a.roomId === room.id).forEach(a => m.set(a.slotIndex, a.registrationId))
    return m
  }, [assignments, room.id])

  const slotSize = compact ? 48 : 60
  const isDraggable = mapDraggable ?? layoutEdit
  const isDraggingThis = draggingRoomId === room.id
  const bc = room.bedCount
  const slotGridCols = bc <= 4 ? bc : bc <= 8 ? Math.ceil(bc / 2) : Math.ceil(bc / 3)
  const searchHit = [...slotMap.values()].some(id => matchesSearch(participantMap.get(id), searchTerm))
  const mark = markColor(selected, searchHit)

  return (
    <div
      data-room-block={room.id}
      data-marked={mark ? (selected ? 'selected' : 'search') : undefined}
      onClick={onSelect ? (e) => { e.stopPropagation(); onSelect(room.id) } : undefined}
      className="rounded-[10px] [transition:box-shadow_0.15s,border-color_0.15s]" style={{ background: roomDragOver && dragRegId ? 'var(--ac-info-bg)' : 'var(--ac-raised)', border: `1px solid ${mark ?? (overbooked ? 'var(--ac-danger-solid)' : 'var(--ac-line-soft)')}`, padding: compact ? '8px 10px 10px' : '10px 12px 12px', minWidth: compact ? 140 : 180, width: isMobile && !compact ? '100%' : undefined, cursor: isDraggable ? 'grab' : onSelect ? 'pointer' : 'default', opacity: isDraggingThis ? 0.5 : 1, boxShadow: mark ? markShadow(mark) : overbooked ? '0 0 0 1px color-mix(in srgb, var(--ac-danger-solid) 27%, transparent)' : undefined }}
      draggable={isDraggable}
      onDragStart={(e) => {
        if (!isDraggable) return
        e.stopPropagation()
        e.dataTransfer.setData(ROOM_DRAG_TYPE, room.id)
        e.dataTransfer.effectAllowed = 'move'
        onRoomDragStart?.(room.id)
      }}
      onDragEnd={() => onRoomDragEnd?.()}
      // Über einem Bett fängt das Bett ab (stopPropagation), hier kommt nur der Rest des Zimmers an
      onDragOver={(e) => {
        if (layoutEdit || !isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation(); setRoomDragOver(true)
      }}
      onDragLeave={() => setRoomDragOver(false)}
      onDrop={(e) => {
        setRoomDragOver(false)
        if (layoutEdit || !isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation()
        onParticipantDropOnRoom(room.id)
      }}
    >
      <div className="text-[12px] font-semibold text-fg-normal mb-[6px] flex items-center gap-[4px]">
        {isDraggable && <span className="text-fg-dim text-[14px] leading-none">⠿</span>}
        <span className="flex-1 overflow-hidden text-ellipsis whitespace-nowrap">
          {room.name}
          {room.positionDetail && <span className="font-normal text-fg-faint ml-[6px]">{room.positionDetail}</span>}
        </span>
        <span className="text-at-muted text-[10px] shrink-0">{room.bedCount}×</span>
      </div>
      <div className="grid gap-[4px]" style={{ gridTemplateColumns: isMobile && !compact ? `repeat(auto-fill, ${slotSize + 6}px)` : `repeat(${slotGridCols}, ${slotSize + 6}px)` }}>
        {Array.from({ length: room.bedCount }, (_, i) => {
          const occupantId = slotMap.get(i)
          const occupant = occupantId ? participantMap.get(occupantId) : undefined
          const isTarget = slotDragOver === i && !layoutEdit
          const isSelf = occupantId === dragRegId

          return (
            <div
              key={i}
              onDragOver={(e) => {
                if (!layoutEdit && !e.dataTransfer.types.includes(ROOM_DRAG_TYPE) && !e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)) {
                  e.preventDefault(); e.stopPropagation(); setSlotDragOver(i)
                }
              }}
              onDragLeave={() => setSlotDragOver(null)}
              onDrop={(e) => {
                if (layoutEdit) return
                e.preventDefault()
                e.stopPropagation()
                setSlotDragOver(null)
                onParticipantDrop(room.id, i)
              }}
              className="rounded-[8px] flex items-center justify-center [transition:border-color_0.1s,background_0.1s] relative" style={{ width: slotSize + 6, minHeight: slotSize + 32, border: `2px dashed ${isTarget ? 'var(--ac-accent)' : 'var(--at-border)'}`, background: isTarget ? 'var(--ac-info-bg)' : 'transparent' }}
            >
              {occupant && onParticipantRemove && !layoutEdit && (
                <button
                  type="button"
                  data-remove-participant={occupantId}
                  onClick={(e) => { e.stopPropagation(); onParticipantRemove(occupantId!) }}
                  title={t('admin.playerDistribution.removeFromRoom')}
                  aria-label={t('admin.playerDistribution.removeFromRoom')}
                  className="absolute top-[-7px] right-[-7px] z-2 p-0 bg-ac-line border border-ac-fill rounded-[50%] text-fg-strong leading-none cursor-pointer flex items-center justify-center" style={{ width: isMobile ? 26 : 18, height: isMobile ? 26 : 18, fontSize: isMobile ? 14 : 11 }}>
                  ×
                </button>
              )}
              {occupant ? (
                <div
                  className="contents"
                  onClick={(e) => e.stopPropagation()}
                  onDoubleClick={(e) => { e.stopPropagation(); if (occupantId) onParticipantDoubleClick?.(occupantId) }}
                >
                  <ParticipantCard
                    participant={occupant}
                    size={slotSize}
                    searchHit={matchesSearch(occupant, searchTerm)}
                    dragging={isSelf}
                    draggable={!layoutEdit}
                    onDragStart={(e) => { e.stopPropagation(); onParticipantDragStart(occupantId!) }}
                    onDragEnd={onParticipantDragEnd}
                  />
                </div>
              ) : (
                <span className="text-[10px] text-at-muted">{i + 1}</span>
              )}
            </div>
          )
        })}
      </div>
    </div>
  )
}
