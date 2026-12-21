import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { flatten, labelPoint } from '../../../utils/sitePlan/geometry'
import type { SitePlanDoc } from '../../../utils/sitePlan/types'
import { ROOM_DRAG_TYPE, isPersonDrag, markColor, markShadow, matchesSearch } from './helpers'
import { ParticipantCard, PersonDot, PersonIcon } from './ParticipantCard'
import type { Assignment, MapMarker, Participant, Plot, Room } from './types'

// Was auf dem Lageplan liegt: platzierte Zimmer, frei liegende Personen, Personen auf gezeichneten Plätzen

interface MiniMapRoomBlockProps {
  room: Room
  assignments: Assignment[]
  participantMap: Map<string, Participant>
  searchTerm?: string
  selected?: boolean
  onDragStart: () => void
  onDragEnd: () => void
  onSelect: (roomId: string) => void
  dragRegId: string | null
  onParticipantDropOnRoom: (roomId: string) => void
}

/** Platziertes Zimmer auf dem Grundriss, mit Belegung im Hover-Fenster */
export function MiniMapRoomBlock({ room, assignments, participantMap, searchTerm, selected, onDragStart, onDragEnd, onSelect, dragRegId, onParticipantDropOnRoom }: MiniMapRoomBlockProps) {
  const [hovered, setHovered] = useState(false)
  const [dragOver, setDragOver] = useState(false)

  const slotAssignments = assignments
    .filter(a => a.roomId === room.id)
    .sort((a, b) => a.slotIndex - b.slotIndex)

  const occupied = slotAssignments.length
  const free = room.bedCount - occupied

  const isHighlighted = !!searchTerm && slotAssignments.some(a => matchesSearch(participantMap.get(a.registrationId), searchTerm))
  const mark = markColor(selected, isHighlighted)

  return (
    <div
      data-room-block={room.id}
      data-marked={mark ? (selected ? 'selected' : 'search') : undefined}
      draggable
      onDragStart={e => {
        e.dataTransfer.setData(ROOM_DRAG_TYPE, room.id)
        e.dataTransfer.effectAllowed = 'move'
        onDragStart()
      }}
      onDragEnd={onDragEnd}
      onMouseEnter={() => setHovered(true)}
      onMouseLeave={() => setHovered(false)}
      onClick={e => { e.stopPropagation(); onSelect(room.id) }}
      onDragOver={e => {
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation(); setDragOver(true)
      }}
      onDragLeave={() => setDragOver(false)}
      onDrop={e => {
        setDragOver(false)
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation()
        onParticipantDropOnRoom(room.id)
      }}
      className="relative rounded-[8px] py-[5px] px-[9px] cursor-pointer min-w-[90px] max-w-[150px] select-none [transition:box-shadow_0.2s,border-color_0.2s]" style={{ background: dragOver && dragRegId ? 'var(--ac-info-bg)' : selected ? 'var(--ac-info-bg)' : 'var(--ac-raised)', border: `2px solid ${mark ?? 'var(--ac-line-soft)'}`, boxShadow: mark ? markShadow(mark) : '0 2px 8px rgba(0,0,0,0.5)' }}
    >
      <div className="text-[11px] font-semibold text-fg-normal whitespace-nowrap overflow-hidden text-ellipsis max-w-[130px]">
        {room.name}
      </div>
      <div className="text-[11px] mt-[1px]" style={{ color: free === 0 ? 'var(--ac-fg-danger-strong)' : 'var(--ac-fg-success)' }}>
        {occupied}/{room.bedCount}
      </div>

      {/* Hover tooltip */}
      {hovered && !selected && (
        <div
          onClick={e => e.stopPropagation()}
          className="absolute top-full left-0 mt-[6px] bg-ac-sunken border border-ac-line rounded-[8px] py-[8px] px-[10px] z-100 min-w-[180px] shadow-[0_4px_16px_rgba(0,0,0,0.7)] pointer-events-none"
        >
          <div className="text-[10px] text-fg-faint mb-[5px] uppercase tracking-[0.06em]">
            {room.name}
          </div>
          {Array.from({ length: room.bedCount }, (_, i) => {
            const a = slotAssignments.find(a => a.slotIndex === i)
            const p = a ? participantMap.get(a.registrationId) : undefined
            const nameMatch = p && searchTerm && `${p.firstName} ${p.lastName}`.toLowerCase().includes(searchTerm.toLowerCase())
            return (
              <div key={i} className="flex gap-[6px] items-center py-[3px] px-0" style={{ borderBottom: i < room.bedCount - 1 ? '1px solid var(--ac-raised)' : 'none' }}>
                <span className="text-[10px] text-at-muted w-[14px] shrink-0">{i + 1}</span>
                {p ? (
                  <>
                    <PersonIcon participant={p} size={13} />
                    <span className="text-[12px]" style={{ color: nameMatch ? 'var(--ac-fg-warning)' : 'var(--ac-fg-normal)', fontWeight: nameMatch ? 600 : 400 }}>
                      {p.firstName} {p.lastName}
                    </span>
                  </>
                ) : (
                  <span className="text-[11px] text-at-muted">—</span>
                )}
              </div>
            )
          })}
        </div>
      )}
    </div>
  )
}

