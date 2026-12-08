import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import BlockRenderer from '../../components/BlockRenderer'
import { localize, localizeBlocks } from '../../utils/localize'
import { useContentText } from '../../i18n/content'

interface CmsPage {
  title: string
  titleEn?: string | null
  layout: 0 | 1 | 2
  heroImageUrl?: string
  content?: string
  contentEn?: string | null
}

export default function EventsListPage() {
  const { t, i18n } = useTranslation()
  useContentText() // neu zeichnen, sobald Inhaltsübersetzungen eintreffen (localize fragt sie an)
  const { data: page, isLoading } = useQuery<CmsPage | null>({
    queryKey: ['page', 'events'],
    queryFn: async () => {
      try {
        return await apiClient.get<CmsPage>('/pages/events').then(r => r.data)
      } catch {
        return null
      }
    },
    retry: false,
  })

  if (isLoading) return <div className="p-8 text-muted">{t('public.loading')}</div>

  const hasStage = page?.layout === 0
  const pageTitle = page ? localize(i18n.language, page.title, page.titleEn) : undefined
  const pageContent = page ? localizeBlocks(i18n.language, page.content, page.contentEn) : undefined

  return (
    <div className="bg-bg min-h-[80vh]">
      {hasStage && (
        <div className="relative w-full h-[360px] overflow-hidden bg-nav-bg">
          {page!.heroImageUrl && (
            <img src={page!.heroImageUrl} alt="" className="w-full h-full object-cover block" />
          )}
          <div className="absolute inset-0 flex items-end px-12 py-10"
            style={{ background: 'linear-gradient(to bottom, rgba(13,13,13,0.15) 0%, rgba(13,13,13,0.82) 100%)' }}>
            <h1 className="font-heading text-white tracking-[0.03em]"
              style={{ fontSize: 'clamp(2rem, 5vw, 3.5rem)', textShadow: '0 2px 16px rgba(0,0,0,0.7)' }}>
              {pageTitle}
            </h1>
          </div>
        </div>
      )}

      <div className="max-w-[900px] mx-auto px-8 py-12">
        {page?.layout === 1 && (
          <h1 className="font-heading text-[2rem] pb-3 border-b-2 border-red mb-8 text-content">
            {pageTitle}
          </h1>
        )}

        {!page && (
          <>
            <h1 className="font-heading text-[2rem] mb-[0.4rem] text-content">{t('public.eventsList.title')}</h1>
            <p className="text-muted mb-10 text-[0.95rem]">{t('public.eventsList.subtitle')}</p>
          </>
        )}

        {/* Texte und Veranstaltungslisten in der Reihenfolge der Seite; ohne eigene Liste steht sie am Ende */}
        <BlockRenderer content={pageContent} eventsPage />
      </div>
    </div>
  )
}
