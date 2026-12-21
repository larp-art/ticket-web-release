import { useState } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import Lightbox from 'yet-another-react-lightbox'
import 'yet-another-react-lightbox/styles.css'
import { useGallery, GalleryUnlockForm } from '../../components/GalleryLock'
import { sanitizeHtml } from '../../utils/sanitizeHtml'
import { useContentText } from '../../i18n/content'
import { useDocumentTitle } from '../../hooks/useDocumentTitle'

export default function GalleryDetailPage() {
  const { t } = useTranslation()
  const tc = useContentText()
  const { slug } = useParams<{ slug: string }>()
  const [index, setIndex] = useState(-1)

  // Galerie mit Passwort: erst Titel, Beschreibung und Passwortabfrage, nach der Freigabe die Bilder
  const { data: gallery, isLoading, unlock } = useGallery(slug)
  useDocumentTitle(gallery ? tc(gallery.title) : null)

  if (isLoading) return <div className="p-8 text-muted">{t('public.loading')}</div>
  if (!gallery) return <div className="p-8 text-muted">{t('public.galleryDetail.notFound')}</div>

  const slides = gallery.images.map(img => ({
    src: img.url,
    width: img.width ?? undefined,
    height: img.height ?? undefined,
    alt: img.caption ?? undefined,
  }))

  return (
    <div className="max-w-[1100px] mx-auto px-6 py-12">
      <div className="mb-6">
        <Link to="/galerien" className="text-muted text-[0.9rem] hover:text-content">← {t('public.galleryDetail.backToGalleries')}</Link>
      </div>

      <h1 className="font-heading text-[length:min(7.8vw,2rem)] mb-[0.4rem] text-content [overflow-wrap:anywhere]">{tc(gallery.title)}</h1>
      {gallery.description && <div className="text-muted mb-8 text-[0.95rem] page-content" dangerouslySetInnerHTML={{ __html: sanitizeHtml(tc(gallery.description)) }} />}

      {gallery.locked && slug && <GalleryUnlockForm slug={slug} onUnlocked={unlock} />}

      <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 gap-2">
        {gallery.images.map((img, i) => (
          <button key={img.id} onClick={() => setIndex(i)}
            className="aspect-square overflow-hidden rounded bg-nav-bg focus:outline-none hover:opacity-90 transition-opacity">
            <img src={img.thumbUrl} alt={img.caption ?? ''} className="w-full h-full object-cover" loading="lazy" />
          </button>
        ))}
      </div>

      {gallery.images.length === 0 && !gallery.locked && (
        <p className="text-muted">{t('public.galleryDetail.empty')}</p>
      )}

      <Lightbox
        open={index >= 0}
        close={() => setIndex(-1)}
        index={index}
        slides={slides}
      />
    </div>
  )
}
