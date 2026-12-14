import { useQuery } from '@tanstack/react-query'
import { Navigate, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

// Dauerhafte Adresse /e/<Id>: die Kennung des Events, wie Partner-Kalender sie bekommen. Leitet auf die Eventseite um; der Slug
// lässt sich im Editor ändern, die Id nicht.
export default function EventIdRedirect() {
  const { t } = useTranslation()
  const { id } = useParams<{ id: string }>()
  const { data, isLoading } = useQuery({
    queryKey: ['event-by-id', id],
    queryFn: () => apiClient.get<{ slug: string }>(`/events/by-id/${encodeURIComponent(id ?? '')}`).then(r => r.data),
    retry: false,
  })

  if (isLoading) return <div className="p-8 text-muted">{t('public.loading')}</div>
  if (!data?.slug) return <div className="p-8 text-muted">{t('public.event.notFound')}</div>
  return <Navigate to={`/events/${data.slug}`} replace />
}
