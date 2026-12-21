import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { GalleryListItem } from '../../types'
import { sanitizeHtml } from '../../utils/sanitizeHtml'
import { useContentText } from '../../i18n/content'
import { GalleryLockedCover } from '../../components/GalleryLock'

export default function GalleriesPage() {
  const { t } = useTranslation()
  const tc = useContentText()
  const { data: galleries, isLoading } = useQuery({
    queryKey: ['galleries'],
    queryFn: () => apiClient.get<GalleryListItem[]>('/galleries').then(r => r.data),
  })

  if (isLoading) return <div className="p-8 text-muted">{t('public.loading')}</div>

  return (
    <div className="max-w-[900px] mx-auto px-8 py-12">
      <h1 className="font-heading text-[length:min(7.8vw,2rem)] mb-[0.4rem] text-content">{t('public.galleries.title')}</h1>
      <p className="text-muted mb-10 text-[0.95rem]">{t('public.galleries.subtitle')}</p>

      {(!galleries || galleries.length === 0) && (
        <p className="text-muted">{t('public.galleries.empty')}</p>
      )}

      <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-3 gap-5">
        {galleries?.map(g => (
          <Link key={g.id} to={`/galerien/${g.slug}`}
            className="block bg-surface rounded-lg border border-border no-underline overflow-hidden transition-all duration-150 hover:-translate-y-0.5 hover:shadow-lg">
            <div className="aspect-[4/3] bg-nav-bg overflow-hidden">
              {g.locked
                ? <GalleryLockedCover />
                : g.coverUrl
                ? <img src={g.coverUrl} alt={tc(g.title)} className="w-full h-full object-cover" />
                : <div className="w-full h-full flex items-center justify-center text-muted text-4xl">🖼</div>
              }
            </div>
            <div className="p-4">
              <h2 className="font-heading text-[1.05rem] text-content mb-1">{tc(g.title)}</h2>
              {g.description && <div className="text-muted text-[0.85rem] line-clamp-2 page-content" dangerouslySetInnerHTML={{ __html: sanitizeHtml(tc(g.description)) }} />}
              <p className="text-muted text-[0.8rem] mt-2">{t('public.galleries.photoCount', { count: g.imageCount })}</p>
            </div>
          </Link>
        ))}
      </div>
    </div>
  )
}
