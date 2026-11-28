import { useQuery } from '@tanstack/react-query'
import { useParams, Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import PageView from '../../components/PageView'

// slug: feste Seite statt Adressparameter (z. B. /datenschutz, siehe LegalRedirect)
export default function ContentPage({ slug: fixedSlug }: { slug?: string } = {}) {
  const { t } = useTranslation()
  const params = useParams<{ slug: string }>()
  const slug = fixedSlug ?? params.slug

  const { data: page, isLoading, isError } = useQuery({
    queryKey: ['page', slug],
    queryFn: () => apiClient.get(`/pages/${slug}`).then(r => r.data),
  })

  if (isLoading) return <div style={{ padding: '3rem', color: 'var(--muted)' }}>{t('public.loading')}</div>
  if (isError || !page) return <Navigate to="/" replace />

  return <PageView page={page} />
}
