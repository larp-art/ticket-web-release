import { useEffect, useEffectEvent, useRef, useState, useSyncExternalStore } from 'react'
import { useTranslation } from 'react-i18next'
import Lightbox from 'yet-another-react-lightbox'
import 'yet-another-react-lightbox/styles.css'
import Captions from 'yet-another-react-lightbox/plugins/captions'
import 'yet-another-react-lightbox/plugins/captions.css'
import { imageAspectRatio, imageGalleryOf } from '../types/blocks'
import type { ImageGalleryBlock, ImageGalleryColumns, ImageGalleryFormat, ImageGalleryItem } from '../types/blocks'

// Block „Galerie“: Bilder aus der Mediathek als Kacheln oder Karussell (Einstellungen siehe types/blocks.ts).

// Kacheln: auf dem Handy zwei Spalten, mit der Breite des Bildschirms ansteigend bis zur gewählten Zahl
const TILE_GRID: Record<ImageGalleryColumns, string> = {
  2: 'grid-cols-2',
  3: 'grid-cols-2 sm:grid-cols-3',
  4: 'grid-cols-2 sm:grid-cols-3 lg:grid-cols-4',
  5: 'grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5',
  6: 'grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-6',
}
// Karussell: Fläche des Bilds als Breite : Höhe. 'original' zeigt das ganze Bild in einer festen 3:2-Fläche.
const STAGE: Record<ImageGalleryFormat, [number, number]> = {
  square: [1, 1], landscape: [4, 3], portrait: [3, 4], original: [3, 2],
}
// Mehr Bilder: Zähler statt Punkte
const MAX_DOTS = 20

const focusCls = 'focus:outline-none focus-visible:ring-2 focus-visible:ring-red focus-visible:ring-offset-2'
// Im Bildlauf des Karussells würde ein Rahmen außen abgeschnitten: Fokus innen zeigen
const insetFocusCls = 'focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-red'

export default function ImageGalleryBlockContent({ block }: { block: ImageGalleryBlock }) {
  const { t } = useTranslation()
  const [lightboxIndex, setLightboxIndex] = useState(-1)
  const gallery = imageGalleryOf(block)
  const { images } = gallery
  if (images.length === 0) return null
  const onOpen = gallery.lightbox ? setLightboxIndex : undefined

  return (
    <>
      {gallery.display === 'carousel' ? (
        <Carousel images={images} format={gallery.format} showCaptions={gallery.showCaptions}
          autoplaySeconds={gallery.autoplaySeconds} label={block.heading || t('public.blockRenderer.imageGallery.label')}
          halted={lightboxIndex >= 0} onOpen={onOpen} />
      ) : (
        <Tiles images={images} format={gallery.format} columns={gallery.columns} showCaptions={gallery.showCaptions} onOpen={onOpen} />
      )}
      {gallery.lightbox && (
        <Lightbox open={lightboxIndex >= 0} close={() => setLightboxIndex(-1)} index={Math.max(lightboxIndex, 0)}
          slides={images.map(image => ({ src: image.url, alt: image.alt, description: gallery.showCaptions ? image.caption || undefined : undefined }))}
          plugins={gallery.showCaptions ? [Captions] : undefined}
          carousel={{ finite: images.length === 1 }}
          render={images.length === 1 ? { buttonPrev: () => null, buttonNext: () => null } : undefined} />
      )}
    </>
  )
}

function useEnlargeLabel() {
  const { t } = useTranslation()
  return (image: ImageGalleryItem) => {
    const enlarge = t('public.blockRenderer.enlargeImage')
    return image.alt ? `${enlarge}: ${image.alt}` : enlarge
  }
}

function Tiles({ images, format, columns, showCaptions, onOpen }: {
  images: ImageGalleryItem[]
  format: ImageGalleryFormat
  columns: ImageGalleryColumns
  showCaptions: boolean
  onOpen?: (index: number) => void
}) {
  const enlargeLabel = useEnlargeLabel()
  const ratio = imageAspectRatio(format)

  return (
    <div className={`grid gap-2 sm:gap-3 ${TILE_GRID[columns]} ${ratio ? '' : 'items-start'}`}>
      {images.map((image, i) => {
        const picture = (
          <div className="overflow-hidden rounded bg-surface2" style={ratio ? { aspectRatio: ratio } : undefined}>
            <img src={image.url} alt={image.alt} loading="lazy"
              className={`block w-full ${ratio ? 'h-full object-cover' : 'h-auto'} ${
                onOpen ? 'transition-transform duration-300 ease-out group-hover:scale-[1.04] group-focus-visible:scale-[1.04]' : ''}`} />
          </div>
        )
        return (
          <figure key={i} className="m-0 min-w-0">
            {onOpen ? (
              <button type="button" onClick={() => onOpen(i)} aria-label={enlargeLabel(image)}
                className={`group block w-full p-0 border-0 bg-transparent cursor-zoom-in rounded ${focusCls}`}>
                {picture}
              </button>
            ) : picture}
            {showCaptions && image.caption && (
              <figcaption className="text-center text-[0.85rem] text-muted mt-2 wrap-anywhere">{image.caption}</figcaption>
            )}
          </figure>
        )
      })}
    </div>
  )
}

