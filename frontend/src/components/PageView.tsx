import { useTranslation } from 'react-i18next'
import BlockRenderer from './BlockRenderer'
import { localize, localizeBlocks } from '../utils/localize'
import { useContentText } from '../i18n/content'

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
  return (
    <div>
      <div className="relative w-full h-[360px] overflow-hidden bg-nav-bg">
        {page.heroImageUrl && (
          <img src={page.heroImageUrl} alt=""
            className="w-full h-full object-cover block"
            style={{ objectPosition: `50% calc(50% + ${page.heroImageOffsetY ?? 0}px)` }} />
        )}
        <div className="absolute inset-0 flex items-end px-12 py-10"
          style={{ background: 'linear-gradient(to bottom, rgba(13,13,13,0.15) 0%, rgba(13,13,13,0.82) 100%)' }}>
          <h1 className="font-heading text-white tracking-[0.03em]"
            style={{ fontSize: 'clamp(2rem, 5vw, 3.5rem)', textShadow: '0 2px 16px rgba(0,0,0,0.7)' }}>
            {page.title}
          </h1>
        </div>
      </div>

      <div className="bg-bg">
        <div className="max-w-[1100px] mx-auto px-8 py-12">
          <BlockRenderer content={page.content} />
        </div>
      </div>
    </div>
  )
}

function PlainLayout({ page }: { page: PageData }) {
  return (
    <div className="bg-bg min-h-[80vh]">
      <div className="max-w-[900px] mx-auto px-8 py-12">
        <h1 className="font-heading text-[2rem] pb-3 border-b-2 border-red mb-8 text-content">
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
        <h1 className="font-heading text-[2rem] pb-3 border-b-2 border-red mb-8">
          {page.title}
        </h1>
        {page.content && (
          <div className="mb-10">
            <BlockRenderer content={page.content} />
          </div>
        )}
        <div className="grid gap-4" style={{ gridTemplateColumns: 'repeat(auto-fill, minmax(280px, 1fr))' }}>
          <div className="bg-surface2 border border-dashed border-border rounded flex items-center justify-center text-muted text-sm"
            style={{ aspectRatio: '4/3' }}>
            {t('public.pageView.galleryComingSoon')}
          </div>
        </div>
      </div>
    </div>
  )
}
