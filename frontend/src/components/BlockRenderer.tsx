import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import Lightbox from 'yet-another-react-lightbox'
import 'yet-another-react-lightbox/styles.css'
import { usePluginInstalled } from '../hooks/usePlugins'
import { parseBlocks, imageAspectRatio, imagesOf, resolveClickAction } from '../types/blocks'
import type { Block, BlockWidth, ImageBlock, ImageItem, ImageShadow, ImageSize, PortraitBlock } from '../types/blocks'
import { apiClient } from '../api/client'
import type { Event, GalleryDetail } from '../types'
import SocialLinksBar from './SocialLinksBar'
import { sanitizeHtml } from '../utils/sanitizeHtml'
import { localize } from '../utils/localize'
import { eventDate, eventEnded } from '../utils/eventDate'

function widthClass(w: BlockWidth): string {
  switch (w) {
    case '1/2': return 'w-full md:w-[calc(50%-0.5rem)]'
    case '1/3': return 'w-full md:w-[calc(50%-0.5rem)] lg:w-[calc(33.333%-0.667rem)]'
    case '1/4': return 'w-full md:w-[calc(50%-0.5rem)] lg:w-[calc(25%-0.75rem)]'
    default:    return 'w-full'
  }
}

export default function BlockRenderer({ content }: { content?: string }) {
  if (!content?.trim()) return null
  const blocks = parseBlocks(content)
  if (blocks.length === 0) return null

  return (
    <>
      <div className="flex flex-wrap gap-4 items-start">
        {blocks.map(block => (
          <div key={block.id} className={`${widthClass(block.width)} flex-shrink-0 box-border`} style={{
            border: block.border ? '1px solid var(--color-border)' : 'none',
            borderRadius: block.border ? 'var(--radius)' : 0,
            padding: block.border ? '1.25rem' : 0,
            background: block.border ? 'var(--color-surface)' : 'transparent',
          }}>
            {block.heading && (
              <h2 className="font-heading text-[1.3rem] mb-4 text-content">
                {block.heading}
              </h2>
            )}
            <BlockContent block={block} />
          </div>
        ))}
      </div>
    </>
  )
}

function BlockContent({ block }: { block: Block }) {
  switch (block.type) {
    case 'richtext':
      return <div className="page-content" dangerouslySetInnerHTML={{ __html: sanitizeHtml(block.content) }} />

    case 'image':
      return <ImageBlockContent block={block} />

    case 'centered-text':
      return (
        <div className="text-center">
          <div className="page-content" dangerouslySetInnerHTML={{ __html: sanitizeHtml(block.text) }} />
        </div>
      )

    case 'portrait':
      return <PortraitBlockContent block={block} />

    case 'events-list':
      return <EventsListBlockContent />

    case 'social-links':
      return <SocialLinksBar links={block.links} />

    case 'gallery':
      return <GalleryBlockContent slug={block.slug} />

    case 'shop':
      return <ShopTeaserBlockContent text={block.text} />
  }
}

// Verlinkung eines Bild-/Portrait-Blocks: vollständige http(s)-URL = extern in neuem Tab,
// alles andere wird als interner Pfad behandelt (dadurch auch keine javascript:-Links möglich).
function BlockLink({ link, children, className = '' }: { link: string; children: React.ReactNode; className?: string }) {
  if (/^https?:\/\//i.test(link)) {
    return (
      <a href={link} target="_blank" rel="noreferrer" className={`group block no-underline ${className}`}>
        {children}
      </a>
    )
  }
  return (
    <Link to={link.startsWith('/') ? link : `/${link}`} className={`group block no-underline ${className}`}>
      {children}
    </Link>
  )
}

// Einzelbild-Lightbox (Bild-/Portrait-Block) — ohne Vor/Zurück-Pfeile, da nur ein Bild.
function SingleImageLightbox({ src, alt, open, onClose }: { src: string; alt: string; open: boolean; onClose: () => void }) {
  return (
    <Lightbox open={open} close={onClose} slides={[{ src, alt }]}
      carousel={{ finite: true }}
      render={{ buttonPrev: () => null, buttonNext: () => null }} />
  )
}

