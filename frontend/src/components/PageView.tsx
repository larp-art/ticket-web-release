import { useTranslation } from 'react-i18next'
import BlockRenderer, { BlockList, FullWidthBlock, usePageBlocks } from './BlockRenderer'
import { splitFullWidth } from '../types/blocks'
import { localize, localizeBlocks } from '../utils/localize'
import { useContentText } from '../i18n/content'
import { useMarkStageHero } from '../context/StageHero'

interface PageData {
  title: string
  titleEn?: string | null
  layout: 0 | 1 | 2
  heroImageUrl?: string
  heroImageOffsetY?: number
  content?: string
  contentEn?: string | null
}

export default function PageView({ page }: { page: PageData }) {
  const { i18n } = useTranslation()
  useContentText() // neu zeichnen, sobald Inhaltsübersetzungen eintreffen (localize fragt sie an)
  const localized: PageData = {
    ...page,
    title: localize(i18n.language, page.title, page.titleEn) ?? page.title,
    content: localizeBlocks(i18n.language, page.content, page.contentEn),
  }
  if (localized.layout === 2) return <GalleryLayout page={localized} />
  if (localized.layout === 1) return <PlainLayout page={localized} />
  return <StageLayout page={localized} />
}

function StageLayout({ page }: { page: PageData }) {
  useMarkStageHero()
  const parts = splitFullWidth(usePageBlocks(page.content))
  return (
    <div>
      <div className="relative w-full h-[360px] overflow-hidden bg-nav-bg">
        {page.heroImageUrl && (
          <img src={page.heroImageUrl} alt=""
            className="w-full h-full object-cover block"
            style={{ objectPosition: `50% calc(50% + ${page.heroImageOffsetY ?? 0}px)` }} />
        )}
        <div className="absolute inset-0 flex items-end px-12 py-10 max-md:px-4 max-md:py-5 [background:linear-gradient(to_bottom,rgba(13,13,13,0.15)_0%,rgba(13,13,13,0.82)_100%)]">
          <h1 className="font-heading text-white tracking-[0.03em] min-w-0 [overflow-wrap:anywhere] text-[length:min(7.8vw,max(2rem,5vw),3.5rem)]! [text-shadow:0_2px_16px_rgba(0,0,0,0.7)]">
            {page.title}
          </h1>
        </div>
      </div>

      {/* Addon-Widgets mit „Volle Breite“ stehen außerhalb der Inhaltsspalte, als erster Block direkt unter der Bühne */}
      <div className="bg-bg">
        {parts.length === 0 && <div className="max-w-[1100px] mx-auto px-8 py-12" />}
        {parts.map((part, i) => 'full' in part
          ? <FullWidthBlock key={part.full.id} block={part.full} />
          : (
            <div key={part.blocks[0].id + i} className="max-w-[1100px] mx-auto px-8 py-12">
              <BlockList blocks={part.blocks} />
            </div>
          ))}
      </div>
    </div>
  )
}

function PlainLayout({ page }: { page: PageData }) {
  return (
    <div className="bg-bg min-h-[80vh]">
      <div className="max-w-[900px] mx-auto px-8 py-12">
        <h1 className="font-heading text-[length:min(7.8vw,2rem)] pb-3 border-b-2 border-red mb-8 text-content [overflow-wrap:anywhere]">
          {page.title}
        </h1>
        <BlockRenderer content={page.content} />
      </div>
    </div>
  )
}

function GalleryLayout({ page }: { page: PageData }) {
  const { t } = useTranslation()
  return (
    <div className="bg-bg min-h-[80vh]">
      <div className="max-w-[1200px] mx-auto px-8 py-12">
        <h1 className="font-heading text-[length:min(7.8vw,2rem)] pb-3 border-b-2 border-red mb-8 [overflow-wrap:anywhere]">
          {page.title}
        </h1>
        {page.content && (
          <div className="mb-10">
            <BlockRenderer content={page.content} />
          </div>
        )}
        <div className="grid gap-4 grid-cols-[repeat(auto-fill,minmax(280px,1fr))]">
          <div className="bg-surface2 border border-dashed border-border rounded flex items-center justify-center text-muted text-sm aspect-[4/3]">
            {t('public.pageView.galleryComingSoon')}
          </div>
        </div>
      </div>
    </div>
  )
}
