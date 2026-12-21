import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useInfoBanners, type InfoBannerPosition, type InfoBannerStyle, type PublicInfoBanner } from '../api/infoBanners'

// Feste, gut lesbare Farben: die Banner stehen auf hellen Seiten ebenso wie im dunklen Footer
const COLORS: Record<InfoBannerStyle, { bg: string; border: string; text: string; accent: string }> = {
  info: { bg: '#e9f2fb', border: '#8db8e3', text: '#0f2f4d', accent: '#1d5f9e' },
  notice: { bg: '#fff6da', border: '#e0bb4c', text: '#3f3000', accent: '#7a5600' },
  warning: { bg: '#fdeceb', border: '#e3958d', text: '#561410', accent: '#a3221a' },
}

/**
 * Ein Banner. Alles kommt als reiner Text, nie als HTML; der Link ist auf dem Server geprüft (http(s) oder eigene Seite).
 * preview: für die Vorschau in der Verwaltung, der Link führt dann nirgendwohin.
 */
export function InfoBannerBox({ banner, preview = false }: {
  banner: Pick<PublicInfoBanner, 'title' | 'text' | 'linkUrl' | 'linkLabel' | 'style' | 'fullWidth'>
  preview?: boolean
}) {
  const { t } = useTranslation()
  const c = COLORS[banner.style] ?? COLORS.info
  const label = banner.linkLabel || t('infoBanner.more')
  const linkCls = 'inline-block mt-2 text-sm font-semibold underline underline-offset-2'
  const content = (
    <>
      {banner.title && <p className="m-0 font-semibold text-[0.95rem]" style={{ color: c.text }}>{banner.title}</p>}
      {banner.text && <p className="m-0 mt-0.5 text-sm whitespace-pre-line" style={{ color: c.text }}>{banner.text}</p>}
      {banner.linkUrl && preview && <span className={linkCls} style={{ color: c.accent }}>{label}</span>}
      {banner.linkUrl && !preview && (banner.linkUrl.startsWith('/')
        ? <Link to={banner.linkUrl} className={linkCls} style={{ color: c.accent }}>{label}</Link>
        : <a href={banner.linkUrl} target="_blank" rel="noopener noreferrer" className={linkCls} style={{ color: c.accent }}>{label} ↗</a>)}
    </>
  )
  // Über die ganze Breite: Streifen von Rand zu Rand, Text und Link bleiben in Inhaltsbreite wie der Rest der Seite
  if (banner.fullWidth) return (
    <div className="w-full border-y text-left [overflow-wrap:anywhere]" data-testid="info-banner" data-full-width=""
         style={{ background: c.bg, borderColor: c.border, color: c.text }}>
      <div className={`max-w-[1100px] mx-auto py-3 ${preview ? 'px-4' : 'px-4 sm:px-8'}`}>{content}</div>
    </div>
  )
  return (
    <div className="rounded-md border border-l-4 px-4 py-3 text-left [overflow-wrap:anywhere]" data-testid="info-banner"
         style={{ background: c.bg, borderColor: c.border, borderLeftColor: c.accent, color: c.text }}>
      {content}
    </div>
  )
}

/**
 * Alle gerade sichtbaren Banner einer Position. "belowHeader" steht direkt unter dem Titelbanner, "aboveFooter" zwischen Inhalt
 * und Footer, "footer" als Kasten im Footer, "belowFooter" unter dem Footer. Banner über die ganze Breite docken ohne Abstand
 * an Titelbanner bzw. Footer an; aufeinanderfolgende Kästen stehen zusammen im Inhaltsbereich. Ohne Banner wird nichts ausgegeben.
 */
export default function InfoBannerArea({ position }: { position: InfoBannerPosition }) {
  const { t } = useTranslation()
  const { data } = useInfoBanners()
  const banners = (data ?? []).filter(b => b.position === position)
  if (banners.length === 0) return null
  const spacing = position === 'footer' ? 'pt-8' : 'py-6'
  // In Gruppen: Streifen über die ganze Breite einzeln und ohne Abstand, Kästen hintereinander gemeinsam im Inhaltsbereich
  const groups: { full: boolean; items: PublicInfoBanner[] }[] = []
  for (const b of banners) {
    const last = groups[groups.length - 1]
    if (last && last.full === !!b.fullWidth) last.items.push(b)
    else groups.push({ full: !!b.fullWidth, items: [b] })
  }
  return (
    <aside aria-label={t('infoBanner.region')} data-position={position} className="w-full">
      {groups.map(g => g.full
        ? g.items.map(b => <InfoBannerBox key={b.id} banner={b} />)
        : (
          <div key={g.items[0].id} className={`max-w-[1100px] mx-auto px-4 sm:px-8 ${spacing} grid gap-3`}>
            {g.items.map(b => <InfoBannerBox key={b.id} banner={b} />)}
          </div>
        ))}
    </aside>
  )
}
