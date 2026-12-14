import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { CampBadge } from '../../../components/CampBadge'
import { groupInitials } from '../../../utils/groupColors'
import { SELECTED_COLOR, matchesSearch } from './helpers'
import { ParticipantCard } from './ParticipantCard'
import { groupScheme, useTileContext } from './tiles'
import type { ParticipantSection } from './types'

export interface ParticipantListProps {
  sections: ParticipantSection[]
  /** Wer schon ein Bett oder einen Platz auf dem Lageplan hat */
  placedIds: Set<string>
  dragRegId: string | null
  layoutEdit: boolean
  onDragStart: (id: string) => void
  onDragEnd: () => void
  onUnassignDrop: () => void
  totalCount: number
  searchTerm?: string
  /** Markiertes Zimmer: ein Klick auf eine Person fügt sie dort ins nächste freie Bett ein */
  targetRoom?: { name: string }
  /** Hinweis zum markierten Ziel, sonst der für Zimmer */
  targetHint?: string
  onParticipantClick?: (id: string) => void
  /** Handy: volle Breite statt Seitenspalte, scrollt mit der Seite */
  fullWidth?: boolean
  /** Hinweis über der Liste, solange kein Zimmer markiert ist (Handy) */
  hint?: string | null
}

/** Teilnehmende nach Lagergruppe und Gruppe; Ablegen hier nimmt eine Person aus Bett oder Plan */
export function ParticipantListPanel({ sections, placedIds, dragRegId, layoutEdit, onDragStart, onDragEnd, onUnassignDrop, totalCount, searchTerm = '', targetRoom, targetHint, onParticipantClick, fullWidth, hint }: ParticipantListProps) {
  const { t } = useTranslation()
  const [dragOver, setDragOver] = useState(false)
  const { mode, overrides } = useTileContext()

  return (
    <div
      onDragOver={(e) => { if (!layoutEdit) { e.preventDefault(); setDragOver(true) } }}
      onDragLeave={() => setDragOver(false)}
      onDrop={() => { setDragOver(false); onUnassignDrop() }}
      className="shrink-0 [transition:border-color_0.1s,background_0.1s]" style={{ width: fullWidth ? '100%' : 220, borderRight: fullWidth ? undefined : `1px solid ${dragOver ? 'var(--ac-accent)' : 'var(--ac-overlay)'}`, background: dragOver ? 'var(--ac-info-bg)' : 'var(--ac-sunken)', overflowY: fullWidth ? undefined : 'auto', padding: fullWidth ? '12px' : '12px 8px' }}
    >
      <p className="text-[11px] text-fg-dim mt-0 mx-0 mb-[10px] uppercase tracking-[0.08em]">
        {t('admin.playerDistribution.participantsCount', { count: totalCount })}
      </p>
      {hint && !targetRoom && (
        <div className="text-[12px] leading-[1.4] text-fg-soft bg-ac-raised border border-ac-line-soft rounded-[6px] py-[8px] px-[10px] mt-0 mx-0 mb-[10px]">
          {hint}
        </div>
      )}
      {targetRoom && (
        <div data-testid="click-assign-hint" className="text-[11px] leading-[1.4] text-fg-info bg-ac-info-bg rounded-[6px] py-[6px] px-[8px] mt-0 mx-0 mb-[10px]" style={{ border: `1px solid ${SELECTED_COLOR}` }}>
          {targetHint ?? t('admin.playerDistribution.clickToAssign', { room: targetRoom.name })}
        </div>
      )}
      {sections.map(section => (
      <section key={section.camp === undefined ? '__all__' : section.camp?.id ?? '__none__'} style={{ marginBottom: section.camp === undefined ? 0 : 18 }}>
      {section.camp !== undefined && (
        <div data-camp-section={section.camp?.name ?? ''} className="flex items-center gap-[8px] mb-[8px] pb-[5px]" style={{ borderBottom: `2px solid ${section.camp?.color ?? 'var(--ac-line-strong)'}` }}>
          {section.camp && <CampBadge camp={section.camp} size={24} />}
          <span className="text-[13px] font-semibold text-fg-normal overflow-hidden text-ellipsis whitespace-nowrap">
            {section.camp?.name ?? t('admin.campGroups.without')}
          </span>
          <span className="text-[11px] text-fg-muted ml-auto shrink-0">{section.count}</span>
        </div>
      )}
      {section.groups.map(([group, members]) => (
        <div key={group || '__none__'} className="mb-[14px]">
          <div className="flex items-center gap-[6px] mb-[6px]">
            {/* Farbe je Gruppe nur in dieser Darstellung, sonst stünden zwei Farbsysteme nebeneinander */}
            {mode === 'group' && (
              <div className="w-[20px] h-[20px] rounded-[4px] shrink-0 flex items-center justify-center text-[9px] font-bold" style={{ background: groupScheme(group, overrides).bg, color: groupScheme(group, overrides).text }}>
                {groupInitials(group)}
              </div>
            )}
            <span className="text-[11px] text-fg-muted overflow-hidden text-ellipsis whitespace-nowrap">{group || t('admin.playerDistribution.noGroup')}</span>
            <span className="text-[10px] text-at-muted ml-auto shrink-0">{members.length}</span>
          </div>
          <div className="flex flex-wrap gap-[6px] pl-[4px]">
            {members.map(p => (
              <ParticipantCard
                key={p.id}
                participant={p}
                size={60}
                assigned={placedIds.has(p.id)}
                searchHit={matchesSearch(p, searchTerm)}
                dragging={dragRegId === p.id}
                draggable={!layoutEdit}
                onDragStart={() => onDragStart(p.id)}
                onDragEnd={onDragEnd}
                onClick={targetRoom && onParticipantClick ? () => onParticipantClick(p.id) : undefined}
                clickTitle={targetRoom ? targetHint ?? t('admin.playerDistribution.clickToAssign', { room: targetRoom.name }) : undefined}
              />
            ))}
          </div>
        </div>
      ))}
      </section>
      ))}
      {totalCount === 0 && <p className="text-at-muted text-[13px]">{t('admin.playerDistribution.noActiveRegistrations')}</p>}
    </div>
  )
}
