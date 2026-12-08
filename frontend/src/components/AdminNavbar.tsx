import { useState, useRef, useEffect } from 'react'
import { Link, NavLink, useNavigate, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useOrgaAccess } from '../pages/orga/orgaApi'
import { useAuth, isCheckInOnlyRole } from '../context/AuthContext'
import { EventRight, OUTBOX_RIGHTS, TICKET_LIST_RIGHTS, useEventAccess, useGlobalRoles } from '../hooks/useEventAccess'
import { useTheme } from '../context/ThemeContext'
import { useEmailOutboxCount, useEmailOutbox, useSendAllEmails, useRequeueEmails, useRemoveOutboxItem, type SendProgress } from '../hooks/useEmailOutbox'
import { useFeatureFlag } from '../hooks/useFeatureFlags'
import { AddonDockLink, useAddonSlot, useAddonText } from '../hooks/useAddonDock'
import { MAILBOX_ROUTE, useWebmailInbox, type WebmailInbox } from '../hooks/useWebmailInbox'
import { useMyPermissions, useNoDashboard } from '../hooks/useMyPermissions'
import LanguageSwitcher from './LanguageSwitcher'

// Posteingang des Webmail-Addons: ungelesene Mails je Postfach, Klick wechselt ins Postfach (Unterseite /admin/postfach)
function InboxSection({ inbox, onOpen }: { inbox: WebmailInbox; onOpen: (accountId?: string) => void }) {
  const { t } = useTranslation()
  return (
    <div className="border-b border-[#222]">
      <div className="flex justify-between items-center px-4 py-3 border-b border-[#222]">
        <span className="font-semibold text-[0.9rem]">{t('adminNav.inbox')}</span>
        <span className="text-[0.8rem]" style={{ color: inbox.unread > 0 ? '#88aaff' : '#888' }}>
          {t('adminNav.inboxPopover.unreadCount', { count: inbox.unread })}
        </span>
      </div>
      {inbox.mailboxes.map(m => (
        <button key={m.id} onClick={() => onOpen(m.id)}
          className="w-full flex justify-between items-center gap-3 px-4 py-2 max-md:py-3 border-0 border-b border-[#1a1a1a] bg-transparent cursor-pointer text-left hover:bg-[#1a1a1a]">
          <span className="text-[0.83rem] text-[#ddd] truncate">{m.name}</span>
          {m.error
            ? <span className="shrink-0 text-[0.75rem] text-[#aa6666]" title={m.error}>{t('adminNav.inboxPopover.error')}</span>
            : <span className="shrink-0 text-[0.8rem]" style={{ color: m.unread > 0 ? '#88aaff' : '#8a8a8a', fontWeight: m.unread > 0 ? 700 : 400 }}>
                {m.unread > 0 ? t('adminNav.inboxPopover.newMails', { count: m.unread }) : '–'}
              </span>}
        </button>
      ))}
      {inbox.mailboxes.length === 0 && (
        <p className="px-4 py-3 text-admin-muted text-[0.85rem] m-0">{t('adminNav.inboxPopover.noMailbox')}</p>
      )}
      <div className="px-4 py-3">
        <button onClick={() => onOpen()}
          className="w-full py-2 max-md:py-3 rounded font-semibold text-[0.88rem] cursor-pointer"
          style={{ background: '#1a2340', border: '1px solid #2a3a70', color: '#88aaff' }}>
          {t('adminNav.inboxPopover.openMailbox')} →
        </button>
      </div>
    </div>
  )
}

function MailPopover({ onClose, inbox, showOutbox }: { onClose: () => void; inbox: WebmailInbox; showOutbox: boolean }) {
  const navigate = useNavigate()
  const openMailbox = (accountId?: string) => {
    onClose()
    navigate(accountId ? `${MAILBOX_ROUTE}?konto=${accountId}` : MAILBOX_ROUTE)
  }
  return (
    <>
      <div className="fixed inset-0 z-[199] max-md:bg-black/60" onClick={onClose} />
      {/* Handy: unter der Leiste über die ganze Breite, scrollt bei langer Liste selbst */}
      <div className="absolute right-0 top-[calc(100%+8px)] w-[420px] rounded-lg z-[200] shadow-xl overflow-hidden
        max-md:fixed max-md:left-2 max-md:right-2 max-md:top-[3.25rem] max-md:w-auto max-md:max-h-[calc(100dvh-4rem)] max-md:overflow-y-auto"
        style={{ background: '#141414', border: '1px solid #333' }}>
        {inbox.available && <InboxSection inbox={inbox} onOpen={openMailbox} />}
        {showOutbox && <OutboxSection />}
      </div>
    </>
  )
}

