import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { CampBadge } from '../../../components/CampBadge'
import { usePlanFormat } from '../../../components/sitePlan/PlanLayer'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { isPersonDrag, markColor, markShadow, matchesSearch } from './helpers'
import { ParticipantCard } from './ParticipantCard'
import { useTileContext } from './tiles'
import type { Participant, Plot } from './types'

export interface PlotBlockProps {
  plot: Plot
  participantMap: Map<string, Participant>
  /** Gruppenplaner (Anmeldungen); nur mit Addon für Detailpläne, sonst ohne Markierung */
  planners?: Set<string>
  onTogglePlanner?: (id: string, on: boolean) => void
  dragRegId: string | null
  selected: boolean
  searchTerm: string
  onSelect: (key: string) => void
  onDrop: (plot: Plot) => void
  onPersonDragStart: (id: string) => void
  onPersonDragEnd: () => void
  onRemove: (id: string) => void
  onClose?: () => void
}

/** Gezeichneter Platz mit den Personen darauf */
export function PlotBlock({ plot, participantMap, planners, onTogglePlanner, dragRegId, selected, searchTerm, onSelect, onDrop, onPersonDragStart, onPersonDragEnd, onRemove, onClose }: PlotBlockProps) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const format = usePlanFormat()
  const { camps } = useTileContext()
  const [dragOver, setDragOver] = useState(false)
  const { shape, people } = plot
  const camp = shape.campGroupId ? camps.get(shape.campGroupId) : undefined
  const over = !!shape.capacity && people.length > shape.capacity
  const full = !!shape.capacity && people.length >= shape.capacity
  const mark = markColor(selected, people.some(id => matchesSearch(participantMap.get(id), searchTerm)))

  return (
    <div
      data-plot={shape.name}
      onClick={e => { e.stopPropagation(); onSelect(plot.key) }}
      onDragOver={e => {
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation(); setDragOver(true)
      }}
      onDragLeave={() => setDragOver(false)}
      onDrop={e => {
        setDragOver(false)
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation()
        onDrop(plot)
      }}
      className="rounded-[10px] pt-[10px] pr-[12px] pb-[12px] pl-[14px] min-w-[190px] max-w-[330px] box-border cursor-pointer" style={{ background: dragOver && dragRegId ? 'var(--ac-info-bg)' : 'var(--ac-raised)', border: `1px solid ${mark ?? (over ? 'var(--ac-danger-solid)' : 'var(--ac-line-soft)')}`, boxShadow: mark ? markShadow(mark) : camp ? `inset 4px 0 0 ${camp.color}` : undefined, width: isMobile ? '100%' : undefined }}
    >
      <div className="flex items-center gap-[8px] mb-[8px] text-[12px]">
        {camp && <CampBadge camp={camp} size={20} />}
        <span className="flex-1 min-w-0 font-semibold text-fg-normal wrap-anywhere">
          {shape.name || plot.position.name}
          {plot.areaM2 !== null && <span className="font-normal text-fg-muted ml-[6px]">{format.area(plot.areaM2)}</span>}
        </span>
        <span className="shrink-0" style={{ color: over || full ? 'var(--ac-fg-danger-strong)' : 'var(--ac-fg-success)' }}>
          {people.length}{shape.capacity ? `/${shape.capacity}` : ''}
        </span>
        {onClose && (
          <button onClick={e => { e.stopPropagation(); onClose() }} title={t('admin.playerDistribution.close')} aria-label={t('admin.playerDistribution.close')}
            className="[background:none] border-0 text-fg-subtle text-[18px] leading-none cursor-pointer p-0">×</button>
        )}
      </div>
      <div className="flex flex-wrap gap-[6px]">
        {people.length === 0 && <span className="text-[12px] text-fg-muted">{t('admin.playerDistribution.plotEmpty')}</span>}
        {people.map(id => {
          const person = participantMap.get(id)
          return person && (
            <div key={id} className="relative" onClick={e => e.stopPropagation()} onDoubleClick={() => onRemove(id)}>
              <ParticipantCard participant={person} size={52} searchHit={matchesSearch(person, searchTerm)} dragging={dragRegId === id}
                onDragStart={e => { e.stopPropagation(); onPersonDragStart(id) }} onDragEnd={onPersonDragEnd} />
              <button type="button" onClick={() => onRemove(id)} title={t('admin.playerDistribution.removeFromPlot')} aria-label={t('admin.playerDistribution.removeFromPlot')}
                className="absolute top-[-6px] right-[-6px] p-0 bg-ac-line border border-ac-fill rounded-[50%] text-fg-strong leading-none cursor-pointer" style={{ width: isMobile ? 26 : 18, height: isMobile ? 26 : 18, fontSize: isMobile ? 14 : 11 }}>×</button>
              {planners && onTogglePlanner && (() => {
                const on = planners.has(id)
                // Höchstens zwei je Fläche: Weitere lassen sich erst markieren, wenn einer frei wird
                const blocked = !on && people.filter(p => planners.has(p)).length >= 2
                return (
                  <button type="button" data-group-planner={on ? 'on' : 'off'} disabled={blocked} aria-pressed={on}
                    onClick={() => onTogglePlanner(id, !on)}
                    title={t(blocked ? 'admin.playerDistribution.groupPlannerLimit' : 'admin.playerDistribution.groupPlannerHint')}
                    className="block w-[52px] mt-[3px] py-[1px] px-0 rounded-[4px] text-[9.5px] leading-[1.4]" style={{ cursor: blocked ? 'not-allowed' : 'pointer', background: on ? '#4466ff' : 'transparent', color: on ? '#ffffff' : 'var(--ac-fg-muted)', border: `1px solid ${on ? '#4466ff' : 'var(--ac-line-strong)'}`, opacity: blocked ? 0.4 : 1 }}>
                    {on ? '★ ' : '☆ '}{t('admin.playerDistribution.groupPlannerShort')}
                  </button>
                )
              })()}
            </div>
          )
        })}
      </div>
    </div>
  )
}
