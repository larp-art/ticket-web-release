import { useState, useEffect } from 'react'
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
import { useFeatureFlag } from '../hooks/useFeatureFlags'
import { AddonDockLink, useAddonSlot, useAddonText } from '../hooks/useAddonDock'

interface NavPage { slug: string; title: string; sortOrder: number; showInNav: boolean; navUrl?: string }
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

  useEffect(() => { if (branding?.siteName) document.title = branding.siteName }, [branding?.siteName])
  const logoHeight = useDesignSettingsQuery().data?.navbarLogoHeightPx

  function handleLogout() {
    logout()
    navigate('/')
  }

  const links = (
    <>
      {pages?.map(p => (
        <Link key={p.slug} to={p.navUrl ?? `/${p.slug}`} className="text-nav-text text-sm opacity-85">{p.title}</Link>
      ))}
      {token ? (
        <>
          {showDashboard && <Link to="/admin" className="text-nav-accent text-sm opacity-85">{t(noDashboard ? 'common.management' : 'common.dashboard')}</Link>}
          {canAccessOrga && <Link to="/admin/orga" className="text-nav-accent text-sm opacity-85">{t('adminNav.orga')}</Link>}
          {addonLinks.map(i => (
            <AddonDockLink key={`${i.addon}:${i.id}`} item={i} className="text-nav-text text-sm opacity-85">{addonText(i.label)}</AddonDockLink>
          ))}
          <Link to="/mein-konto" className="text-nav-text text-sm opacity-85">{t('common.myAccount')}</Link>
          <button onClick={handleLogout}
            className="bg-transparent border-0 text-nav-text opacity-85 cursor-pointer text-sm p-0 text-left">
            {t('common.logout')}
          </button>
        </>
      ) : (
        <Link to="/login" className="text-nav-text text-sm opacity-85">{t('common.loginNav')}</Link>
      )}
      {languageSwitcherEnabled && <LanguageSwitcher />}
    </>
  )

  return (
    <nav className="bg-nav-bg border-b border-nav-border sticky top-0 z-[100]">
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