function OutboxSection() {
  const { t } = useTranslation()
  const { data: items = [], isLoading } = useEmailOutbox()
  const sendAll = useSendAllEmails()
  const requeue = useRequeueEmails()
  const remove = useRemoveOutboxItem()
  const [result, setResult] = useState<SendProgress | null>(null)
  const [error, setError] = useState<string | null>(null)
  const waiting = items.filter(i => i.status !== 'Failed' && i.status !== 'Unclear').length
  const failed = items.filter(i => i.status === 'Failed').length

  const onError = (err: unknown) =>
    setError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('adminNav.outboxPopover.actionFailed'))

  // Bis hierhin Verschicktes bleibt stehen, auch wenn ein späterer Stapel scheitert
  const handleSend = () => {
    setResult(null)
    setError(null)
    sendAll.mutate(setResult, { onError: () => setError(t('adminNav.outboxPopover.sendFailed')) })
  }
  const handleRequeue = (id?: string) => { setError(null); requeue.mutate(id, { onError }) }
  const handleRemove = (id: string) => { setError(null); remove.mutate(id, { onError }) }

  return (
    <>
      <div className="flex justify-between items-center px-4 py-3 border-b border-[#222]">
        <span className="font-semibold text-[0.9rem]">{t('adminNav.outbox')}</span>
        <span className="text-admin-muted text-[0.8rem]">{t('adminNav.outboxPopover.emailCount', { count: waiting })}</span>
      </div>

      {result && (
        <div className="px-4 py-2 text-[0.82rem]" role="status"
          style={{ background: result.failed > 0 ? '#1a0d0d' : '#0d1a0d', color: result.failed > 0 ? '#ff8888' : '#88dd88' }}>
          {t('adminNav.outboxPopover.sentResult', { sent: result.sent })}{result.failed > 0 ? t('adminNav.outboxPopover.failedSuffix', { count: result.failed }) : ''}
          {result.remaining > 0 && t('adminNav.outboxPopover.remainingSuffix', { count: result.remaining })}
          {result.error && <p className="mt-1">{t('adminNav.outboxPopover.stopped', { error: result.error })}</p>}
        </div>
      )}
      {error && (
        <div className="px-4 py-2 text-[0.82rem]" role="alert" style={{ background: '#1a0d0d', color: '#ff8888' }}>{error}</div>
      )}

      <div className="max-h-[320px] overflow-y-auto max-md:max-h-[50dvh]">
        {isLoading && <p className="px-4 py-3 text-admin-muted text-[0.85rem]">{t('adminNav.outboxPopover.loading')}</p>}
        {!isLoading && items.length === 0 && (
          <p className="px-4 py-3 text-admin-muted text-[0.85rem]">{t('adminNav.outboxPopover.empty')}</p>
        )}
        {items.map(item => (
          <div key={item.id} className="flex justify-between items-start max-md:items-center px-4 py-2.5 border-b border-[#1a1a1a] gap-3">
            <div className="min-w-0">
              {/* Handy: Bezeichnung vollständig (umbrechend) statt abgeschnitten */}
              <p className="text-[0.83rem] text-[#ddd] truncate max-md:whitespace-normal max-md:[overflow-wrap:anywhere]">{item.label}</p>
              <p className="text-[0.75rem] text-[#8a8a8a] truncate">{item.to}</p>
              {(item.status === 'Failed' || item.status === 'Unclear') && (
                <p className="text-[0.75rem] mt-0.5 [overflow-wrap:anywhere]" style={{ color: item.status === 'Failed' ? '#ff8888' : '#ddaa55' }}>
                  {item.error ?? t('adminNav.outboxPopover.failed')}{' '}
                  <button disabled={requeue.isPending}
                    onClick={() => { if (item.status === 'Failed' || confirm(t('adminNav.outboxPopover.requeueUnclearConfirm'))) handleRequeue(item.id) }}
                    className="bg-transparent border-0 p-0 underline cursor-pointer text-[0.75rem]" style={{ color: '#88aaff' }}>
                    {t('adminNav.outboxPopover.requeue')}
                  </button>
                </p>
              )}
            </div>
            <button onClick={() => handleRemove(item.id)} aria-label={t('adminNav.outboxPopover.remove')} title={t('adminNav.outboxPopover.remove')}
              className="shrink-0 text-[#9a9a9a] hover:text-[#bbb] bg-transparent border-0 cursor-pointer text-[0.82rem] p-0
                max-md:w-9 max-md:h-9 max-md:rounded max-md:border max-md:border-solid max-md:border-[#333] max-md:text-[#888] max-md:text-base">
              ✕
            </button>
          </div>
        ))}
      </div>

      {(waiting > 0 || failed > 1 || sendAll.isPending) && (
        <div className="px-4 py-3 border-t border-[#222] flex flex-col gap-2">
          {(waiting > 0 || sendAll.isPending) && (
            <button onClick={handleSend} disabled={sendAll.isPending}
              className="w-full py-2 max-md:py-3 rounded font-semibold text-[0.88rem] cursor-pointer"
              style={{ background: '#1a3060', border: '1px solid #2a50a0', color: '#88aaff' }}>
              {sendAll.isPending ? t('adminNav.outboxPopover.sending') : t('adminNav.outboxPopover.sendNow', { count: waiting })}
            </button>
          )}
          {failed > 1 && (
            <button onClick={() => handleRequeue()} disabled={requeue.isPending || sendAll.isPending}
              className="w-full py-2 max-md:py-3 rounded text-[0.82rem] cursor-pointer bg-transparent"
              style={{ border: '1px solid #333', color: '#88aaff' }}>
              {t('adminNav.outboxPopover.requeueAll', { count: failed })}
            </button>
          )}
        </div>
      )}
    </>
  )
}

