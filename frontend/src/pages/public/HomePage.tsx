import { useQuery } from '@tanstack/react-query'
import { Trans, useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import PageView from '../../components/PageView'

export default function HomePage() {
  const { t } = useTranslation()
  const { data: page, isLoading } = useQuery({
    queryKey: ['page', 'home'],
    queryFn: () => apiClient.get('/pages/home').then(r => r.data).catch(() => null),
  })

  if (isLoading) return <div className="p-12 text-muted">{t('public.loading')}</div>
  if (!page) return <Fallback />

  return <PageView page={page} />
}

function Fallback() {
  const { t } = useTranslation()
  return (
    <div className="max-w-[900px] mx-auto px-8 py-12 text-muted">
      <p>{t('public.home.welcome')}</p>
      <p className="mt-2 text-sm">
        <Trans i18nKey="public.home.setupHint" components={{ 1: <strong className="text-content" /> }} />
      </p>
    </div>
  )
}