// Breite der Bildfläche (ohne Text daneben) und Anteil der Bildspalte (mit Text daneben).
const IMAGE_SIZE_CLASS: Record<ImageSize, string> = {
  full: 'w-full', large: 'w-full sm:w-3/4', medium: 'w-full sm:w-1/2', small: 'w-2/3 sm:w-1/3',
}
const IMAGE_COLUMN_CLASS: Record<ImageSize, string> = {
  full: 'md:w-1/2', large: 'md:w-2/3', medium: 'md:w-1/2', small: 'md:w-1/3',
}
const IMAGE_ALIGN_CLASS = { left: 'mr-auto', center: 'mx-auto', right: 'ml-auto' } as const
// Mehrere Bilder: auf dem Handy 3 untereinander bzw. 4 als 2×2
const IMAGE_GRID_CLASS = ['', '', 'grid-cols-2', 'grid-cols-1 sm:grid-cols-3', 'grid-cols-2 sm:grid-cols-4']
const IMAGE_SHADOW: Record<ImageShadow, string | undefined> = {
  none: undefined, soft: '0 2px 10px rgba(0,0,0,0.18)', strong: '0 10px 28px rgba(0,0,0,0.38)',
}

function ImageBlockContent({ block }: { block: ImageBlock }) {
  const [lightboxIndex, setLightboxIndex] = useState(-1)
  const items = imagesOf(block).filter(item => item.url)
  if (items.length === 0) return null
  const lightboxItems = items.filter(item => item.clickAction === 'lightbox')
  const ratio = imageAspectRatio(block.imageFormat, block.customRatio)
  const size = block.size ?? 'full'
  const textPosition = block.text?.trim() ? (block.textPosition ?? 'none') : 'none'

  const row = (
    <div className={items.length > 1 ? `grid gap-3 ${IMAGE_GRID_CLASS[items.length]}` : undefined}>
      {items.map(item => (
        <ImageFigure key={item.id} item={item} ratio={ratio} frame={!!block.frame} shadow={block.shadow ?? 'none'}
          onLightbox={() => setLightboxIndex(lightboxItems.indexOf(item))} />
      ))}
    </div>
  )
  const lightbox = lightboxItems.length > 0 && (
    <Lightbox open={lightboxIndex >= 0} close={() => setLightboxIndex(-1)} index={Math.max(lightboxIndex, 0)}
      slides={lightboxItems.map(item => ({ src: item.url, alt: item.alt }))}
      carousel={{ finite: true }}
      render={lightboxItems.length === 1 ? { buttonPrev: () => null, buttonNext: () => null } : undefined} />
  )

  if (textPosition !== 'none') {
    return (
      <div className={`flex flex-col gap-4 md:gap-6 md:items-start ${textPosition === 'left' ? 'md:flex-row-reverse' : 'md:flex-row'}`}>
        <div className={`w-full ${IMAGE_COLUMN_CLASS[size]} md:flex-shrink-0`}>{row}</div>
        <div className="page-content min-w-0 flex-1" dangerouslySetInnerHTML={{ __html: sanitizeHtml(block.text!) }} />
        {lightbox}
      </div>
    )
  }
  return (
    <div className={`${IMAGE_SIZE_CLASS[size]} ${IMAGE_ALIGN_CLASS[block.align ?? 'center']}`}>
      {row}
      {lightbox}
    </div>
  )
}

