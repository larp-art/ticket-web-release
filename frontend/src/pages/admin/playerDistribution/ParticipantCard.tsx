import type { DragEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { personInitials } from '../../../utils/groupColors'
import { CampBadge } from '../../../components/CampBadge'
import { SEARCH_COLOR, markShadow } from './helpers'
import { useTile } from './tiles'
import type { Participant } from './types'

// Kacheln einer Person: groß in Liste und Betten, klein im Hover-Fenster und auf dem Plan

interface CardProps {
  participant: Participant
  size?: number
  assigned?: boolean
  dragging?: boolean
  draggable?: boolean
  onDragStart?: (e: DragEvent) => void
  onDragEnd?: (e: DragEvent) => void
  searchHit?: boolean
  onClick?: () => void
  clickTitle?: string
  /** Auf dem Lageplan: Name mit eigenem Grund, damit er auf jedem Bild lesbar ist */
  onMap?: boolean
}

export function ParticipantCard({ participant, size = 60, assigned, dragging, draggable: isDraggable = true, onDragStart, onDragEnd, searchHit, onClick, clickTitle, onMap }: CardProps) {
  const { t } = useTranslation()
  const scheme = useTile(participant)
  const initials = personInitials(participant.firstName, participant.lastName)
  const name = `${participant.firstName} ${participant.lastName}`
  const tooltip = t('admin.playerDistribution.cardTooltip', {
    name,
    group: participant.assignedGroup || t('admin.playerDistribution.noGroup'),
    camp: scheme.camp?.name ?? '—',
    category: participant.participantCategoryName ?? '—',
    status: participant.status,
  })

  return (
    <div
      data-participant={participant.id}
      draggable={isDraggable}
      onDragStart={onDragStart}
      onDragEnd={onDragEnd}
      onClick={onClick ? (e) => { e.stopPropagation(); onClick() } : undefined}
      title={clickTitle ? `${tooltip}\n\n${clickTitle}` : tooltip}
      className="flex flex-col items-center gap-[3px] select-none shrink-0" style={{ width: size, cursor: onClick ? 'pointer' : isDraggable ? 'grab' : 'default', opacity: dragging ? 0.4 : 1 }}
    >
      <div className="rounded-[10px] flex items-center justify-center font-bold shrink-0" style={{ width: size, height: size, background: scheme.bg, color: scheme.text, fontSize: size * 0.33, boxShadow: searchHit ? markShadow(SEARCH_COLOR) : assigned ? 'none' : '0 2px 6px rgba(0,0,0,0.4)', opacity: assigned && !searchHit ? 0.5 : 1 }}>
        {scheme.crest && scheme.camp ? <CampBadge camp={scheme.camp} size={size} radius={10} /> : initials}
      </div>
      {/* Fixed height so all cards have uniform total height */}
      <div style={{
        width: size,
        ...(onMap
          ? { maxHeight: 28, background: 'rgba(0,0,0,0.78)', borderRadius: 4, padding: '1px 3px', boxSizing: 'border-box' as const }
          : { height: 28 }),
        textAlign: 'center',
        fontSize: 10,
        lineHeight: 1.3,
        color: onMap ? '#ffffff' : assigned ? 'var(--at-muted)' : 'var(--ac-fg-normal)',
        wordBreak: 'break-word',
        overflow: 'hidden',
        display: '-webkit-box',
        WebkitLineClamp: 2,
        WebkitBoxOrient: 'vertical',
      }}>
        {name}
      </div>
    </div>
  )
}

export function PersonIcon({ participant, size = 14 }: { participant: Participant; size?: number }) {
  const scheme = useTile(participant)
  if (scheme.crest && scheme.camp) return <CampBadge camp={scheme.camp} size={size} />
  if (!participant.assignedGroup && !scheme.camp) return null
  return (
    <span className="rounded-[3px] shrink-0 inline-flex items-center justify-center font-bold" style={{ width: size, height: size, background: scheme.bg, color: scheme.text, fontSize: Math.floor(size * 0.55) }}>
      {personInitials(participant.firstName, participant.lastName)}
    </span>
  )
}

export function PersonDot({ participant, hit }: { participant: Participant; hit: boolean }) {
  const tile = useTile(participant)
  return (
    <span className="inline-flex rounded-[4px]" style={{ outline: `${hit ? 3 : 1}px solid ${hit ? SEARCH_COLOR : 'rgba(255,255,255,0.9)'}` }}>
      {tile.crest && tile.camp
        ? <CampBadge camp={tile.camp} size={14} />
        : <span className="w-[14px] h-[14px] rounded-[3px]" style={{ background: tile.bg }} />}
    </span>
  )
}
