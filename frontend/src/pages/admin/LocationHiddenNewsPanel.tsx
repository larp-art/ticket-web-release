import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { formatDateTime } from '../../utils/format'

// Veranstaltungen dieser Location, in deren Spielerverteilung der Hinweis „Neuerungen von der Location“ ausgeblendet ist.
// Nur hier lässt er sich wieder einblenden (Server: LocationsController.HiddenNews/ShowNews). Ohne Einträge bleibt der
// Abschnitt weg.

interface HiddenNews { id: string; name: string; slug: string; hiddenAt: string }

export default function LocationHiddenNewsPanel({ locationId }: { locationId: string }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { data } = useQuery({
    queryKey: ['location-hidden-news', locationId],
    queryFn: () => apiClient.get<HiddenNews[]>(`/locations/${locationId}/hidden-news`).then(r => r.data),
  })
  const show = useMutation({
    mutationFn: (eventId: string) => apiClient.delete(`/locations/${locationId}/hidden-news/${eventId}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['location-hidden-news', locationId] })
      qc.invalidateQueries({ queryKey: ['location-diff'] })
    },
  })
  if (!data || data.length === 0) return null

  return (
    <section className="mb-8" data-testid="location-hidden-news">
      <h3 className="mb-1 text-fg-soft">{t('admin.locations.hiddenNews.title')}</h3>
      <p className="text-[0.8rem] text-fg-muted mt-0 mb-3">{t('admin.locations.hiddenNews.hint')}</p>
      <div className="grid gap-2">
        {data.map(ev => (
          <div key={ev.id}
            className="flex flex-wrap justify-between items-center gap-2 bg-ac-raised px-4 py-[0.6rem] rounded border border-ac-line">
            <span className="text-sm min-w-0">
              {ev.name}
              <span className="text-fg-muted text-xs"> · {t('admin.locations.hiddenNews.since', { date: formatDateTime(ev.hiddenAt) })}</span>
            </span>
            <button type="button" onClick={() => show.mutate(ev.id)} disabled={show.isPending}
              className="px-3 py-1 bg-ac-overlay border border-ac-line-strong rounded text-fg-normal text-sm cursor-pointer disabled:opacity-50 max-md:min-h-9">
              {t('admin.locations.hiddenNews.show')}
            </button>
          </div>
        ))}
      </div>
      {show.isError && <p className="text-fg-danger text-sm mt-2 mb-0">{t('admin.locations.hiddenNews.failed')}</p>}
    </section>
  )
}
