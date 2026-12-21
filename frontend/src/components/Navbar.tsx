import { useState, useEffect, Fragment } from 'react'
import type { ReactNode } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useOrgaAccess } from '../pages/orga/orgaApi'
import { useAuth } from '../context/AuthContext'
import { useMyPermissions, useNoDashboard } from '../hooks/useMyPermissions'
import { useEventAccess } from '../hooks/useEventAccess'
import { apiClient } from '../api/client'
import { useDesignSettingsQuery } from '../design/DesignSettingsProvider'
import LanguageSwitcher from './LanguageSwitcher'
import StageNavbar from './StageNavbar'
import { useFeatureFlag } from '../hooks/useFeatureFlags'
import { AddonDockLink, useAddonSlot, useAddonText } from '../hooks/useAddonDock'
import { setSiteName } from '../hooks/useDocumentTitle'
import {
  applyNavOrderWithLogo, navAddonKey, navPageKey, NAV_KEY_ACCOUNT, NAV_KEY_ADMIN, NAV_KEY_LANG, NAV_KEY_LOGOUT, NAV_KEY_ORGA,
} from '../utils/navOrder'

interface NavPage { id: string; slug: string; title: string; sortOrder: number; showInNav: boolean; navUrl?: string }
interface Branding { siteName?: string | null; navbarLogoUrl?: string | null; footerLogoUrl?: string | null }