function useMediaQuery(query: string): boolean {
  return useSyncExternalStore(
    onChange => {
      const mq = window.matchMedia(query)
      mq.addEventListener('change', onChange)
      return () => mq.removeEventListener('change', onChange)
    },
    () => window.matchMedia(query).matches,
    () => false,
  )
}

const subscribeVisibility = (onChange: () => void) => {
  document.addEventListener('visibilitychange', onChange)
  return () => document.removeEventListener('visibilitychange', onChange)
}

// Ein Bild je Ansicht. Geblättert wird über den waagerechten Bildlauf mit Einrasten (wischbar, ohne Zusatzbibliothek);
// Pfeile, Punkte, Tasten und das automatische Weiterblättern verschieben nur diesen Bildlauf.
function Carousel({ images, format, showCaptions, autoplaySeconds, label, halted, onOpen }: {
  images: ImageGalleryItem[]
  format: ImageGalleryFormat
  showCaptions: boolean
  autoplaySeconds: number
  label: string
  /** Großansicht offen: nicht weiterblättern */
  halted: boolean
  onOpen?: (index: number) => void
}) {
  const { t } = useTranslation()
  const enlargeLabel = useEnlargeLabel()
  const scroller = useRef<HTMLDivElement>(null)
  // Ziel eines Sprungs per Knopf oder Taste: bis es erreicht ist, bestimmt nicht der Bildlauf das aktuelle Bild
  const pending = useRef<number | null>(null)
  const [index, setIndex] = useState(0)
  const [hover, setHover] = useState(false)
  const [focus, setFocus] = useState(false)
  const [stopped, setStopped] = useState(false)
  const reducedMotion = useMediaQuery('(prefers-reduced-motion: reduce)')
  const tabHidden = useSyncExternalStore(subscribeVisibility, () => document.hidden, () => false)

  const count = images.length
  const current = Math.min(index, count - 1)
  const [stageW, stageH] = STAGE[format]
  // Höchstens 70 % der Fensterhöhe: in breiten Blöcken wäre ein Bild im Hochformat sonst nicht am Stück zu sehen
  const stageWidth = { width: `min(100%, calc(70vh * ${stageW} / ${stageH}))` }
  const hasCaptions = showCaptions && images.some(image => image.caption)

  const positionOf = (el: HTMLDivElement) => Math.min(Math.max(Math.round(el.scrollLeft / (el.scrollWidth / count)), 0), count - 1)

  function goTo(target: number) {
    const el = scroller.current
    if (!el) return
    // Hinter dem letzten Bild geht es beim ersten weiter (und umgekehrt)
    const next = ((target % count) + count) % count
    // Nur zum Nachbarbild gleiten; weitere Sprünge (auch vom Ende zum Anfang) ohne Fahrt durch alle Bilder
    const smooth = !reducedMotion && Math.abs(next - current) === 1
    const left = (el.scrollWidth / count) * next
    pending.current = Math.abs(el.scrollLeft - left) > 1 ? next : null
    setIndex(next)
    el.scrollTo({ left, behavior: smooth ? 'smooth' : 'instant' })
  }

  function onScroll() {
    const el = scroller.current
    if (!el || el.scrollWidth === 0) return
    const position = positionOf(el)
    if (pending.current != null) {
      if (position === pending.current) pending.current = null
      return
    }
    setIndex(position)
  }

  // Wischen, Mausrad oder Ziehen am Bildlauf: ab jetzt gilt wieder dessen Stand
  const release = () => { pending.current = null }

  function onKeyDown(e: React.KeyboardEvent) {
    const target = e.key === 'ArrowLeft' ? current - 1 : e.key === 'ArrowRight' ? current + 1
      : e.key === 'Home' ? 0 : e.key === 'End' ? count - 1 : null
    if (target == null) return
    e.preventDefault()
    goTo(target)
  }

  // Automatisch weiter: nicht bei reduzierter Bewegung, angehalten per Knopf, unter der Maus, mit Tastaturfokus im
  // Karussell, bei verdecktem Tab und solange die Großansicht offen ist
  const autoplay = autoplaySeconds > 0 && count > 1 && !reducedMotion
  const running = autoplay && !stopped && !hover && !focus && !tabHidden && !halted
  const advance = useEffectEvent(() => goTo(current + 1))
  useEffect(() => {
    if (!running) return
    const timer = window.setInterval(advance, autoplaySeconds * 1000)
    return () => window.clearInterval(timer)
  }, [running, autoplaySeconds])

  const arrowCls = `absolute top-1/2 -translate-y-1/2 flex h-10 w-10 items-center justify-center rounded-full border-0 bg-black/55 text-white cursor-pointer transition-colors hover:bg-black/75 ${focusCls}`

  return (
    <section aria-roledescription="carousel" aria-label={label} onKeyDown={onKeyDown}
      onPointerEnter={e => { if (e.pointerType === 'mouse') setHover(true) }} onPointerLeave={() => setHover(false)}
      onFocus={e => setFocus(e.target.matches(':focus-visible'))}
      onBlur={e => { if (!e.currentTarget.contains(e.relatedTarget)) setFocus(false) }}>
      <div className="relative mx-auto" style={stageWidth}>
        <div ref={scroller} onScroll={onScroll} onTouchStart={release} onWheel={release} onPointerDown={release}
          tabIndex={onOpen ? undefined : 0} data-carousel-track
          className={`flex overflow-x-auto snap-x snap-mandatory overscroll-x-contain rounded [scrollbar-width:none] [&::-webkit-scrollbar]:hidden ${insetFocusCls}`}>
          {images.map((image, i) => {
            const picture = (
              <div className="w-full overflow-hidden rounded bg-surface2" style={{ aspectRatio: `${stageW}/${stageH}` }}>
                <img src={image.url} alt={image.alt} loading="lazy"
                  className={`block w-full h-full ${format === 'original' ? 'object-contain' : 'object-cover'}`} />
              </div>
            )
            return (
              <div key={i} role="group" aria-roledescription="slide" aria-hidden={i !== current}
                aria-label={t('public.blockRenderer.imageGallery.slide', { n: i + 1, total: count })}
                className="w-full shrink-0 snap-center">
                {onOpen ? (
                  <button type="button" onClick={() => onOpen(i)} tabIndex={i === current ? 0 : -1} aria-label={enlargeLabel(image)}
                    className={`block w-full p-0 border-0 bg-transparent rounded cursor-zoom-in ${insetFocusCls}`}>
                    {picture}
                  </button>
                ) : picture}
              </div>
            )
          })}
        </div>
        {count > 1 && (
          <>
            <button type="button" onClick={() => goTo(current - 1)} aria-label={t('public.blockRenderer.imageGallery.previous')}
              className={`${arrowCls} left-2`}>
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M15 5l-7 7 7 7" /></svg>
            </button>
            <button type="button" onClick={() => goTo(current + 1)} aria-label={t('public.blockRenderer.imageGallery.next')}
              className={`${arrowCls} right-2`}>
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M9 5l7 7-7 7" /></svg>
            </button>
          </>
        )}
      </div>

      {/* Für Vorleseprogramme: Stand nach dem Blättern von Hand, nicht beim automatischen Weiterblättern */}
      <span className="sr-only" aria-live={autoplay && !stopped ? 'off' : 'polite'}>
        {t('public.blockRenderer.imageGallery.slide', { n: current + 1, total: count })}
      </span>

      {hasCaptions && (
        <p className="text-center text-[0.85rem] text-muted mt-2 mb-0 min-h-[1.5em] wrap-anywhere">{images[current].caption}</p>
      )}

      {count > 1 && (
        <div className="flex flex-wrap items-center justify-center gap-[2px] mt-2">
          {autoplay && (
            <button type="button" onClick={() => setStopped(s => !s)}
              aria-label={t(stopped ? 'public.blockRenderer.imageGallery.play' : 'public.blockRenderer.imageGallery.pause')}
              title={t(stopped ? 'public.blockRenderer.imageGallery.play' : 'public.blockRenderer.imageGallery.pause')}
              className={`flex h-6 w-6 items-center justify-center rounded-full border-0 bg-transparent text-muted cursor-pointer mr-1 ${focusCls}`}>
              <svg width="12" height="12" viewBox="0 0 12 12" fill="currentColor" aria-hidden="true">
                {stopped ? <path d="M2.5 1l8 5-8 5z" /> : <path d="M2 1h3v10H2zM7 1h3v10H7z" />}
              </svg>
            </button>
          )}
          {count <= MAX_DOTS ? images.map((_, i) => (
            <button key={i} type="button" onClick={() => goTo(i)} aria-current={i === current ? 'true' : undefined}
              aria-label={t('public.blockRenderer.imageGallery.goTo', { n: i + 1 })}
              className={`p-[5px] border-0 bg-transparent rounded-full cursor-pointer ${focusCls}`}>
              <span className={`block h-[10px] w-[10px] rounded-full ${i === current ? 'bg-red' : 'bg-muted opacity-40'}`} />
            </button>
          )) : (
            <span className="text-[0.85rem] text-muted tabular-nums">{current + 1} / {count}</span>
          )}
        </div>
      )}
    </section>
  )
}