// Ein Bild mit Bildunterschrift. Klickbare Bilder (Lightbox/Link) reagieren auf Maus und Tastatur: leichter Zoom,
// Abdunklung und ein Symbol (Lupe bzw. Pfeil), dazu ein Fokusrahmen.
function ImageFigure({ item, ratio, frame, shadow, onLightbox }: {
  item: ImageItem
  ratio: string | undefined
  frame: boolean
  shadow: ImageShadow
  onLightbox: () => void
}) {
  const { t } = useTranslation()
  const action = item.clickAction ?? 'static'
  const isLightbox = action === 'lightbox'
  const isLink = action === 'link' && !!item.link
  const clickable = isLightbox || isLink
  const zoom = item.zoom ?? 1

  const picture = (
    <div className={`relative overflow-hidden rounded ${frame ? 'border border-border bg-surface p-[6px]' : ''}`}
      style={{ boxShadow: IMAGE_SHADOW[shadow] }}>
      <div className="relative overflow-hidden rounded-[3px]" style={ratio ? { aspectRatio: ratio } : undefined}>
        <div className={`w-full h-full transition-transform duration-300 ease-out ${clickable ? 'group-hover:scale-[1.04] group-focus-visible:scale-[1.04]' : ''}`}>
          <img src={item.url} alt={item.alt}
            className={`w-full block ${ratio ? 'h-full object-cover' : 'object-cover'}`}
            style={ratio ? {
              objectPosition: `calc(50% + ${item.offsetX ?? 0}px) calc(50% + ${item.offsetY ?? 0}px)`,
              transform: zoom !== 1 ? `scale(${zoom})` : undefined,
            } : undefined} />
        </div>
        {clickable && (
          <span aria-hidden="true" data-hover-hint
            className="pointer-events-none absolute inset-0 flex items-center justify-center bg-black/0 transition-colors duration-200 group-hover:bg-black/25 group-focus-visible:bg-black/25">
            <span className="flex h-11 w-11 items-center justify-center rounded-full bg-black/60 text-white opacity-0 scale-90 transition duration-200 group-hover:opacity-100 group-hover:scale-100 group-focus-visible:opacity-100 group-focus-visible:scale-100">
              {isLightbox ? (
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round"><circle cx="11" cy="11" r="7" /><path d="M20 20l-3.5-3.5M11 8v6M8 11h6" /></svg>
              ) : (
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round"><path d="M7 17L17 7M9 7h8v8" /></svg>
              )}
            </span>
          </span>
        )}
      </div>
    </div>
  )
  const caption = item.caption && (
    <figcaption className="text-center text-[0.85rem] text-muted mt-2">{item.caption}</figcaption>
  )
  const focusCls = 'rounded focus:outline-none focus-visible:ring-2 focus-visible:ring-red focus-visible:ring-offset-2'

  if (isLightbox) {
    return (
      <figure className="m-0">
        <button type="button" onClick={onLightbox} aria-label={t('public.blockRenderer.enlargeImage')}
          className={`group block w-full p-0 border-0 bg-transparent cursor-zoom-in ${focusCls}`}>
          {picture}
        </button>
        {caption}
      </figure>
    )
  }
  if (isLink) {
    return (
      <figure className="m-0">
        <BlockLink link={item.link!} className={focusCls}>{picture}</BlockLink>
        {caption}
      </figure>
    )
  }
  return (
    <figure className="m-0">
      {picture}
      {caption}
    </figure>
  )
}

function PortraitBlockContent({ block }: { block: PortraitBlock }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const action = resolveClickAction(block)
  const isLink = action === 'link' && !!block.link
  const isLightbox = action === 'lightbox' && !!block.imageUrl
  const format = block.imageFormat ?? 'rectangle'
  const aspectRatio =
    format === 'square' ? '1/1' :
    format === 'custom' ? (block.customRatio || '3/4') :
    '3/4'
  const offsetX = block.imageOffsetX ?? 0
  const offsetY = block.imageOffsetY ?? 0
  const zoom = block.imageZoom ?? 1

  const image = block.imageUrl && (
    <div className="w-full overflow-hidden rounded" style={{ aspectRatio }}>
      <div className={`w-full h-full transition-transform duration-200 ${isLink || isLightbox ? 'group-hover:scale-105' : ''}`}>
        <img src={block.imageUrl} alt={block.title}
          className="w-full h-full object-cover block"
          style={{
            objectPosition: `calc(50% + ${offsetX}px) calc(50% + ${offsetY}px)`,
            transform: `scale(${zoom})`,
          }} />
      </div>
    </div>
  )

  const content = (
    <div className="text-center">
      {block.titlePosition === 'above' && block.title && (
        <h3 className="font-heading text-[1.05rem] mb-[0.6rem] text-content">
          {block.title}
        </h3>
      )}
      {/* Lightbox: nur das Bild ist klickbar (zeigt es unbeschnitten), Titel/Text bleiben normaler Inhalt. */}
      {isLightbox ? (
        <button type="button" onClick={() => setOpen(true)}
          aria-label={t('public.blockRenderer.enlargeImage')}
          className="group block w-full p-0 border-0 bg-transparent cursor-zoom-in focus:outline-none">
          {image}
        </button>
      ) : image}
      {block.titlePosition === 'below' && block.title && (
        <h3 className={`font-heading text-[1.05rem] mt-3 mb-[0.3rem] text-content ${isLink ? 'group-hover:text-red' : ''}`}>
          {block.title}
        </h3>
      )}
      {block.text && (
        <div className="page-content text-sm text-muted leading-relaxed mt-[0.35rem]"
          dangerouslySetInnerHTML={{ __html: sanitizeHtml(block.text) }} />
      )}
    </div>
  )

  if (isLink) return <BlockLink link={block.link!}>{content}</BlockLink>
  if (isLightbox) {
    return (
      <>
        {content}
        <SingleImageLightbox src={block.imageUrl} alt={block.title} open={open} onClose={() => setOpen(false)} />
      </>
    )
  }
  return content
}

