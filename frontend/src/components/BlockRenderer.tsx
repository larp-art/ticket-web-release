import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import Lightbox from 'yet-another-react-lightbox'
import 'yet-another-react-lightbox/styles.css'
import { usePluginInstalled } from '../hooks/usePlugins'
import { parseBlocks, withEventsList, imageAspectRatio, imageGalleryOf, imagesOf, portraitHubLinks, resolveClickAction } from '../types/blocks'
import type { AddonWidgetBlock, Block, BlockWidth, ImageBlock, ImageItem, ImageShadow, ImageSize, PortraitBlock } from '../types/blocks'
import { apiClient } from '../api/client'
import { useGallery, GalleryUnlockForm } from './GalleryLock'
import SocialLinksBar from './SocialLinksBar'
import EventsList from './EventsList'
import ImageGalleryBlockContent from './ImageGallery'
import { AddonWidgetBlockContent } from './AddonWidget'
import CalendarSubscribe from './CalendarSubscribe'
import { isMailLink, mailtoHref } from '../utils/mailLink'
import { sanitizeHtml } from '../utils/sanitizeHtml'
import { useEmbedPrefix } from '../utils/embed'
import { euro } from '../utils/money'
import { useContentText } from '../i18n/content'
import { BLOCK_TEXTS, BLOCK_TEXT_LISTS } from '../utils/pageTexts'

function translateBlock<T extends object>(block: T, tc: (source: string) => string): T {
  const copy = { ...block } as Record<string, unknown>
  for (const key of BLOCK_TEXTS) {
    const value = copy[key]
    if (typeof value === 'string' && value.trim() !== '') copy[key] = tc(value)
  }
  for (const list of BLOCK_TEXT_LISTS) {
    const items = copy[list]
    if (Array.isArray(items)) copy[list] = items.map(item => (item && typeof item === 'object' ? translateBlock(item as object, tc) : item))
  }
  return copy as T
}

function widthClass(w: BlockWidth): string {
  switch (w) {
    case '1/2': return 'w-full md:w-[calc(50%-0.5rem)]'
    case '1/3': return 'w-full md:w-[calc(50%-0.5rem)] lg:w-[calc(33.333%-0.667rem)]'
    case '1/4': return 'w-full md:w-[calc(50%-0.5rem)] lg:w-[calc(25%-0.75rem)]'
    default:    return 'w-full'
  }
}

/** Blöcke einer Seite, wie sie angezeigt werden. eventsPage: siehe BlockRenderer. */
export function usePageBlocks(content: string | undefined, eventsPage = false): Block[] {
  const tc = useContentText()
  // Texte der Blöcke in der Sprache der Oberfläche (Einstellungen → Sprachen & Texte → Eigene Inhalte)
  // Eine Galerie ohne Bilder entfällt ganz (auch Überschrift und Rahmen)
  const parsed = parseBlocks(content ?? '')
    .filter(block => block.type !== 'image-gallery' || imageGalleryOf(block).images.length > 0)
    .map(block => translateBlock(block, tc))
  return eventsPage ? withEventsList(parsed) : parsed
}

/** eventsPage: Events-Seite (/events). Dort gibt es immer eine Veranstaltungsliste, mit großen Karten und dem Kalender-Abo. */
export default function BlockRenderer({ content, eventsPage = false }: { content?: string; eventsPage?: boolean }) {
  return <BlockList blocks={usePageBlocks(content, eventsPage)} eventsPage={eventsPage} />
}

/** Ein Block über die ganze Breite, ohne Rand und Hintergrund; eine Überschrift steht in der Inhaltsspalte darüber. */
export function FullWidthBlock({ block }: { block: AddonWidgetBlock }) {
  return (
    <div data-block-full-width>
      {block.heading && (
        <div className="max-w-[1100px] mx-auto px-8 pt-8">
          <h2 className="font-heading text-[1.3rem] mb-4 text-content">{block.heading}</h2>
        </div>
      )}
      <AddonWidgetBlockContent block={block} fullWidth />
    </div>
  )
}