const SETTINGS_PATHS = ['/admin/mediathek', '/admin/downloads', '/admin/users', '/admin/locations', '/admin/location-reports', '/admin/pages', '/admin/settings', '/admin/infomails', '/admin/addons']

export default function AdminNavbar() {
  const { canAccess: canAccessOrga } = useOrgaAccess()
  const { t } = useTranslation()
  const { user, logout, canAdmin } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const { theme, setTheme, themes } = useTheme()
  // Ohne feste Admin-Rolle für alle Veranstaltungen (eigene Rollen wie "Plot-Team", Eventmanager, freigegebene Konten): Leiste
  // zeigt nur, wofür es Rechte gibt. Postausgang nur mit einer passenden Freigabe, der Posteingang, wenn das Webmail-Addon ein
  // Postfach freigibt.
  const globalRoles = useGlobalRoles()
  const access = useEventAccess()
  const isOrgaOnly = !access.staff
  const showOutboxCount = access.staff || access.hasAny(OUTBOX_RIGHTS)
  const myPerms = useMyPermissions().data
  // Mit dem Recht aus der Rollen-Matrix oder über eine Freigabe (dann nur verschicken)
  const canInfomails = !!myPerms?.canManageInfomails || access.hasAny(EventRight.Infomails)
  const canDashboard = !!myPerms?.canSeeDashboard
  const noDashboard = useNoDashboard()
  const { data: { count: outboxCount, failed: outboxFailed } = { count: 0, failed: 0 } } = useEmailOutboxCount(showOutboxCount)
  const inbox = useWebmailInbox()
  const languageSwitcherEnabled = useFeatureFlag('LanguageSwitcherBackend', false)
  // Menüeinträge der Addons (Andockpunkte, siehe hooks/useAddonDock): oberste Leiste nach den festen Punkten (z. B. der Shop),
  // im Menü "Einstellungen" nach "Seiten" und als Unterpunkt von "Locations". Ein-/ausschalten unter Einstellungen → Addons.
  const addonText = useAddonText()
  const addonNav = useAddonSlot('admin.nav')
  const addonSettings = useAddonSlot('admin.settings')
  const addonLocations = useAddonSlot('admin.settings.locations')
  const [showOutbox, setShowOutbox] = useState(false)
  const [showSettings, setShowSettings] = useState(false)
  const [showThemePicker, setShowThemePicker] = useState(false)
  const [menuOpen, setMenuOpen] = useState(false)
  const settingsRef = useRef<HTMLDivElement>(null)
  const themeRef = useRef<HTMLDivElement>(null)

  // /admin/addons/plugins/... (Addon-Widgets wie Shop) und /admin/addons/open/... (eingebettete Addons) bewusst ausgenommen — die haben ggf. einen
  // eigenen obersten Menüpunkt (Andockpunkt admin.nav) und sollen dann nicht zusätzlich das
  // Einstellungen-Dropdown als aktiv markieren.
  const settingsActive = SETTINGS_PATHS.some(p => location.pathname.startsWith(p))
    && !location.pathname.startsWith('/admin/addons/plugins/') && !location.pathname.startsWith('/admin/addons/open/')
  const isCheckInOnly = isCheckInOnlyRole(globalRoles)

  useEffect(() => { setMenuOpen(false); setShowSettings(false) }, [location.pathname])

  useEffect(() => {
    if (!showSettings) return
    const handler = (e: MouseEvent) => {
      if (settingsRef.current && !settingsRef.current.contains(e.target as Node))
        setShowSettings(false)
    }
    document.addEventListener('mousedown', handler)
    return () => document.removeEventListener('mousedown', handler)
  }, [showSettings])

  useEffect(() => {
    if (!showThemePicker) return
    const handler = (e: MouseEvent) => {
      if (themeRef.current && !themeRef.current.contains(e.target as Node))
        setShowThemePicker(false)
    }
    document.addEventListener('mousedown', handler)
    return () => document.removeEventListener('mousedown', handler)
  }, [showThemePicker])

  function handleLogout() {
    logout()
    navigate('/')
  }

  const navCls = ({ isActive }: { isActive: boolean }) =>
    `pb-[2px] border-b-2 ${isActive ? 'text-[#e8e8e8] border-[#88aaff]' : 'text-[#888] border-transparent'}`

  // Handy-Menü: ganze Zeile tippbar, aktuelle Seite mit Balken links und hinterlegt
  const mobileLinkCls = ({ isActive }: { isActive: boolean }) =>
    `block text-[0.95rem] py-2.5 px-3 rounded border-l-[3px] no-underline ${isActive ? 'text-[#e8e8e8] bg-[#1a2240] border-[#88aaff] font-semibold' : 'text-[#999] border-transparent'}`

  const dropdownItem = 'block px-4 py-2 text-[0.85rem] text-[#888] hover:text-[#ddd] hover:bg-[#1e1e1e] transition-colors no-underline'
  const dropdownItemActive = 'block px-4 py-2 text-[0.85rem] text-[#e8e8e8] bg-[#1a2240] no-underline'
  const dropdownSubItem = 'block pl-8 pr-4 py-1.5 text-[0.8rem] text-[#777] hover:text-[#ddd] hover:bg-[#1e1e1e] transition-colors no-underline'
  const dropdownSubItemActive = 'block pl-8 pr-4 py-1.5 text-[0.8rem] text-[#e8e8e8] bg-[#1a2240] no-underline'

  // Menü ohne Admin-Rolle für alle Veranstaltungen, für die breite Leiste und das Handy-Menü
  const limitedLinks: { to: string; label: string }[] = [
    ...(access.hasEventArea ? [{ to: '/admin/events', label: t('adminNav.events') }] : []),
    ...(access.hasAny(TICKET_LIST_RIGHTS) ? [{ to: '/admin/tickets', label: t('adminNav.ticketQuota') }] : []),
    ...(access.hasAny(EventRight.CheckIn) ? [{ to: '/admin/checkin', label: t('adminNav.checkIn') }] : []),
    ...(access.hasAny(EventRight.Distribution) ? [{ to: '/admin/distribution', label: t('adminNav.playerDistribution') }] : []),
    ...(access.hasAny(TICKET_LIST_RIGHTS) ? [{ to: '/admin/druckvorlagen', label: t('adminNav.printTemplates') }] : []),
    ...(canAccessOrga ? [{ to: '/admin/orga', label: t('adminNav.orga') }] : []),
    ...(canInfomails ? [{ to: '/admin/infomails', label: t('adminNav.infomailDesigner') }] : []),
    // Diese Seiten brauchen wie bisher eine eingebaute Admin-Rolle, hier eine mit eingeschränkter Zuständigkeit
    ...(canAdmin && (myPerms?.canEditLocations || user?.roles.some(r => r === 'Editor' || r === 'EventManager'))
      ? [{ to: '/admin/locations', label: t('adminNav.locations') }] : []),
    ...(canAdmin && (myPerms?.canEditPages || user?.roles.includes('Editor')) ? [{ to: '/admin/pages', label: t('adminNav.pages') }] : []),
    ...(user?.roles.includes('Editor') ? [
      { to: '/admin/mediathek', label: t('adminNav.mediaLibrary') }, { to: '/admin/downloads', label: t('adminNav.downloads') }] : []),
  ]

  // Post-Knopf (Posteingang/Postausgang): in der Desktop-Leiste und am Handy neben dem Menü
  const mailControl = (showOutboxCount || inbox.available) && <div className="relative">
    <button onClick={() => { setShowOutbox(v => !v); setMenuOpen(false) }}
      title={[
        inbox.available ? t('adminNav.inboxPopover.unreadCount', { count: inbox.unread }) : null,
        showOutboxCount ? `${t('adminNav.outbox')}: ${t('adminNav.outboxPopover.emailCount', { count: outboxCount })}${
          outboxFailed > 0 ? t('adminNav.outboxPopover.failedSuffix', { count: outboxFailed }) : ''}` : null,
      ].filter(Boolean).join(' · ')}
      className="relative flex items-center gap-1.5 px-2.5 py-1 max-md:px-3 max-md:py-1.5 rounded cursor-pointer border text-[0.82rem]"
      style={inbox.unread > 0
        ? { background: '#1a2340', borderColor: '#2a3a70', color: '#88aaff' }
        : outboxCount > 0
          ? { background: '#1a2a1a', borderColor: '#3a6a3a', color: '#88dd88' }
          : { background: 'transparent', borderColor: '#2a2a2a', color: '#8a8a8a' }}>
      ✉
      {inbox.unread > 0 && <span className="font-bold" style={{ color: '#88aaff' }}>{inbox.unread}</span>}
      {outboxCount > 0 && <span className="font-bold" style={{ color: '#88dd88' }}>{inbox.unread > 0 ? '↑' : ''}{outboxCount}</span>}
      {outboxFailed > 0 && <span className="font-bold" style={{ color: '#ff8888' }}>!{outboxFailed}</span>}
    </button>
    {showOutbox && <MailPopover onClose={() => setShowOutbox(false)} inbox={inbox} showOutbox={showOutboxCount} />}
  </div>

  return (
    <nav className="bg-[color:var(--at-nav-bg,#0d0d0d)] border-b border-[#2a2a2a] sticky top-0 z-[100] text-sm">
      {/* Main bar */}
      <div className="relative z-[2] flex justify-between items-center px-4 md:px-8 py-1.5 md:py-[0.6rem]">
        {/* Left: Desktop links */}
        <div className="hidden xl:flex gap-5 2xl:gap-6 items-center">
          {isOrgaOnly ? (
            <>
              {canDashboard && <Link to="/admin" className="font-bold text-[#88aaff]">{t('common.dashboard')}</Link>}
              {limitedLinks.map(l => <NavLink key={l.to} to={l.to} className={navCls}>{l.label}</NavLink>)}
            </>
          ) : isCheckInOnly && !access.hasEventArea ? (
            <>
              <Link to="/admin/checkin" className="font-bold text-[#88aaff]">{t('adminNav.checkIn')}</Link>
            </>
          ) : (
            <>
              {!noDashboard && <Link to="/admin" className="font-bold text-[#88aaff]">{t('common.dashboard')}</Link>}
              <NavLink to="/admin/events" className={navCls}>{t('adminNav.events')}</NavLink>
              <NavLink to="/admin/tickets" className={navCls}>{t('adminNav.ticketQuota')}</NavLink>
              <NavLink to="/admin/checkin" className={navCls}>{t('adminNav.checkIn')}</NavLink>
              <NavLink to="/admin/distribution" className={navCls}>{t('adminNav.playerDistribution')}</NavLink>
              <NavLink to="/admin/druckvorlagen" className={navCls}>{t('adminNav.printTemplates')}</NavLink>
              <NavLink to="/admin/galleries" className={navCls}>{t('adminNav.galleries')}</NavLink>
              {canAccessOrga && <NavLink to="/admin/orga" className={navCls}>{t('adminNav.orga')}</NavLink>}
              {addonNav.map(i => (
                <AddonDockLink key={`${i.addon}:${i.id}`} item={i} className={navCls}>{addonText(i.label)}</AddonDockLink>
              ))}

              <div ref={settingsRef} className="relative">
                <button
                  onClick={() => setShowSettings(v => !v)}
                  className={`pb-[2px] border-b-2 bg-transparent border-x-0 border-t-0 cursor-pointer text-sm p-0
                    ${settingsActive ? 'text-[#e8e8e8] border-b-[#88aaff]' : 'text-[#888] border-b-transparent'}`}>
                  {t('adminNav.settings')} {showSettings ? '▴' : '▾'}
                </button>

                {showSettings && (
                  <div className="absolute left-0 top-[calc(100%+10px)] rounded-lg shadow-xl overflow-hidden"
                    style={{ background: '#141414', border: '1px solid #2a2a2a', minWidth: 170, zIndex: 200 }}>
                    <NavLink to="/admin/mediathek" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.mediaLibrary')}</NavLink>
                    <NavLink to="/admin/downloads" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.downloads')}</NavLink>
                    <NavLink to="/admin/users" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.users')}</NavLink>
                    <NavLink to="/admin/locations" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.locations')}</NavLink>
                    <NavLink to="/admin/location-reports" className={({ isActive }) => isActive ? dropdownSubItemActive : dropdownSubItem}>↳ {t('adminNav.locationReports')}</NavLink>
                    {addonLocations.map(i => (
                      <AddonDockLink key={`${i.addon}:${i.id}`} item={i}
                        className={({ isActive }) => isActive ? dropdownSubItemActive : dropdownSubItem}>↳ {addonText(i.label)}</AddonDockLink>
                    ))}
                    <NavLink to="/admin/pages" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.pages')}</NavLink>
                    {addonSettings.map(i => (
                      <AddonDockLink key={`${i.addon}:${i.id}`} item={i}
                        className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{addonText(i.label)}</AddonDockLink>
                    ))}
                    <div style={{ borderTop: '1px solid #222' }}>
                      {canInfomails && <NavLink to="/admin/infomails" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.infomailDesigner')}</NavLink>}
                      <NavLink to="/admin/settings" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.configuration')}</NavLink>
                      <NavLink to="/admin/addons" className={({ isActive }) => isActive ? dropdownItemActive : dropdownItem}>{t('adminNav.addons')}</NavLink>
                    </div>
                  </div>
                )}
              </div>
            </>
          )}
        </div>

        {/* Mobile: title */}
        <Link to="/admin" className="xl:hidden font-bold text-[#88aaff]">{t('adminNav.admin')}</Link>

        {/* Right: Desktop controls */}
        <div className="hidden xl:flex gap-4 2xl:gap-5 items-center text-[#9a9a9a] shrink-0">
          <Link to="/" className="text-[#8f8f8f] text-[0.85rem]">← {t('common.backToSite')}</Link>
          <span className="text-[0.85rem]">{user?.firstName} {user?.lastName}</span>
          {languageSwitcherEnabled && <LanguageSwitcher dark />}

          <div ref={themeRef} className="relative">
            <button onClick={() => setShowThemePicker(v => !v)} title={t('adminNav.chooseColorScheme')}
              className="flex items-center gap-1.5 bg-transparent border-0 cursor-pointer p-0">
              <span style={{
                display: 'inline-block', width: 14, height: 14, borderRadius: '50%',
                background: themes.find(t => t.id === theme)?.swatch ?? '#1a1a1a',
                border: '2px solid #555',
              }} />
              <span className="text-[0.8rem] text-[#9a9a9a]">▾</span>
            </button>
            {showThemePicker && (
              <div className="absolute right-0 top-[calc(100%+8px)] rounded-lg shadow-xl p-2 grid grid-cols-2 gap-x-2 gap-y-1"
                style={{ background: '#141414', border: '1px solid #2a2a2a', minWidth: 300, zIndex: 200 }}>
                {[true, false].map(light => (
                  <div key={String(light)} className="flex flex-col gap-1">
                    <p className="m-0 px-2 pt-1 pb-0.5 text-[0.7rem] uppercase tracking-wider text-[#9a9a9a]">
                      {light ? t('adminNav.themesLight') : t('adminNav.themesDark')}
                    </p>
                    {themes.filter(th => th.light === light).map(th => (
                      <button key={th.id} onClick={() => { setTheme(th.id); setShowThemePicker(false) }} data-theme-option={th.id}
                        className="flex items-center gap-2.5 px-2 py-1.5 rounded text-left bg-transparent border-0 cursor-pointer w-full"
                        style={{ background: theme === th.id ? '#262626' : 'transparent', color: theme === th.id ? '#f0f0f0' : '#b0b0b0' }}>
                        {/* Vorschau: Seitengrund mit Kachel, Akzent und Menüleiste */}
                        <span aria-hidden style={{
                          position: 'relative', display: 'inline-block', width: 30, height: 20, borderRadius: 4, flexShrink: 0, overflow: 'hidden',
                          background: th.swatch, outline: theme === th.id ? '2px solid #88aaff' : '1px solid #555', outlineOffset: theme === th.id ? 1 : 0,
                        }}>
                          <span style={{ position: 'absolute', left: 0, right: 0, top: 0, height: 4, background: th.nav }} />
                          <span style={{ position: 'absolute', left: 4, top: 7, width: 16, height: 10, borderRadius: 2, background: th.surface }} />
                          <span style={{ position: 'absolute', right: 3, top: 9, width: 6, height: 6, borderRadius: '50%', background: th.accent }} />
                        </span>
                        <span className="text-[0.83rem]">{t(`adminNav.themeNames.${th.id}`, { defaultValue: th.label })}</span>
                      </button>
                    ))}
                  </div>
                ))}
              </div>
            )}
          </div>

          {mailControl}

          <button onClick={handleLogout}
            className="bg-transparent border-0 text-[#9a9a9a] cursor-pointer text-[0.85rem] p-0">
            {t('common.logout')}
          </button>
        </div>

        {/* Mobile: Post-Knopf und Menü */}
        <div className="xl:hidden flex items-center gap-2">
          {mailControl}
          <button
            className="bg-transparent border-0 text-[#888] cursor-pointer text-[1.4rem] leading-none w-10 h-9 flex items-center justify-center -mr-2"
            onClick={() => { setMenuOpen(v => !v); setShowOutbox(false) }}
            aria-label={t('nav.menu')} aria-expanded={menuOpen}>
            {menuOpen ? '✕' : '☰'}
          </button>
        </div>
      </div>

      {/* Mobile menu: legt sich über die Seite, scrollt bei langer Liste selbst; Tippen daneben schließt es */}
      {menuOpen && <div className="xl:hidden fixed inset-0 z-[1] bg-black/60" onClick={() => setMenuOpen(false)} />}
      {menuOpen && (
        <div className="xl:hidden absolute left-0 right-0 top-full z-[2] max-h-[calc(100dvh-3rem)] overflow-y-auto overscroll-contain
          border-t border-b border-[#2a2a2a] bg-[color:var(--at-nav-bg,#0d0d0d)] px-3 py-3 flex flex-col gap-0.5 shadow-xl">
          {isOrgaOnly ? (
            <>
              {canDashboard && <NavLink to="/admin" end className={mobileLinkCls}>{t('common.dashboard')}</NavLink>}
              {limitedLinks.map(l => <NavLink key={l.to} to={l.to} className={mobileLinkCls}>{l.label}</NavLink>)}
            </>
          ) : isCheckInOnly && !access.hasEventArea ? (
            <NavLink to="/admin/checkin" className={mobileLinkCls}>{t('adminNav.checkIn')}</NavLink>
          ) : (
            <>
              {!noDashboard && <NavLink to="/admin" end className={mobileLinkCls}>{t('common.dashboard')}</NavLink>}
              <NavLink to="/admin/events" className={mobileLinkCls}>{t('adminNav.events')}</NavLink>
              <NavLink to="/admin/tickets" className={mobileLinkCls}>{t('adminNav.ticketQuota')}</NavLink>
              <NavLink to="/admin/checkin" className={mobileLinkCls}>{t('adminNav.checkIn')}</NavLink>
              <NavLink to="/admin/distribution" className={mobileLinkCls}>{t('adminNav.playerDistribution')}</NavLink>
              <NavLink to="/admin/druckvorlagen" className={mobileLinkCls}>{t('adminNav.printTemplates')}</NavLink>
              <NavLink to="/admin/galleries" className={mobileLinkCls}>{t('adminNav.galleries')}</NavLink>
              {canAccessOrga && <NavLink to="/admin/orga" className={mobileLinkCls}>{t('adminNav.orga')}</NavLink>}
              {addonNav.map(i => (
                <AddonDockLink key={`${i.addon}:${i.id}`} item={i} className={mobileLinkCls}>{addonText(i.label)}</AddonDockLink>
              ))}

              <div style={{ borderTop: '1px solid #222', paddingTop: 10, marginTop: 6 }}>
                <p className="text-[#8f8f8f] text-xs mb-1 px-3 uppercase tracking-wider">{t('adminNav.settings')}</p>
                <div className="flex flex-col gap-0.5">
                  <NavLink to="/admin/mediathek" className={mobileLinkCls}>{t('adminNav.mediaLibrary')}</NavLink>
                  <NavLink to="/admin/downloads" className={mobileLinkCls}>{t('adminNav.downloads')}</NavLink>
                  <NavLink to="/admin/users" className={mobileLinkCls}>{t('adminNav.users')}</NavLink>
                  <NavLink to="/admin/locations" className={mobileLinkCls}>{t('adminNav.locations')}</NavLink>
                  <NavLink to="/admin/location-reports" className={state => `${mobileLinkCls(state)} pl-7`}>↳ {t('adminNav.locationReports')}</NavLink>
                  {addonLocations.map(i => (
                    <AddonDockLink key={`${i.addon}:${i.id}`} item={i}
                      className={state => `${mobileLinkCls(state)} pl-7`}>↳ {addonText(i.label)}</AddonDockLink>
                  ))}
                  <NavLink to="/admin/pages" className={mobileLinkCls}>{t('adminNav.pages')}</NavLink>
                  {addonSettings.map(i => (
                    <AddonDockLink key={`${i.addon}:${i.id}`} item={i} className={mobileLinkCls}>{addonText(i.label)}</AddonDockLink>
                  ))}
                  {canInfomails && <NavLink to="/admin/infomails" className={mobileLinkCls}>{t('adminNav.infomailDesigner')}</NavLink>}
                  <NavLink to="/admin/settings" className={mobileLinkCls}>{t('adminNav.configuration')}</NavLink>
                  <NavLink to="/admin/addons" className={mobileLinkCls}>{t('adminNav.addons')}</NavLink>
                </div>
              </div>
            </>
          )}

          <div style={{ borderTop: '1px solid #222', paddingTop: 10, marginTop: 6 }} className="flex flex-col gap-1 items-start px-3">
            <span className="text-[#8f8f8f] text-sm py-1">{user?.firstName} {user?.lastName}</span>
            <Link to="/" className="text-[#777] text-sm py-2">← {t('common.backToSite')}</Link>
            {languageSwitcherEnabled && <div className="py-1"><LanguageSwitcher dark /></div>}
            <button onClick={handleLogout}
              className="bg-transparent border-0 text-[#888] cursor-pointer text-sm py-2 px-0 text-left">
              {t('common.logout')}
            </button>
          </div>
        </div>
      )}
    </nav>
  )
}
