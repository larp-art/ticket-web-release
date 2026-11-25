import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { ReportCard, ReportForm, Stars, btnCls, formatDate, inputCls, type LocationReport, type Ratings } from './LocationReportParts'

interface Facets { locations: { id: string; name: string; count: number }[]; authors: { id: string; name: string; count: number }[]; years: number[] }
interface Group {
  key: string; label: string; count: number; ratings: Ratings; idealMin?: number | null; idealMax?: number | null; attendance?: number | null
  bookAgainYes: number; bookAgainNo: number; firstVisit: string; lastVisit: string
}
interface Summary { groupBy: string; total: number; ratings: Ratings; groups: Group[] }

const GROUPS = ['location', 'author', 'year', 'month'] as const

/** Übersicht aller Location-Berichte: filtern und aufschlüsseln nach Location, Autor und Datum. */
export default function LocationReportsPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [params, setParams] = useSearchParams()
  const filter = { locationId: params.get('locationId') ?? '', authorId: params.get('authorId') ?? '', from: params.get('from') ?? '', to: params.get('to') ?? '' }
  const groupBy = (GROUPS as readonly string[]).includes(params.get('groupBy') ?? '') ? params.get('groupBy')! : 'location'
  const [editing, setEditing] = useState<LocationReport | 'new' | null>(null)

  const setParam = (changes: Record<string, string>) => {
    const next = new URLSearchParams(params)
    for (const [k, v] of Object.entries(changes)) v ? next.set(k, v) : next.delete(k)
    setParams(next, { replace: true })
  }
  const query = new URLSearchParams(Object.entries(filter).filter(([, v]) => v)).toString()

  const { data: facets } = useQuery({ queryKey: ['location-report-facets'], queryFn: () => apiClient.get<Facets>('/location-reports/facets').then(r => r.data) })
  const { data: reports } = useQuery({ queryKey: ['location-reports', query], queryFn: () => apiClient.get<LocationReport[]>(`/location-reports?${query}`).then(r => r.data) })
  const { data: summary } = useQuery({
    queryKey: ['location-report-summary', query, groupBy],
    queryFn: () => apiClient.get<Summary>(`/location-reports/summary?groupBy=${groupBy}${query ? `&${query}` : ''}`).then(r => r.data),
  })
  const refresh = () => qc.invalidateQueries({ predicate: q => String(q.queryKey[0]).startsWith('location-report') })

  // Klick auf eine Gruppe: als Filter übernehmen
  function drill(g: Group) {
    if (groupBy === 'location') setParam({ locationId: g.key })
    else if (groupBy === 'author') setParam({ authorId: g.key })
    else if (groupBy === 'year') setParam({ from: `${g.key}-01-01`, to: `${g.key}-12-31`, groupBy: 'month' })
    else {
      const [y, m] = g.key.split('-').map(Number)
      setParam({ from: `${g.key}-01`, to: `${g.key}-${String(new Date(y, m, 0).getDate()).padStart(2, '0')}` })
    }
  }
  const filtered = Object.values(filter).some(Boolean)

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/locations" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.locationReports.backToLocations')}</Link>
      <div className="flex flex-wrap justify-between items-center gap-3 my-4">
        <h1 className="m-0">{t('admin.locationReports.title')}</h1>
        <button onClick={() => setEditing('new')} className={btnCls}>+ {t('admin.locationReports.new')}</button>
      </div>
      <p className="text-[color:var(--acf-888888,#888888)] text-sm mt-0 mb-6">{t('admin.locationReports.intro')}</p>

      <section className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-4 mb-6 border border-[color:var(--ac-333333,#333333)] grid gap-3 sm:grid-cols-[1.4fr_1.2fr_1fr_1fr] items-end">
        <label className="block">
          <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.locationReports.location')}</span>
          <select value={filter.locationId} onChange={e => setParam({ locationId: e.target.value })} className={inputCls}>
            <option value="">{t('admin.locationReports.allLocations')}</option>
            {facets?.locations.map(l => <option key={l.id} value={l.id}>{l.name}{l.count ? ` (${l.count})` : ''}</option>)}
          </select>
        </label>
        <label className="block">
          <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.locationReports.author')}</span>
          <select value={filter.authorId} onChange={e => setParam({ authorId: e.target.value })} className={inputCls}>
            <option value="">{t('admin.locationReports.allAuthors')}</option>
            {facets?.authors.map(a => <option key={a.id} value={a.id}>{a.name} ({a.count})</option>)}
          </select>
        </label>
        <label className="block">
          <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.locationReports.from')}</span>
          <input type="date" value={filter.from} onChange={e => setParam({ from: e.target.value })} className={inputCls} />
        </label>
        <label className="block">
          <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.locationReports.to')}</span>
          <input type="date" value={filter.to} onChange={e => setParam({ to: e.target.value })} className={inputCls} />
        </label>
        {(facets?.years.length ?? 0) > 0 && (
          <div className="sm:col-span-4 flex flex-wrap gap-2 items-center">
            <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.locationReports.year')}:</span>
            {facets!.years.map(y => (
              <button key={y} type="button" onClick={() => setParam({ from: `${y}-01-01`, to: `${y}-12-31` })}
                className="px-2 py-0.5 rounded text-xs cursor-pointer border"
                style={{ background: filter.from === `${y}-01-01` && filter.to === `${y}-12-31` ? 'var(--ac-2a2a4a,#2a2a4a)' : 'var(--ac-111111,#111111)', borderColor: 'var(--ac-444444,#444444)', color: 'var(--acf-dddddd,#dddddd)' }}>{y}</button>
            ))}
            {filtered && (
              <button type="button" onClick={() => setParam({ locationId: '', authorId: '', from: '', to: '' })}
                className="ml-auto bg-transparent border-0 text-[color:var(--acf-8888ff,#8888ff)] text-sm cursor-pointer">{t('admin.locationReports.resetFilter')}</button>
            )}
          </div>
        )}
      </section>

      <section className="mb-8">
        <div className="flex flex-wrap items-center gap-2 mb-3">
          <span className="text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)] mr-1">{t('admin.locationReports.groupBy')}</span>
          {GROUPS.map(g => (
            <button key={g} type="button" onClick={() => setParam({ groupBy: g === 'location' ? '' : g })} aria-pressed={groupBy === g}
              className="px-3 py-1 rounded text-sm cursor-pointer border"
              style={{ background: groupBy === g ? '#4466ff' : 'var(--ac-1a1a1a,#1a1a1a)', borderColor: groupBy === g ? '#4466ff' : 'var(--ac-444444,#444444)', color: groupBy === g ? '#fff' : 'var(--acf-ffffff,#ffffff)' }}>
              {t(`admin.locationReports.group.${g}`)}
            </button>
          ))}
          {summary && summary.total > 0 && (
            <span className="ml-auto text-sm text-[color:var(--acf-888888,#888888)] flex items-center gap-2">
              {t('admin.locationReports.reportCount', { count: summary.total })} · Ø <Stars value={summary.ratings.overall} />
            </span>
          )}
        </div>
        {summary && summary.groups.length > 0 ? (
          <div className="overflow-x-auto rounded-lg border border-[color:var(--ac-333333,#333333)]">
            <table className="w-full text-sm border-collapse min-w-[640px]">
              <thead>
                <tr className="bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-aaaaaa,#aaaaaa)] text-left">
                  <th className="px-3 py-2 font-semibold">{t(`admin.locationReports.group.${groupBy}`)}</th>
                  <th className="px-3 py-2 font-semibold text-right">{t('admin.locationReports.colCount')}</th>
                  <th className="px-3 py-2 font-semibold">{t('admin.locationReports.rating.overall')}</th>
                  <th className="px-3 py-2 font-semibold">{t('admin.locationReports.rating.communication')}</th>
                  <th className="px-3 py-2 font-semibold">{t('admin.locationReports.ideal')}</th>
                  <th className="px-3 py-2 font-semibold">{t('admin.locationReports.colAgain')}</th>
                  <th className="px-3 py-2 font-semibold">{t('admin.locationReports.colLast')}</th>
                </tr>
              </thead>
              <tbody>
                {summary.groups.map(g => (
                  <tr key={g.key} onClick={() => drill(g)} className="border-t border-[color:var(--ac-2a2a2a,#2a2a2a)] cursor-pointer hover:bg-[color:var(--ac-202030,#202030)]" title={t('admin.locationReports.drillHint')}>
                    <td className="px-3 py-2 text-[color:var(--acf-e8e8e8,#e8e8e8)]">{groupBy === 'month' ? formatDate(`${g.key}-01`).slice(3) : g.label}</td>
                    <td className="px-3 py-2 text-right">{g.count}</td>
                    <td className="px-3 py-2"><Stars value={g.ratings.overall} /></td>
                    <td className="px-3 py-2"><Stars value={g.ratings.communication} /></td>
                    <td className="px-3 py-2 text-[color:var(--acf-cccccc,#cccccc)]">{g.idealMin != null || g.idealMax != null ? `${g.idealMin ?? '?'}–${g.idealMax ?? '?'}` : '–'}</td>
                    <td className="px-3 py-2 text-[color:var(--acf-cccccc,#cccccc)]">{g.bookAgainYes + g.bookAgainNo > 0 ? `${g.bookAgainYes} / ${g.bookAgainYes + g.bookAgainNo}` : '–'}</td>
                    <td className="px-3 py-2 text-[color:var(--acf-cccccc,#cccccc)]">{formatDate(g.lastVisit)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : summary && <p className="text-[color:var(--acf-666666,#666666)] text-sm">{t('admin.locationReports.none')}</p>}
      </section>

      <section className="grid gap-3">
        {reports?.map(r => (
          <ReportCard key={r.id} report={r} showLocation onEdit={() => setEditing(r)}
            onDelete={() => apiClient.delete(`/location-reports/${r.id}`).then(refresh)} />
        ))}
      </section>

      {editing && (
        <ReportForm report={editing === 'new' ? undefined : editing} locationId={filter.locationId || undefined}
          locations={facets?.locations ?? []} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); refresh() }} />
      )}
    </div>
  )
}