export function BlockList({ blocks, eventsPage = false }: { blocks: Block[]; eventsPage?: boolean }) {
  const embedPrefix = useEmbedPrefix()
  if (blocks.length === 0) return null
  // Kalender-Abo über der ersten Liste, nicht im eingebetteten Modus (iframe auf fremder Seite)
  const calendarBlock = eventsPage && !embedPrefix ? blocks.find(b => b.type === 'events-list') : undefined

  return (
    <>
      <div className="flex flex-wrap gap-4 items-start">
        {blocks.map((block, index) => (
          <div key={block.id} className={`${widthClass(block.width)} flex-shrink-0 box-border ${
            eventsPage && block.type === 'events-list' && index > 0 ? 'mt-6' : ''}`} style={{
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
            {block === calendarBlock && <CalendarSubscribe />}
            <BlockContent block={block} eventsPage={eventsPage} />
          </div>
        ))}
      </div>
    </>
  )
}

function BlockContent({ block, eventsPage }: { block: Block; eventsPage: boolean }) {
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
      return <EventsList eventIds={block.eventIds} eventsPage={eventsPage} />

    case 'social-links':
      return <SocialLinksBar links={block.links} />

    case 'gallery':
      return <GalleryBlockContent slug={block.slug} />

    case 'image-gallery':
      return <ImageGalleryBlockContent block={block} />

    case 'shop':
      return <ShopTeaserBlockContent text={block.text} />

    case 'addon-widget':
      return <AddonWidgetBlockContent block={block} />
  }
}

// Verlinkung eines Bild-/Portrait-Blocks: vollständige http(s)-URL = extern in neuem Tab, E-Mail-Adresse = mailto:,
// alles andere wird als interner Pfad behandelt (dadurch auch keine javascript:-Links möglich).
function BlockLink({ link, children, className = '' }: { link: string; children: React.ReactNode; className?: string }) {
  if (/^https?:\/\//i.test(link)) {
    return (
      <a href={link} target="_blank" rel="noreferrer" className={`group block no-underline ${className}`}>
        {children}
      </a>
    )
  }
  if (isMailLink(link)) {
    return <a href={mailtoHref(link)} className={`group block no-underline ${className}`}>{children}</a>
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
  // Hub: Die Kachel ist aufgeteilt. Nur das Bild führt zum Weblink, Social Media steht als eigene Schaltflächen
  // unter dem Text, Name und Text verlinken nicht.
  const isImageLink = action === 'hub' && !!block.link
  const hubLinks = portraitHubLinks(block)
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
      <div className={`w-full h-full transition-transform duration-200 ${isLink || isLightbox || isImageLink ? 'group-hover:scale-105 group-focus-visible:scale-105' : ''}`}>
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
      ) : isImageLink && image ? (
        <BlockLink link={block.link!} className="rounded focus:outline-none focus-visible:ring-2 focus-visible:ring-red focus-visible:ring-offset-2">
          {image}
        </BlockLink>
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
      {hubLinks.length > 0 && <SocialLinksBar links={hubLinks} className="justify-center mt-4" />}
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

function GalleryBlockContent({ slug }: { slug: string }) {
  const { t } = useTranslation()
  const [index, setIndex] = useState(-1)
  // Galerie mit Passwort: Passwortabfrage an Stelle der Bilder (Freigabe gilt auch für die Galerieseite)
  const { data: gallery, isLoading, unlock } = useGallery(slug)

  if (!slug) return <p className="text-muted text-sm">{t('public.blockRenderer.noGallerySlug')}</p>
  if (isLoading) return <p className="text-muted text-sm">{t('public.loading')}</p>
  if (!gallery) return <p className="text-muted text-sm">{t('public.galleryDetail.notFound')}</p>
  if (gallery.locked) return <GalleryUnlockForm slug={slug} onUnlocked={unlock} compact />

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

// Der Shop ist eine eigene SPA des Addons (eigener Router, eigener Warenkorb), ab Version 2 unter /api/shop/app/ und mit
// kurzen Adressen unter /shop/. Welche Adresse gilt, sagt GET /api/shop/settings (publicBase). Deshalb bewusst normale
// <a>-Tags, keine React-Router-<Link>s: ein Link würde den Pfad clientseitig im Kern-Router auflösen (404 in der falschen
// App), statt die Seite des Shops zu laden.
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
  const { data: shopSettings } = useQuery({
    queryKey: ['shop-settings-teaser'],
    queryFn: () => apiClient.get<{ publicBase?: string }>('/shop/settings').then(r => r.data),
    enabled: shopInstalled,
    staleTime: 60_000,
  })
  if (!shopInstalled) return null

  const featured = products?.slice(0, 3) ?? []
  // Nur die beiden Adressen des Shops zulassen, nichts aus der Antwort ungeprüft als Link übernehmen
  const shopBase = shopSettings?.publicBase === '/shop' ? '/shop' : '/api/shop/app'

  return (
    <div className="bg-surface rounded-lg p-6 border border-border text-center shadow-[0_1px_4px_rgba(0,0,0,0.06)]">
      {text && <p className="text-content text-sm leading-[1.65] opacity-80 mb-4">{text}</p>}
      {featured.length > 0 && (
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-4 mb-4">
          {featured.map(product => (
            <a key={product.id} href={`${shopBase}/artikel/${encodeURIComponent(product.slug)}`} className="block no-underline group">
              <div className="aspect-square overflow-hidden rounded bg-surface2 mb-2">
                {product.imageUrl
                  ? <img src={product.imageUrl} alt={product.name} className="w-full h-full object-cover group-hover:opacity-90 transition-opacity" />
                  : <div className="w-full h-full flex items-center justify-center text-[2rem]">🛍️</div>}
              </div>
              <p className="text-content text-sm font-semibold">{product.name}</p>
              <p className="text-muted text-sm">{euro(product.price)}</p>
            </a>
          ))}
        </div>
      )}
      <a href={`${shopBase}/`} className="inline-block px-5 py-2 bg-red text-white rounded text-sm font-semibold no-underline">
        {t('public.blockRenderer.shopButton')}
      </a>
    </div>
  )
}
