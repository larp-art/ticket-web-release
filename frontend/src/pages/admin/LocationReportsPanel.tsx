import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { RATING_KEYS, ReportCard, ReportForm, Stars, btnCls, type LocationReport, type Ratings } from './LocationReportParts'

/** Bereich „Berichte der Orga“ bei einer Location: Durchschnitt, Berichte, neuer Bericht. */
export default function LocationReportsPanel({ locationId, locations }: { locationId: string; locations: { id: string; name: string }[] }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [editing, setEditing] = useState<LocationReport | 'new' | null>(null)
  const { data: reports } = useQuery({
    queryKey: ['location-reports', `locationId=${locationId}`],
    queryFn: () => apiClient.get<LocationReport[]>(`/location-reports?locationId=${locationId}`).then(r => r.data),
  })
  const { data: summary } = useQuery({
    queryKey: ['location-report-summary', `locationId=${locationId}`, 'location'],
    queryFn: () => apiClient.get<{ total: number; ratings: Ratings }>(`/location-reports/summary?locationId=${locationId}`).then(r => r.data),
  })
  const refresh = () => qc.invalidateQueries({ predicate: q => String(q.queryKey[0]).startsWith('location-report') })

  return (
    <section className="mb-8">
      <div className="flex flex-wrap items-center justify-between gap-3 mb-3">
        <h3 className="m-0 text-fg-soft">{t('admin.locationReports.panelTitle')}</h3>
        <div className="flex gap-3 items-center">
          {(reports?.length ?? 0) > 0 && (
            <Link to={`/admin/location-reports?locationId=${locationId}`} className="text-fg-indigo text-sm">{t('admin.locationReports.panelAll')}</Link>
          )}
          <button type="button" onClick={() => setEditing('new')} className={`${btnCls} text-xs py-1.5`}>+ {t('admin.locationReports.new')}</button>
        </div>
      </div>
      {summary && summary.total > 0 && (
        <div className="bg-ac-raised border border-ac-line rounded-lg px-4 py-3 mb-3 grid gap-x-8 gap-y-1 sm:grid-cols-2">
          <p className="sm:col-span-2 text-xs text-fg-muted m-0 mb-1">{t('admin.locationReports.averageOf', { count: summary.total })}</p>
          {RATING_KEYS.map(k => (
            <div key={k} className="flex justify-between gap-3 text-sm">
              <span className="text-fg-normal">{t(`admin.locationReports.rating.${k}`)}</span>
              <Stars value={summary.ratings[k]} />
            </div>
          ))}
        </div>
      )}
      <div className="grid gap-2">
        {reports?.map(r => (
          <ReportCard key={r.id} report={r} onEdit={() => setEditing(r)} onDelete={() => apiClient.delete(`/location-reports/${r.id}`).then(refresh)} />
        ))}
        {reports?.length === 0 && <p className="text-fg-subtle text-sm m-0">{t('admin.locationReports.noneHere')}</p>}
      </div>
      {editing && (
        <ReportForm report={editing === 'new' ? undefined : editing} locationId={locationId} locations={locations}
          onClose={() => setEditing(null)} onSaved={() => { setEditing(null); refresh() }} />
      )}
    </section>
  )
}
