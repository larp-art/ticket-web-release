import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import { useAuth, ADMIN_ROLES } from '../context/AuthContext'
import { useEventAccess } from '../hooks/useEventAccess'
import { useMyPermissions, useNoDashboard } from '../hooks/useMyPermissions'
import SocialLinksBar from './SocialLinksBar'
import InfoBannerArea from './InfoBanners'
import type { SocialLink } from '../types/blocks'
import type { Event } from '../types'
import { eventDate, eventEnded } from '../utils/eventDate'
import { useLegal } from '../hooks/useLegal'
import { uiLocale } from '../utils/format'

interface NavPage { slug: string; title: string; sortOrder: number; showInNav: boolean; showInFooter: boolean; navUrl?: string }
interface Branding { siteName?: string | null; navbarLogoUrl?: string | null; footerLogoUrl?: string | null }

export default function Footer() {
  const { t } = useTranslation()
  const { user, token, logout } = useAuth()
  const canSeeDashboard = !!useMyPermissions().data?.canSeeDashboard
  const { hasEventArea } = useEventAccess()
  const noDashboard = useNoDashboard()

  const { data: pages } = useQuery({
    queryKey: ['nav-pages'],
    queryFn: () => apiClient.get<NavPage[]>('/pages').then(r => r.data),
    staleTime: 60_000,
  })

  const { data: events } = useQuery({
    queryKey: ['public-events'],
    queryFn: () => apiClient.get<Event[]>('/events').then(r => r.data),
    staleTime: 120_000,
  })

  const { data: socialLinks } = useQuery({
    queryKey: ['social-links'],
    queryFn: () => apiClient.get<SocialLink[]>('/settings/social').then(r => r.data),
    staleTime: 300_000,
  })

  const { data: branding } = useQuery({
    queryKey: ['branding'],
    queryFn: () => apiClient.get<Branding>('/settings/branding').then(r => r.data),
    staleTime: 300_000,
  })
  const siteName = branding?.siteName || t('nav.defaultSiteName')
  // Rechtliches (Einstellungen → Rechtliches): Impressum/Datenschutz stehen fest unten, nicht noch einmal in der Liste
  const { data: legal } = useLegal()
  const legalSlugs = new Set([legal?.imprint?.slug, legal?.privacy?.slug, legal?.terms?.slug].filter(Boolean))

  const navPages = pages?.filter(p => p.showInNav).sort((a, b) => a.sortOrder - b.sortOrder) ?? []
  // Unabhängig vom Hauptmenü: Seiten, die (auch oder nur) im Footer verlinkt sein sollen
  // (z.B. Impressum/Datenschutz). Bereits über navPages sichtbare werden ausgeschlossen,
  // damit nichts doppelt erscheint (Larp-Art kennt anders als Hexer-Charta keine
  // Unterseiten-Verschachtelung, daher genügt hier der einfache showInNav-Ausschluss).
  const footerOnlyPages = (pages ?? []).filter(p => p.showInFooter && !p.showInNav && !legalSlugs.has(p.slug)).sort((a, b) => a.sortOrder - b.sortOrder)
  // Nur kommende und laufende Veranstaltungen, die nächste zuerst (vergangene stehen in der Liste unter "Vergangene")
  const publishedEvents = (events ?? [])
    .filter(e => e.isPublished && !eventEnded(e))
    .sort((a, b) => eventDate(a.startDate).getTime() - eventDate(b.startDate).getTime())
    .slice(0, 6)

  const year = new Date().getFullYear()

  const linkCls = 'text-nav-text/80 text-sm hover:text-nav-text transition-colors'
  const headCls = 'text-[0.7rem] uppercase tracking-[0.12em] text-nav-text/65 mb-3'

  return (
    <footer className="bg-nav-bg border-t border-nav-border text-nav-text mt-auto">
      <InfoBannerArea position="footer" />
      <div className="max-w-[1100px] mx-auto px-8 pt-12 pb-8 grid gap-8 items-start grid-cols-1 md:grid-cols-[auto_1fr_1fr_1fr]">

        {/* Logo — mobil ausgeblendet */}
        <div className="hidden md:block min-w-[140px]">
          <Link to="/">
            {branding?.footerLogoUrl
              ? <img src={branding.footerLogoUrl} alt={t('nav.logoAlt')} className="max-w-[120px] max-h-[80px] object-contain" />
              : <span className="font-heading text-[1.4rem] font-bold text-nav-text tracking-wide">{siteName}</span>
            }
          </Link>
          {socialLinks && socialLinks.length > 0 && (
            <div className="mt-5">
              <SocialLinksBar links={socialLinks} size={18} />
            </div>
          )}
        </div>

        {/* Navigation */}
        <div>
          <p className={headCls}>{t('footer.navigation')}</p>
          <ul className="list-none flex flex-col gap-2">
            {navPages.map(p => (
              <li key={p.slug}>
                <Link to={p.navUrl ?? `/${p.slug}`} className={linkCls}>{p.title}</Link>
              </li>
            ))}
            {footerOnlyPages.map(p => (
              <li key={p.slug}>
                <Link to={p.navUrl ?? `/${p.slug}`} className={linkCls}>{p.title}</Link>
              </li>
            ))}
          </ul>
        </div>

        {/* Veranstaltungen */}
        <div>
          <p className={headCls}>{t('footer.events')}</p>
          <ul className="list-none flex flex-col gap-2">
            {publishedEvents.length === 0 && (
              <li><span className="text-nav-text/65 text-sm">{t('footer.noEvents')}</span></li>
            )}
            {publishedEvents.map(e => (
              <li key={e.slug}>
                <Link to={`/events/${e.slug}`} className={linkCls}>
                  {e.title}
                  <span className="block text-[0.72rem] text-nav-text/65">
                    {eventDate(e.startDate).toLocaleDateString(uiLocale(), { day: 'numeric', month: 'short', year: 'numeric' })}
                  </span>
                </Link>
              </li>
            ))}
            <li className="mt-1">
              <Link to="/events" className="text-nav-text/65 text-[0.8rem] hover:text-nav-text/80">{t('footer.allEvents')}</Link>
            </li>
          </ul>
        </div>

        {/* Konto */}
        <div>
          <p className={headCls}>{t('footer.account')}</p>
          <ul className="list-none flex flex-col gap-2">
            {!token && (
              <>
                <li><Link to="/login" className={linkCls}>{t('common.loginNav')}</Link></li>
                <li><Link to="/register" className={linkCls}>{t('common.register')}</Link></li>
                {/* Buchungen laufen über E-Mail + Zugangscode, nicht über das Konto — darum auch ohne Anmeldung */}
                <li><Link to="/meine-buchung" className={linkCls}>{t('common.myBooking')}</Link></li>
              </>
            )}
            {token && (
              <>
                <li>
                  <span className="text-nav-text/65 text-sm">{user?.firstName} {user?.lastName}</span>
                </li>
                <li><Link to="/mein-konto" className={linkCls}>{t('common.myAccount')}</Link></li>
                <li><Link to="/meine-buchung" className={linkCls}>{t('common.myBooking')}</Link></li>
                {(user?.roles?.some(r => ADMIN_ROLES.includes(r)) || canSeeDashboard || hasEventArea) && (
                  <li><Link to="/admin" className={linkCls}>{t(noDashboard ? 'common.management' : 'common.dashboard')}</Link></li>
                )}
                <li>
                  <button onClick={logout}
                    className="text-nav-text/80 text-sm hover:text-nav-text transition-colors bg-transparent border-0 p-0 cursor-pointer font-inherit text-left">
                    {t('common.logout')}
                  </button>
                </li>
              </>
            )}
          </ul>
        </div>

      </div>

      <div className="border-t border-nav-border px-8 py-4 text-center text-xs text-nav-text/65 flex flex-wrap justify-center items-center gap-x-3 gap-y-1">
        <a href="https://larp-art.eu" target="_blank" rel="noopener noreferrer" className="text-nav-text/80 hover:text-nav-text" data-footer-powered-by>{t('footer.poweredBy')}</a>
        <span>{t('footer.copyright', { year, name: siteName })}</span>
        <span className="flex flex-wrap justify-center gap-x-3" data-footer-legal>
          {legal?.imprint && <Link to="/impressum" className="text-nav-text/80 hover:text-nav-text">{t('public.legal.imprint')}</Link>}
          {legal?.privacy && <Link to="/datenschutz" className="text-nav-text/80 hover:text-nav-text">{t('public.legal.privacy')}</Link>}
          <Link to="/rechtliches" className="text-nav-text/80 hover:text-nav-text">{t('public.legal.title')}</Link>
        </span>
      </div>
    </footer>
  )
}
