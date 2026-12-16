import type { Dispatch, SetStateAction } from 'react'
import { useTranslation } from 'react-i18next'
import { useTheme } from '../../../context/ThemeContext'
import { useTickets } from './ticketsContext'
import { ticketApplications, type AddonSource, type TicketFilters } from './helpers'
import { APP_COLORS_DARK, APP_COLORS_LIGHT, COLS, STATUS_COLORS_DARK, STATUS_COLORS_LIGHT, sel, type SortField } from './constants'

type FilterProps = {
  filters: TicketFilters
  setFilters: Dispatch<SetStateAction<TicketFilters>>
}

const patcher = (setFilters: FilterProps['setFilters']) =>
  (patch: Partial<TicketFilters>) => setFilters(f => ({ ...f, ...patch }))

/** Suche und Auswahlfilter über der Liste */
export function TicketFilterBar({ filters, setFilters, assignedGroups, assignedRooms }: FilterProps & {
  assignedGroups: string[]
  assignedRooms: string[]
}) {
  const { t } = useTranslation()
  const { data, statuses } = useTickets()
  const update = patcher(setFilters)
  const campGroups = data.campGroups ?? []
  const usedCategoryIds = [...new Set(data.registrations.map(r => r.participantCategoryId))]
  return (
    <div className="flex flex-col gap-2 mb-5">
      <input
        value={filters.search}
        onChange={e => update({ search: e.target.value })}
        placeholder={t('admin.eventTickets.searchPlaceholder')}
        className={`${sel} w-full`}
      />
      <div className="flex gap-2 flex-wrap">
        <select value={filters.category} onChange={e => update({ category: e.target.value })} className={sel}>
          <option value="">{t('admin.eventTickets.allTicketTypes')}</option>
          {usedCategoryIds.map(id => (
            <option key={id} value={id}>{data.categories[id] ?? id}</option>
          ))}
        </select>
        <select value={filters.status} onChange={e => update({ status: e.target.value })} className={sel}>
          <option value="all">{t('admin.eventTickets.allStatuses')}</option>
          {statuses.map(s => <option key={s.value} value={s.value}>{s.label}</option>)}
        </select>
        {assignedGroups.length > 0 && (
          <select value={filters.group} onChange={e => update({ group: e.target.value })} className={sel}>
            <option value="">{t('admin.eventTickets.allGroups')}</option>
            {assignedGroups.map(g => <option key={g} value={g}>{g}</option>)}
          </select>
        )}
        {campGroups.length > 0 && (
          <select value={filters.camp} onChange={e => update({ camp: e.target.value })} className={sel} aria-label={t('admin.campGroups.title')}>
            <option value="">{t('admin.campGroups.all')}</option>
            {campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
            <option value="none">{t('admin.campGroups.without')}</option>
          </select>
        )}
        {assignedRooms.length > 0 && (
          <select value={filters.room} onChange={e => update({ room: e.target.value })} className={sel}>
            <option value="">{t('admin.eventTickets.allSlots')}</option>
            {assignedRooms.map(r => <option key={r} value={r}>{r}</option>)}
          </select>
        )}
        <select value={filters.app} onChange={e => update({ app: e.target.value })} className={sel}>
          <option value="all">{t('admin.eventTickets.allApplications')}</option>
          <option value="none">{t('admin.eventTickets.noApplication')}</option>
          <option value="Pending">{t('admin.characterApplication.status.Pending')}</option>
          <option value="AdmissionOpen">{t('admin.characterApplication.status.AdmissionOpen')}</option>
          <option value="Admitted">{t('admin.characterApplication.status.Admitted')}</option>
          <option value="Rejected">{t('admin.characterApplication.status.Rejected')}</option>
        </select>
        {Object.keys(data.additionalBookings ?? {}).length > 0 && (
          <select value={filters.addon}
            onChange={e => update(e.target.value ? { addon: e.target.value } : { addon: '', addonSource: 'all' })} className={sel}>
            <option value="">{t('admin.eventTickets.allAddons')}</option>
            {Object.entries(data.additionalBookings).map(([id, name]) => <option key={id} value={id}>{name}</option>)}
          </select>
        )}
        {filters.addon && (
          <select value={filters.addonSource} onChange={e => update({ addonSource: e.target.value as AddonSource })} className={sel}
            style={filters.addonSource === 'rebooked' ? { borderColor: 'var(--ac-warning-solid)', color: 'var(--ac-fg-warning)' } : undefined}>
            <option value="all">{t('admin.eventTickets.addonSourceAll')}</option>
            <option value="initial">{t('admin.eventTickets.addonSourceInitial')}</option>
            <option value="rebooked">{t('admin.eventTickets.addonSourceRebooked')}</option>
          </select>
        )}
      </div>
    </div>
  )
}

/** Zähler je Status und Schnellfilter (gelöscht, offene Bewerbungen, Charakter geändert, Blacklist) */
export function StatusBadges({ filters, setFilters }: FilterProps) {
  const { t } = useTranslation()
  const { isLight } = useTheme()
  const { data, statuses } = useTickets()
  const update = patcher(setFilters)
  const statusColors = isLight ? STATUS_COLORS_LIGHT : STATUS_COLORS_DARK
  const appColors = isLight ? APP_COLORS_LIGHT : APP_COLORS_DARK
  const active = data.registrations.filter(r => !r.isDeleted)
  const deletedCount = data.registrations.length - active.length
  const appCount = active.filter(r => r.status !== 'Cancelled' && r.status !== 'Transferred'
    && (ticketApplications(r).pending || (!r.application && !!r.applicationRequestedAt))).length
  const changedCount = active.filter(r => !!r.characterChangedAt).length
  const blCount = active.filter(r => !!data.blacklistHits?.[r.id]).length
  const appColor = appColors['Pending'] ?? 'var(--ac-fill-light)'
  return (
    <div className="flex gap-2 flex-wrap mb-5">
      {statuses.map(s => {
        const count = active.filter(r => r.status === s.value).length
        if (count === 0) return null
        const c = statusColors[s.value] ?? 'var(--ac-fill-light)'
        return (
          <button key={s.value} onClick={() => update({ status: filters.status === s.value ? 'all' : s.value })}
            className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border"
            style={{
              background: filters.status === s.value ? `color-mix(in srgb, ${c} 20%, transparent)` : `color-mix(in srgb, ${c} 9%, transparent)`,
              color: c, borderColor: `color-mix(in srgb, ${c} 33%, transparent)`,
            }}>
            {s.label}: {count}
          </button>
        )
      })}
      {deletedCount > 0 && (
        <button onClick={() => setFilters(f => ({ ...f, showDeleted: !f.showDeleted }))}
          className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border text-fg-danger border-ac-attention"
          style={{ background: filters.showDeleted ? 'color-mix(in srgb, var(--ac-danger-bg-strong) 53%, transparent)' : 'color-mix(in srgb, var(--ac-danger-bg-strong) 27%, transparent)' }}>
          {t('admin.eventTickets.deletedCount', { count: deletedCount })}
        </button>
      )}
      {appCount > 0 && (
        <button onClick={() => update({ app: filters.app === 'Pending' ? 'all' : 'Pending' })}
          className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border"
          style={{ background: `color-mix(in srgb, ${appColor} 13%, transparent)`, color: appColor, borderColor: `color-mix(in srgb, ${appColor} 33%, transparent)` }}>
          {t('admin.eventTickets.openApplicationsCount', { count: appCount })}
        </button>
      )}
      {(changedCount > 0 || filters.character) && (
        <button onClick={() => setFilters(f => ({ ...f, character: !f.character }))} data-testid="character-changed-filter"
          className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border border-ac-info-strong text-fg-info-soft"
          style={{ background: filters.character ? 'var(--ac-info-line)' : 'var(--ac-info-bg-strong)' }}>
          {t('admin.characterHistory.changedCount', { count: changedCount })}
        </button>
      )}
      {blCount > 0 && (
        <button onClick={() => setFilters(f => ({ ...f, blacklist: !f.blacklist }))}
          className="px-3 py-1 rounded-xl text-[0.78rem] font-bold cursor-pointer border text-[#ffb0b0] border-[#c03030]"
          style={{ background: filters.blacklist ? '#7a1010' : 'color-mix(in srgb, var(--ac-danger-deep) 27%, transparent)' }}>
          {t('admin.eventTickets.blacklistCount', { count: blCount })}
        </button>
      )}
    </div>
  )
}

/** Sortierung: am Handy als Auswahl, sonst als Spaltenköpfe */
export function ListHeader({ filters, setFilters }: FilterProps) {
  const { t } = useTranslation()
  const { isMobile } = useTickets()
  const toggleDir = () => setFilters(f => ({ ...f, sortDir: f.sortDir === 'asc' ? 'desc' : 'asc' }))
  const toggleSort = (field: SortField) => setFilters(f => f.sortBy === field
    ? { ...f, sortDir: f.sortDir === 'asc' ? 'desc' : 'asc' }
    : { ...f, sortBy: field, sortDir: 'asc' })

  const ColHdr = ({ label, field, right }: { label: string; field: SortField; right?: boolean }) => {
    const active = filters.sortBy === field
    return (
      <button onClick={() => toggleSort(field)}
        className={`bg-transparent border-0 p-0 cursor-pointer text-[0.72rem] uppercase tracking-wider whitespace-nowrap ${right ? 'text-right w-full block' : 'text-left'} ${active ? 'text-fg-soft' : 'text-fg-faint hover:text-fg-muted'}`}>
        {label}{active ? (filters.sortDir === 'asc' ? ' ↑' : ' ↓') : ''}
      </button>
    )
  }

  // Handy: Sortierung als Auswahl statt Spaltenköpfen
  if (isMobile) return (
    <div className="flex items-center gap-2 mb-3">
      <select value={filters.sortBy} onChange={e => setFilters(f => ({ ...f, sortBy: e.target.value as SortField }))} className={`${sel} flex-1`}
        aria-label={t('admin.eventTickets.sortBy')}>
        <option value="date">{t('admin.eventTickets.colDate')}</option>
        <option value="name">{t('admin.eventTickets.colName')}</option>
        <option value="category">{t('admin.eventTickets.colTicketType')}</option>
        <option value="group">{t('admin.eventTickets.colGroup')}</option>
        <option value="status">{t('admin.eventTickets.colStatus')}</option>
      </select>
      <button onClick={toggleDir} className={sel}
        aria-label={filters.sortDir === 'asc' ? t('admin.eventTickets.sortAsc') : t('admin.eventTickets.sortDesc')}>
        {filters.sortDir === 'asc' ? '↑' : '↓'}
      </button>
    </div>
  )

  return (
    <div className="grid gap-2 px-4 py-1.5 mb-1" style={{ gridTemplateColumns: COLS }}>
      <ColHdr label={t('admin.eventTickets.colName')} field="name" />
      <ColHdr label={t('admin.eventTickets.colTicketType')} field="category" />
      <ColHdr label={t('admin.eventTickets.colGroup')} field="group" />
      <ColHdr label={t('admin.eventTickets.colStatus')} field="status" />
      <div className="text-[0.72rem] uppercase tracking-wider text-fg-faint text-right">{t('admin.eventTickets.colTotal')}</div>
      <div className="text-[0.72rem] uppercase tracking-wider text-fg-faint text-right">{t('admin.eventTickets.colPaid')}</div>
      <ColHdr label={t('admin.eventTickets.colDate')} field="date" right />
    </div>
  )
}