function useFormatDateRange() {
  const { i18n } = useTranslation()
  return (start: string, end: string, hasTime: boolean) => {
    const s = eventDate(start)
    const e = eventDate(end)
    const opts: Intl.DateTimeFormatOptions = hasTime ? { dateStyle: 'medium', timeStyle: 'short' } : { dateStyle: 'medium' }
    if (s.toDateString() === e.toDateString()) return s.toLocaleString(i18n.language, opts)
    return `${s.toLocaleString(i18n.language, opts)} – ${e.toLocaleString(i18n.language, opts)}`
  }
}

function GalleryBlockContent({ slug }: { slug: string }) {
  const { t } = useTranslation()
  const [index, setIndex] = useState(-1)
  const { data: gallery, isLoading } = useQuery({
    queryKey: ['gallery', slug],
    queryFn: () => apiClient.get<GalleryDetail>(`/galleries/${slug}`).then(r => r.data),
    enabled: !!slug,
  })

  if (!slug) return <p className="text-muted text-sm">{t('public.blockRenderer.noGallerySlug')}</p>
  if (isLoading) return <p className="text-muted text-sm">{t('public.loading')}</p>
  if (!gallery) return <p className="text-muted text-sm">{t('public.galleryDetail.notFound')}</p>

  const slides = gallery.images.map(img => ({ src: img.url, width: img.width ?? undefined, height: img.height ?? undefined }))

  return (
    <div>
      <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 gap-2">
        {gallery.images.map((img, i) => (
          <button key={img.id} onClick={() => setIndex(i)}
            className="aspect-square overflow-hidden rounded bg-surface2 focus:outline-none hover:opacity-90 transition-opacity">
            <img src={img.thumbUrl} alt={img.caption ?? ''} className="w-full h-full object-cover" loading="lazy" />
          </button>
        ))}
      </div>
      {gallery.images.length === 0 && <p className="text-muted text-sm">{t('public.blockRenderer.noImagesInGallery')}</p>}
      <Lightbox open={index >= 0} close={() => setIndex(-1)} index={index} slides={slides} />
    </div>
  )
}

// Minimale Produktform, wie sie GET /api/shop/products (öffentlich, im Shop-Addon) liefert —
// bewusst nur hier lokal definiert statt in ../types, da das eine bewusste, isolierte Ausnahme
// von "der Kern kennt keine Addon-Interna" ist (siehe Kommentar unten bei ShopTeaserBlockContent).
interface ShopProduct {
  id: string
  slug: string
  name: string
  price: number
  imageUrl: string | null
}

