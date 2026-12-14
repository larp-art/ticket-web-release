import type { CSSProperties } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { DetailToggle } from '../../../components/sitePlan/DetailOverlay'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { useDistribution } from './DistributionContext'
import { btnBase, toggleBtn } from './styles'
import { TILE_MODES, type TileMode } from './tiles'
import type { DistributionDialog } from './types'

/** Kopfzeile: Rückweg, Zahlen, Filter, Ansichten und die Verwaltungsfenster */
export function DistributionHeader({ tileMode, onTileMode, onToggleLayoutEdit, onDetailView, onOpen }: {
  tileMode: TileMode
  onTileMode: (mode: TileMode) => void
  onToggleLayoutEdit: () => void
  onDetailView: (on: boolean) => void
  onOpen: (dialog: DistributionDialog) => void
}) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const {
    slug, data, filter, categoryOptions, camps, view, setView, layoutEdit, canUndo, undo,
    detailAvailable, detailRevision, detailView,
  } = useDistribution()
  const { filterCategory, setFilterCategory, filterCamp, setFilterCamp, visibleCount } = filter

  const totalBeds = data.rooms.reduce((s, r) => s + r.bedCount, 0)
  const assignedCount = data.assignments.length
  const headerSelect = (active: boolean): CSSProperties => ({
    background: active ? 'var(--ac-success-bg)' : 'var(--ac-sunken)',
    border: `1px solid ${active ? 'var(--ac-success-strong)' : 'var(--ac-line-soft)'}`,
    borderRadius: 6, padding: isMobile ? '7px 8px' : '3px 8px', fontSize: isMobile ? 16 : 12, maxWidth: 220,
    color: active ? 'var(--ac-fg-success-soft)' : 'var(--ac-fg-faint)', cursor: 'pointer', outline: 'none',
  })

  return (
    <div className="py-[10px] px-[16px] bg-ac-sunken border-b border-b-ac-overlay flex items-center gap-[10px] shrink-0 flex-wrap">
      <Link to="/admin/distribution" className="py-[6px] px-[16px] bg-ac-overlay border border-ac-line-strong rounded-[7px] text-fg-strong no-underline text-[13px] font-medium">← {t('admin.playerDistribution.backToDistribution')}</Link>
      <div className="max-md:hidden w-[2px] h-[24px] bg-ac-fill-dim rounded-[1px] shrink-0" />
      <Link to={`/admin/tickets/${slug}`} className="py-[6px] px-[16px] bg-ac-overlay border border-ac-line-strong rounded-[7px] text-fg-strong no-underline text-[13px] font-medium">{t('admin.playerDistribution.ticketQuota')}</Link>
      <div className="max-md:hidden w-[2px] h-[24px] bg-ac-fill-dim rounded-[1px] shrink-0" />
      <span className="max-md:basis-full text-[15px] text-fg-strong font-semibold">{t('admin.playerDistribution.title')}</span>
      <span className="text-fg-dim text-[12px]">
        {data.rooms.length === 0
          ? t('admin.playerDistribution.participantsCount', { count: visibleCount })
          : visibleCount !== data.participants.length
          ? t('admin.playerDistribution.statsLabelFiltered', { assigned: assignedCount, totalBeds, visible: visibleCount, total: data.participants.length })
          : t('admin.playerDistribution.statsLabel', { assigned: assignedCount, totalBeds, visible: visibleCount })}
        {data.markers.length > 0 && ` · ${t('admin.playerDistribution.statsOnMap', { count: data.markers.length })}`}
      </span>
      {categoryOptions.length > 1 && (
        <select
          value={filterCategory}
          onChange={e => setFilterCategory(e.target.value)}
          style={headerSelect(!!filterCategory)}
        >
          <option value="">{t('admin.playerDistribution.allCategories')}</option>
          {categoryOptions.map(c => <option key={c} value={c}>{c}</option>)}
        </select>
      )}
      {camps.size > 0 && (
        <>
          <select value={filterCamp} onChange={e => setFilterCamp(e.target.value)} aria-label={t('admin.campGroups.title')} style={headerSelect(!!filterCamp)}>
            <option value="">{t('admin.campGroups.all')}</option>
            {data.campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
            <option value="none">{t('admin.campGroups.without')}</option>
          </select>
          <select value={tileMode} onChange={e => onTileMode(e.target.value as TileMode)} aria-label={t('admin.playerDistribution.tiles')} title={t('admin.playerDistribution.tiles')} style={headerSelect(false)}>
            {TILE_MODES.map(m => <option key={m} value={m}>{t(`admin.playerDistribution.tileMode.${m}`)}</option>)}
          </select>
        </>
      )}
      <div className="ml-auto flex gap-[6px] flex-wrap items-center">
        {view === 'map' && detailAvailable && detailRevision != null && <DetailToggle on={detailView} onChange={onDetailView} />}
        {view === 'map' && !isMobile && (
          <button
            onClick={onToggleLayoutEdit}
            style={{ ...btnBase, background: layoutEdit ? 'var(--ac-warning-bg)' : 'var(--ac-raised)', color: layoutEdit ? 'var(--ac-fg-warning)' : 'var(--ac-fg-subtle)', borderColor: layoutEdit ? 'var(--ac-warning-line)' : 'var(--ac-line)' }}>
            {layoutEdit ? t('admin.playerDistribution.layoutOn') : t('admin.playerDistribution.layoutOff')}
          </button>
        )}
        <button
          onClick={undo}
          disabled={!canUndo}
          style={{ ...btnBase, background: 'var(--ac-raised)', color: canUndo ? 'var(--ac-fg-soft)' : 'var(--ac-fg-dim)', borderColor: canUndo ? 'var(--ac-line)' : 'var(--ac-overlay)' }}
          title={t('admin.playerDistribution.undoTooltip')}>
          {t('admin.playerDistribution.undo')}
        </button>
        <button onClick={() => setView('graphic')} style={toggleBtn(view === 'graphic')}>{t('admin.playerDistribution.viewBlocks')}</button>
        <button onClick={() => setView('map')} style={toggleBtn(view === 'map')}>{t('admin.playerDistribution.viewMap')}</button>
        <button onClick={() => setView('table')} style={toggleBtn(view === 'table')}>{t('admin.playerDistribution.viewTable')}</button>
        <span className="max-md:hidden w-[1px] h-[20px] bg-ac-line-soft" />
        <button onClick={() => onOpen('groups')} style={btnBase}>{t('admin.playerDistribution.groups')}</button>
        <button onClick={() => onOpen('positions')} style={btnBase}>{t('admin.playerDistribution.areas')}</button>
        <button onClick={() => onOpen('rooms')} style={btnBase}>{t('admin.playerDistribution.rooms')}</button>
      </div>
    </div>
  )
}