export default function Navbar() {
  const { t } = useTranslation()
  const { token, canAdmin, logout } = useAuth()
  // Feste Admin-Rollen, Recht "Dashboard sehen" (eigene Rollen wie Plot-Team) oder eigene bzw. freigegebene Veranstaltungen
  const { data: myPerms } = useMyPermissions()
  const { hasEventArea } = useEventAccess()
  const noDashboard = useNoDashboard()
  const showDashboard = canAdmin || !!myPerms?.canSeeDashboard || hasEventArea
  const { canAccess: canAccessOrga } = useOrgaAccess()
  const navigate = useNavigate()
  const location = useLocation()
  const [menuOpen, setMenuOpen] = useState(false)
  const languageSwitcherEnabled = useFeatureFlag('LanguageSwitcherFrontend', false)
  // Addons im Hauptmenü (Andockpunkt site.nav, unter Einstellungen → Addons wählbar) — nur für Angemeldete, öffnen als eigene Seite.
  const addonText = useAddonText()
  const addonLinks = useAddonSlot('site.nav')

  useEffect(() => setMenuOpen(false), [location.pathname])

  // Bewusst die Rohdaten zurückgeben (nicht hier filtern/sortieren) — Footer.tsx nutzt
  // denselben Query-Key ['nav-pages'] und braucht auch die Seiten mit showInNav:false
  // (z.B. für "Im Footer anzeigen"). React Query teilt den Cache pro Key über alle
  // Komponenten hinweg; würde hier vorgefiltert, bekäme Footer nie die vollständige Liste.
  const { data: allPages } = useQuery({
    queryKey: ['nav-pages'],
    queryFn: () => apiClient.get<NavPage[]>('/pages').then(r => r.data),
    staleTime: 60_000,
  })
  const pages = allPages?.filter(p => p.showInNav).sort((a, b) => a.sortOrder - b.sortOrder)

  const { data: branding } = useQuery({
    queryKey: ['branding'],
    queryFn: () => apiClient.get<Branding>('/settings/branding').then(r => r.data),
    staleTime: 300_000,
  })

  useEffect(() => { if (branding?.siteName) setSiteName(branding.siteName) }, [branding?.siteName])
  const design = useDesignSettingsQuery().data
  const logoHeight = design?.navbarLogoHeightPx

  function handleLogout() {
    logout()
    navigate('/')
  }

  // Einträge des Hauptmenüs mit Schlüssel, in Standardreihenfolge; die Reihenfolge stellt man unter Design → Titelleiste ein.
  const entries: { key: string; node: ReactNode }[] = [
    ...(pages ?? []).map(p => ({
      key: navPageKey(p.id),
      node: <Link to={p.navUrl ?? `/${p.slug}`} className="text-nav-text text-sm opacity-85">{p.title}</Link>,
    })),
  ]
  if (token) {
    if (showDashboard) entries.push({ key: NAV_KEY_ADMIN,
      node: <Link to="/admin" className="text-nav-accent text-sm opacity-85">{t(noDashboard ? 'common.management' : 'common.dashboard')}</Link> })
    if (canAccessOrga) entries.push({ key: NAV_KEY_ORGA,
      node: <Link to="/admin/orga" className="text-nav-accent text-sm opacity-85">{t('adminNav.orga')}</Link> })
    for (const i of addonLinks) entries.push({ key: navAddonKey(i.addon, i.id),
      node: <AddonDockLink item={i} className="text-nav-text text-sm opacity-85">{addonText(i.label)}</AddonDockLink> })
    entries.push({ key: NAV_KEY_ACCOUNT, node: <Link to="/mein-konto" className="text-nav-text text-sm opacity-85">{t('common.myAccount')}</Link> })
    entries.push({ key: NAV_KEY_LOGOUT, node: (
      <button onClick={handleLogout}
        className="bg-transparent border-0 text-nav-text opacity-85 cursor-pointer text-sm p-0 text-left">
        {t('common.logout')}
      </button>
    ) })
  } else {
    entries.push({ key: NAV_KEY_ACCOUNT, node: <Link to="/login" className="text-nav-text text-sm opacity-85">{t('common.loginNav')}</Link> })
  }
  if (languageSwitcherEnabled) entries.push({ key: NAV_KEY_LANG, node: <LanguageSwitcher /> })
  const { items: ordered, logoAt } = applyNavOrderWithLogo(entries, design?.navOrder)
  const items = ordered.map(e => <Fragment key={e.key}>{e.node}</Fragment>)
  const links = <>{items}</>

  // Bühnen-Design: großes Logo mittig, schrumpft beim Scrollen nach links (Design → Titelleiste).
  if (design?.navbarLayout === 'stage') {
    const siteName = branding?.siteName ?? t('nav.defaultSiteName')
    return (
      <StageNavbar maxLogoPx={logoHeight ?? STAGE_DEFAULT_LOGO_PX} items={() => items} leftCount={logoAt} menuLabel={t('nav.menu')}
        logo={h => branding?.navbarLogoUrl
          ? <img src={branding.navbarLogoUrl} alt={t('nav.logoAlt')} className="block w-auto max-w-[60vw] object-contain transition-all duration-300 ease-in-out"
              style={{ height: h }} />
          : <span className="block font-bold text-nav-text font-heading tracking-wide whitespace-nowrap transition-all duration-300"
              style={{ fontSize: Math.max(18, Math.round(h / 3)) }}>{siteName}</span>} />
    )
  }

  return (
    <nav className="site-nav bg-nav-bg border-b border-nav-border sticky top-0 z-[100]">
      <div className="flex justify-between items-center px-8 py-3">
        <Link to="/">
          {branding?.navbarLogoUrl
            ? <img src={branding.navbarLogoUrl} alt={t('nav.logoAlt')} className="navbar-logo" data-sized={logoHeight ? '' : undefined}
                style={logoHeight ? { '--navbar-logo-height': `${logoHeight}px` } as React.CSSProperties : undefined} />
            : <span className="font-bold text-nav-text font-heading tracking-wide">{branding?.siteName ?? t('nav.defaultSiteName')}</span>
          }
        </Link>

        {/* Desktop */}
        <div className="hidden md:flex gap-6 items-center">
          {links}
        </div>

        {/* Burger */}
        <button
          className="md:hidden bg-transparent border-0 text-nav-text cursor-pointer text-[1.4rem] p-0 leading-none"
          onClick={() => setMenuOpen(v => !v)}
          aria-label={t('nav.menu')}>
          {menuOpen ? '✕' : '☰'}
        </button>
      </div>

      {/* Mobile menu */}
      {menuOpen && (
        <div className="md:hidden border-t border-nav-border bg-nav-bg px-8 py-4 flex flex-col gap-4">
          {links}
        </div>
      )}
    </nav>
  )
}

/** Logohöhe am Seitenanfang im Bühnen-Design, solange unter Design keine Höhe eingetragen ist. */
export const STAGE_DEFAULT_LOGO_PX = 120