// /shop bzw. /shop/<slug> ist eine komplett separate SPA (eigener Docker-Container, eigenes
// React-Router, eigener Cart-State — siehe docs/addon-plugins.md) — deshalb bewusst normale
// <a>-Tags, keine React-Router-<Link>s: ein Link würde versuchen, den Pfad clientseitig im
// Kern-Router aufzulösen (keine passende Route dort, 404 in der falschen App), statt einen
// echten Browser-Request zu machen, den nginx an den Shop-Storefront-Container weiterleitet.
//
// Ruft direkt den öffentlichen Produkt-Endpunkt des Shop-Addons auf (GET /api/shop/products) —
// eine bewusste, punktuelle Ausnahme von "der Kern kennt keine Addon-Interna" (siehe
// docs/addon-plugins.md, PluginsController-Kommentar): der Nutzen einer echten Produktvorschau
// überwiegt hier die sonst strikte Trennung. Bleibt isoliert auf diese eine Komponente
// beschränkt, kein genereller Mechanismus.
function ShopTeaserBlockContent({ text }: { text?: string }) {
  const { t } = useTranslation()
  // Rendert nichts, falls das Shop-Addon (mittlerweile) nicht installiert ist — verhindert eine
  // tote Kachel für Besucher:innen, z.B. wenn der Block hinzugefügt wurde, während das Addon
  // noch aktiv war, und später entfernt wurde. Der Block-Editor selbst bietet "shop" ohnehin
  // nur zum NEUEN Hinzufügen an, wenn das Addon installiert ist (siehe BlockEditor.tsx).
  const shopInstalled = usePluginInstalled('Shop')
  const { data: products } = useQuery({
    queryKey: ['shop-products-teaser'],
    queryFn: () => apiClient.get<ShopProduct[]>('/shop/products').then(r => r.data),
    enabled: shopInstalled,
    staleTime: 60_000,
  })
  if (!shopInstalled) return null

  const featured = products?.slice(0, 3) ?? []

  return (
    <div className="bg-surface rounded-lg p-6 border border-border text-center" style={{ boxShadow: '0 1px 4px rgba(0,0,0,0.06)' }}>
      {text && <p className="text-content text-sm leading-[1.65] opacity-80 mb-4">{text}</p>}
      {featured.length > 0 && (
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-4 mb-4">
          {featured.map(product => (
            <a key={product.id} href={`/shop/${product.slug}`} className="block no-underline group">
              <div className="aspect-square overflow-hidden rounded bg-surface2 mb-2">
                {product.imageUrl
                  ? <img src={product.imageUrl} alt={product.name} className="w-full h-full object-cover group-hover:opacity-90 transition-opacity" />
                  : <div className="w-full h-full flex items-center justify-center text-[2rem]">🛍️</div>}
              </div>
              <p className="text-content text-sm font-semibold">{product.name}</p>
              <p className="text-muted text-sm">{product.price.toFixed(2)} €</p>
            </a>
          ))}
        </div>
      )}
      <a href="/shop" className="inline-block px-5 py-2 bg-red text-white rounded text-sm font-semibold no-underline">
        {t('public.blockRenderer.shopButton')}
      </a>
    </div>
  )
}

function EventsListBlockContent() {
  const { t, i18n } = useTranslation()
  const formatDateRange = useFormatDateRange()
  const { data: events, isLoading } = useQuery({
    queryKey: ['events'],
    queryFn: () => apiClient.get<Event[]>('/events').then(r => r.data),
    staleTime: 60_000,
  })

  if (isLoading) return <p className="text-muted">{t('public.loading')}</p>
  // Nur kommende und laufende Veranstaltungen (vergangene stehen in der Veranstaltungsliste unter "Vergangene")
  const upcoming = (events ?? []).filter(e => !eventEnded(e))
  if (!upcoming.length) return <p className="text-muted">{t('public.eventsList.noEvents')}</p>

  return (
    <div className="grid gap-5">
      {upcoming.map(event => {
        const eventTitle = localize(i18n.language, event.title, event.titleEn)
        const eventSubtitle = localize(i18n.language, event.subtitle, event.subtitleEn)
        const eventDescription = localize(i18n.language, event.description, event.descriptionEn)
        return (
        <Link key={event.id} to={`/events/${event.slug}`} className="block bg-surface rounded-lg p-6 border border-border no-underline"
          style={{ boxShadow: '0 1px 4px rgba(0,0,0,0.06)', transition: 'box-shadow 0.15s' }}>
          <div>
            <h2 className="text-[1.25rem] mb-[0.2rem] text-content font-heading">
              {eventTitle}
            </h2>
            {eventSubtitle && (
              <p className="text-muted text-[1.15rem] mb-2">{eventSubtitle}</p>
            )}
            <p className="text-muted text-[0.85rem] mb-3">
              {formatDateRange(event.startDate, event.endDate, event.hasTime)}
              {event.location && <span> · {event.location.name}</span>}
            </p>
            {eventDescription && (
              <p className="text-content text-sm leading-[1.65] opacity-80">{eventDescription}</p>
            )}
          </div>
          {event.participantCategories?.some(c => c.price != null) && (
            <div className="mt-3 pt-3 border-t border-border flex gap-6 flex-wrap">
              {event.participantCategories.filter(c => c.price != null).map(c => (
                <span key={c.id} className="text-[0.85rem] text-muted">
                  {c.name}: <strong className="text-content font-semibold">{c.price?.toFixed(2)} €</strong>
                </span>
              ))}
            </div>
          )}
        </Link>
        )
      })}
    </div>
  )
}
