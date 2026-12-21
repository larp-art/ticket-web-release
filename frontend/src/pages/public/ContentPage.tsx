import { useQuery } from '@tanstack/react-query'
import { useParams, Navigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import PageView from '../../components/PageView'
import { useDocumentTitle } from '../../hooks/useDocumentTitle'
import { localize } from '../../utils/localize'

// slug: feste Seite statt Adressparameter (z. B. /datenschutz, siehe LegalRedirect)
export default function ContentPage({ slug: fixedSlug }: { slug?: string } = {}) {
  const { t, i18n } = useTranslation()
  const params = useParams<{ slug: string }>()
  const slug = fixedSlug ?? params.slug

  const { data: page, isLoading, isError } = useQuery({
    queryKey: ['page', slug],
    queryFn: () => apiClient.get(`/pages/${slug}`).then(r => r.data),
  })
  useDocumentTitle(page ? localize(i18n.language, page.title, page.titleEn) : null)

  if (isLoading) return <div className="p-12 text-[color:var(--muted)]">{t('public.loading')}</div>
  if (isError || !page) return <Navigate to="/" replace />

  return (
    <>
      <PageView page={page} />
      {page.isPublished === false && (
        // Entwurf (liefert der Server nur mit Bearbeiten-Recht aus): fest unten, damit die Bühne oben unverändert bleibt
        <div role="status"
          className="fixed bottom-4 left-1/2 -translate-x-1/2 z-50 w-[min(92vw,640px)] text-center bg-[#fff3cd] text-[#664d03] border border-[#ffda6a] rounded-[6px] py-[0.6rem] px-4 text-[length:0.9rem] font-semibold shadow-lg">
          {t('public.pageView.previewBanner')}
        </div>
      )}
    </>
  )
}
