import { useMemo, useState, type CSSProperties } from 'react'
import { useTranslation } from 'react-i18next'
import { CampBadge } from '../../../components/CampBadge'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { groupInitials, groupKey } from '../../../utils/groupColors'
import { useDistribution } from './DistributionContext'
import { buildTableOptions, buildTableRows, type TableFilters } from './derive'
import { MultiSelectFilter } from './MultiSelectFilter'
import { groupScheme, useTileContext } from './tiles'
import type { MultiFilterKey, Participant, TableField } from './types'

/** Sortierung und Filter der Tabelle; liegt in der Seite, damit sie beim Wechsel der Ansicht erhalten bleiben */
export function useTableFilters() {
  const [sortField, setSortField] = useState<TableField | null>(null)
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('asc')
  const [name, setName] = useState('')
  const [multi, setMulti] = useState<Record<MultiFilterKey, string[]>>({
    gruppe: [], lager: [], ticket: [], raum: [], platz: [],
  })
  const filters: TableFilters = { sortField, sortDir, name, multi }
  return { filters, setSortField, setSortDir, setName, setMulti }
}

export type TableFilterState = ReturnType<typeof useTableFilters>

// Lagergruppe einer Person: nach der Gruppe oder von Hand (Vorrang)
function CampSelect({ p, large = false }: { p: Participant; large?: boolean }) {
  const { t } = useTranslation()
  const { data, campMut } = useDistribution()
  return (
    <select value={p.campGroupManual ? p.campGroupId ?? '' : ''} disabled={campMut.isPending} data-camp-select={p.id}
      aria-label={t('admin.campGroups.of', { name: `${p.firstName} ${p.lastName}` })}
      onChange={e => campMut.mutate({ id: p.id, campGroupId: e.target.value || null })}
      className="bg-ac-sunken! border! border-ac-line-soft! rounded-[4px] text-fg-soft! min-w-0" style={{ padding: large ? '7px 8px' : '2px 6px', fontSize: large ? 16 : 12, maxWidth: large ? '100%' : 200 }}>
      <option value="">{t('admin.campGroups.byGroup', {
        name: p.assignedGroup ? data.campGroups.find(c => c.groups.some(g => groupKey(g) === groupKey(p.assignedGroup)))?.name ?? '—' : '—',
      })}</option>
      {data.campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
    </select>
  )
}

/** Tabellenansicht: alle Teilnehmenden mit Ort, sortier- und filterbar; auf dem Handy als Kartenliste */
export function TableView({ state }: { state: TableFilterState }) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const { overrides } = useTileContext()
  const { data, plots, assignmentByReg, markerByReg, plotMap, camps, roomMap, positionMap } = useDistribution()
  const { filters, setSortField, setSortDir, setName, setMulti } = state
  const { sortField: tableSortField, sortDir: tableSortDir, name: tableNameFilter, multi: tableMultiFilters } = filters

  const tableOptions = useMemo(() => buildTableOptions(data, plots), [data, plots])
  const tableRows = useMemo(
    () => buildTableRows(data, { assignmentByReg, markerByReg, plotMap, camps, roomMap, positionMap },
      { sortField: tableSortField, sortDir: tableSortDir, name: tableNameFilter, multi: tableMultiFilters }),
    [data, assignmentByReg, markerByReg, plotMap, camps, roomMap, positionMap, tableNameFilter, tableMultiFilters, tableSortField, tableSortDir])

  const toggleSort = (f: TableField) => {
    if (tableSortField === f) setSortDir(d => d === 'asc' ? 'desc' : 'asc')
    else { setSortField(f); setSortDir('asc') }
  }
  const thSort = (f: TableField, label: string) => (
    <th key={f} onClick={() => toggleSort(f)}
      className="text-left py-[6px] px-[12px] font-normal cursor-pointer select-none" style={{ color: tableSortField === f ? 'var(--ac-fg-info)' : 'var(--ac-fg-faint)' }}>
      {label}{tableSortField === f ? (tableSortDir === 'asc' ? ' ↑' : ' ↓') : ''}
    </th>
  )
  const setMF = (k: MultiFilterKey) => (v: string[]) =>
    setMulti(prev => ({ ...prev, [k]: v }))
  const nameInp: CSSProperties = {
    width: '100%', background: 'var(--ac-sunken)', border: '1px solid var(--ac-line-soft)', borderRadius: 4,
    padding: '2px 6px', color: 'var(--ac-fg-soft)', fontSize: 11, outline: 'none', boxSizing: 'border-box',
  }

  if (isMobile) {
    const filterLabel: CSSProperties = { fontSize: 11, color: 'var(--ac-fg-subtle)', marginBottom: 3, display: 'block' }
    const ctl: CSSProperties = { background: 'var(--ac-sunken)', border: '1px solid var(--ac-line-soft)', borderRadius: 4, padding: '8px 10px', color: 'var(--ac-fg-normal)', fontSize: 16, outline: 'none' }
    const filterCell = (k: MultiFilterKey, label: string, right: boolean) => (
      <div className="min-w-0">
        <span style={filterLabel}>{label}</span>
        <MultiSelectFilter options={tableOptions[k]} selected={tableMultiFilters[k]} onChange={setMF(k)} alignRight={right} large />
      </div>
    )
    return (
      <div className="p-[12px] flex flex-col gap-[10px]">
        <input style={{ ...ctl, width: '100%' }} value={tableNameFilter} placeholder={t('admin.playerDistribution.filterPlaceholder')}
          aria-label={t('admin.playerDistribution.colName')} onChange={e => setName(e.target.value)} />
        <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] gap-[8px]">
          {filterCell('gruppe', t('admin.playerDistribution.colGroup'), false)}
          {camps.size > 0 && filterCell('lager', t('admin.campGroups.one'), true)}
          {filterCell('ticket', t('admin.playerDistribution.colTicket'), camps.size === 0)}
          {filterCell('raum', t('admin.playerDistribution.colRoom'), camps.size > 0)}
          {filterCell('platz', t('admin.playerDistribution.colArea'), camps.size === 0)}
        </div>
        {/* Sortierung als Auswahl statt Spaltenköpfen */}
        <div className="flex gap-[8px]">
          <select value={tableSortField ?? ''} aria-label={t('admin.playerDistribution.sortBy')}
            onChange={e => { setSortField((e.target.value || null) as TableField | null); setSortDir('asc') }}
            style={{ ...ctl, flex: 1, minWidth: 0 }}>
            <option value="">{t('admin.playerDistribution.sortNone')}</option>
            <option value="name">{t('admin.playerDistribution.colName')}</option>
            <option value="gruppe">{t('admin.playerDistribution.colGroup')}</option>
            {camps.size > 0 && <option value="lager">{t('admin.campGroups.one')}</option>}
            <option value="ticket">{t('admin.playerDistribution.colTicket')}</option>
            <option value="raum">{t('admin.playerDistribution.colRoom')}</option>
            <option value="platz">{t('admin.playerDistribution.colArea')}</option>
          </select>
          <button onClick={() => setSortDir(d => d === 'asc' ? 'desc' : 'asc')} disabled={!tableSortField}
            aria-label={tableSortDir === 'asc' ? t('admin.playerDistribution.sortAsc') : t('admin.playerDistribution.sortDesc')}
            style={{ ...ctl, width: 44, cursor: 'pointer', opacity: tableSortField ? 1 : 0.4 }}>
            {tableSortDir === 'asc' ? '↑' : '↓'}
          </button>
        </div>
        <div className="text-[11px] text-fg-faint">{t('admin.playerDistribution.tableCount', { count: tableRows.length })}</div>
        <div className="flex flex-col gap-[6px]">
          {tableRows.map(({ p, place, areal, onMap, camp }) => {
            const scheme = p.assignedGroup ? groupScheme(p.assignedGroup, overrides) : null
            return (
              <div key={p.id} className="bg-ac-surface border border-ac-overlay rounded-[8px] py-[8px] px-[10px] flex flex-col gap-[4px]">
                <div className="flex items-center gap-[8px]">
                  <span className="flex-1 min-w-0 text-fg-strong text-[14px] font-semibold wrap-anywhere">{p.firstName} {p.lastName}</span>
                  {p.assignedGroup && scheme && (
                    <span className="inline-flex items-center gap-[5px] min-w-0 max-w-[45%]">
                      <span className="w-[18px] h-[18px] shrink-0 rounded-[4px] inline-flex items-center justify-center text-[9px] font-bold" style={{ background: scheme.bg, color: scheme.text }}>
                        {groupInitials(p.assignedGroup)}
                      </span>
                      <span className="text-fg-soft text-[12px] overflow-hidden text-ellipsis whitespace-nowrap">{p.assignedGroup}</span>
                    </span>
                  )}
                </div>
                <div className="flex flex-wrap gap-x-[10px] gap-y-[2px] text-[12px]">
                  <span style={{ color: place ? 'var(--ac-fg-normal)' : 'var(--ac-fg-faint)', fontWeight: place ? 600 : 400 }}>{place ?? (onMap ? t('admin.playerDistribution.onMap') : t('admin.playerDistribution.unassigned'))}{areal ? <span className="text-fg-muted"> · {areal}</span> : null}</span>
                  <span className="text-fg-subtle">{p.participantCategoryName ?? '—'}</span>
                </div>
                {camps.size > 0 && (
                  <div className="flex items-center gap-[8px]">
                    {camp && <CampBadge camp={camp} size={26} />}
                    <CampSelect p={p} large />
                  </div>
                )}
              </div>
            )
          })}
        </div>
      </div>
    )
  }
  return (
    <div className="flex-1 overflow-y-auto p-[20px]">
      <table className="w-full border-collapse text-[13px]">
        <thead>
          <tr className="border-b border-b-ac-overlay">
            {thSort('name',   t('admin.playerDistribution.colName'))}
            {thSort('gruppe', t('admin.playerDistribution.colGroup'))}
            {camps.size > 0 && thSort('lager', t('admin.campGroups.one'))}
            {thSort('ticket', t('admin.playerDistribution.colTicket'))}
            {thSort('raum',   t('admin.playerDistribution.colRoom'))}
            {thSort('platz',  t('admin.playerDistribution.colArea'))}
          </tr>
          <tr>
            <th className="py-[4px] px-[8px]">
              <input style={nameInp} value={tableNameFilter} placeholder={t('admin.playerDistribution.filterPlaceholder')}
                onChange={e => setName(e.target.value)} />
            </th>
            <th className="py-[4px] px-[8px]">
              <MultiSelectFilter options={tableOptions.gruppe} selected={tableMultiFilters.gruppe} onChange={setMF('gruppe')} />
            </th>
            {camps.size > 0 && (
              <th className="py-[4px] px-[8px]">
                <MultiSelectFilter options={tableOptions.lager} selected={tableMultiFilters.lager} onChange={setMF('lager')} />
              </th>
            )}
            <th className="py-[4px] px-[8px]">
              <MultiSelectFilter options={tableOptions.ticket} selected={tableMultiFilters.ticket} onChange={setMF('ticket')} />
            </th>
            <th className="py-[4px] px-[8px]">
              <MultiSelectFilter options={tableOptions.raum} selected={tableMultiFilters.raum} onChange={setMF('raum')} />
            </th>
            <th className="py-[4px] px-[8px]">
              <MultiSelectFilter options={tableOptions.platz} selected={tableMultiFilters.platz} onChange={setMF('platz')} />
            </th>
          </tr>
        </thead>
        <tbody>
          {tableRows.map(({ p, place, areal, onMap, camp }) => {
            const scheme = p.assignedGroup ? groupScheme(p.assignedGroup, overrides) : null
            return (
              <tr key={p.id} className="border-b border-b-ac-raised">
                <td className="py-[7px] px-[12px] text-fg-normal">{p.firstName} {p.lastName}</td>
                <td className="py-[7px] px-[12px]">
                  {p.assignedGroup && scheme
                    ? <span className="inline-flex items-center gap-[6px]">
                        <span className="w-[18px] h-[18px] rounded-[4px] inline-flex items-center justify-center text-[9px] font-bold" style={{ background: scheme.bg, color: scheme.text }}>
                          {groupInitials(p.assignedGroup)}
                        </span>
                        <span className="text-fg-soft">{p.assignedGroup}</span>
                      </span>
                    : <span className="text-fg-dim">—</span>}
                </td>
                {camps.size > 0 && (
                  <td className="py-[7px] px-[12px]">
                    <span className="inline-flex items-center gap-[6px]">
                      {camp ? <CampBadge camp={camp} size={20} /> : <span className="w-[20px]" />}
                      <CampSelect p={p} />
                    </span>
                  </td>
                )}
                <td className="py-[7px] px-[12px] text-fg-subtle">{p.participantCategoryName ?? '—'}</td>
                <td className="py-[7px] px-[12px]" style={{ color: place || onMap ? 'var(--ac-fg-normal)' : 'var(--at-muted)' }}>{place ?? (onMap ? t('admin.playerDistribution.onMap') : '—')}</td>
                <td className="py-[7px] px-[12px]" style={{ color: areal ? 'var(--ac-fg-soft)' : 'var(--at-muted)' }}>{areal ?? '—'}</td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