/** Frei auf dem Lageplan liegende Person */
export function MapPerson({ participant, marker, dragging, draggable, searchTerm, onDragStart, onDragEnd, onRemove }: {
  participant: Participant
  marker: MapMarker
  dragging: boolean
  draggable: boolean
  searchTerm: string
  onDragStart: () => void
  onDragEnd: () => void
  onRemove: () => void
}) {
  const { t } = useTranslation()
  const [hovered, setHovered] = useState(false)
  return (
    <div
      data-map-person={participant.id}
      onMouseEnter={() => setHovered(true)}
      onMouseLeave={() => setHovered(false)}
      onClick={e => e.stopPropagation()}
      onDoubleClick={e => { e.stopPropagation(); onRemove() }}
      className="absolute [transform:translate(-50%,-50%)]" style={{ left: `${marker.x}%`, top: `${marker.y}%`, zIndex: hovered ? 19 : 2 }}
    >
      <ParticipantCard participant={participant} size={44} onMap dragging={dragging} draggable={draggable}
        searchHit={matchesSearch(participant, searchTerm)} onDragStart={onDragStart} onDragEnd={onDragEnd} />
      <button type="button" onClick={onRemove} data-remove-map-person={participant.id}
        onFocus={() => setHovered(true)} onBlur={() => setHovered(false)}
        title={t('admin.playerDistribution.removePersonFromMap')} aria-label={t('admin.playerDistribution.removePersonFromMap')}
        // Nur bei Maus oder Tastaturfokus sichtbar, sonst verdecken die Knöpfe bei vielen Personen den Plan
        className="absolute top-[-7px] right-[-7px] w-[18px] h-[18px] p-0 bg-ac-line border border-ac-fill rounded-[50%] text-fg-strong text-[11px] leading-none cursor-pointer flex items-center justify-center" style={{ opacity: hovered && !dragging ? 1 : 0 }}>
        ×
      </button>
    </div>
  )
}

/** Kleine Kacheln der Personen auf einem Platz, unter seiner Beschriftung auf dem Plan */
export function PlotPeople({ plot, doc, participantMap, searchTerm }: {
  plot: Plot
  doc: SitePlanDoc
  participantMap: Map<string, Participant>
  searchTerm: string
}) {
  const { at } = labelPoint(flatten(plot.shape))
  const max = 10
  return (
    <div className="absolute [transform:translate(-50%,17px)] w-[88px] flex flex-wrap justify-center gap-[2px] pointer-events-none" style={{ left: `${at[0] / doc.width * 100}%`, top: `${at[1] / doc.height * 100}%` }}>
      {plot.people.slice(0, max).map(id => {
        const person = participantMap.get(id)
        return person && <PersonDot key={id} participant={person} hit={matchesSearch(person, searchTerm)} />
      })}
      {plot.people.length > max && (
        <span className="text-[10px] font-bold text-white bg-[color:rgba(0,0,0,0.78)] rounded-[4px] py-[1px] px-[3px]">+{plot.people.length - max}</span>
      )}
    </div>
  )
}
