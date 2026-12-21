import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { ADMIN_ROLES, useAuth } from '../../context/AuthContext'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import { EventRight, TICKET_LIST_RIGHTS, useEventAccess, useGlobalRoles } from '../../hooks/useEventAccess'
import MaintenanceModeControl from './MaintenanceModeControl'
import { AddonDockLink, useAddonSlot, useAddonText } from '../../hooks/useAddonDock'
import { WEBMAIL_ADDON, useWebmailInbox } from '../../hooks/useWebmailInbox'
import { useIsMobile } from '../../hooks/useIsMobile'
import { isMaterialIcon, type MaterialIconName } from '../../components/MaterialIcon'
import LicenseDashboardTile from '../../components/LicenseDashboardTile'
import DashboardTileGrid, { type DashboardTile } from './DashboardTileGrid'

interface TileMeta { to: string; icon: MaterialIconName }

// Einfarbige Material Symbols statt Emojis (Farbe = Textfarbe der Kachel)
const TILE_META: Record<string, TileMeta> = {
  events: { to: '/admin/events', icon: 'castle' },
  tickets: { to: '/admin/tickets', icon: 'confirmation_number' },
  pages: { to: '/admin/pages', icon: 'language' },
  users: { to: '/admin/users', icon: 'group' },
  roles: { to: '/admin/roles', icon: 'admin_panel_settings' },
  locations: { to: '/admin/locations', icon: 'location_on' },
  infomails: { to: '/admin/infomails', icon: 'mail' },
  orga: { to: '/admin/orga', icon: 'folder_shared' },
}

// Addons bringen ihr Icon als Emoji mit (addon.json "icon"): bekannte in Material Symbols übersetzen, sonst das Puzzleteil
const ADDON_ICONS: Record<string, MaterialIconName> = {
  '🏰': 'castle', '✅': 'task_alt', '🔁': 'sync', '🗺️': 'map', '🗺': 'map', '📍': 'location_on', '🏆': 'trophy',
  '✉️': 'mail', '✉': 'mail', '🎰': 'casino', '🏦': 'account_balance', '🔳': 'qr_code_2', '🧩': 'extension',
}
const addonIcon = (icon?: string | null): MaterialIconName =>
  isMaterialIcon(icon) ? icon : (icon && ADDON_ICONS[icon]) || 'extension'

// Kacheln der Addons kommen aus dem Andockpunkt "admin.dashboard" (addon.json des Addons bzw. die Standard-Anzeige des Hosts für
// Addons ohne addon.json, siehe AddonDocks.Legacy) — ein-/ausschalten unter Einstellungen → Addons.

interface GridWidget { key: string; w: number; h: number }

const GRID_COLUMNS = 8
const GRID_ROW_HEIGHT = '110px'

const NAV_WIDGETS: GridWidget[] = [
  { key: 'events', w: 1, h: 1 },
  { key: 'tickets', w: 1, h: 1 },
  { key: 'pages', w: 1, h: 1 },
  { key: 'users', w: 1, h: 1 },
  { key: 'roles', w: 1, h: 1 },
  { key: 'locations', w: 1, h: 1 },
  { key: 'infomails', w: 1, h: 1 },
]

const DATA_WIDGETS: GridWidget[] = [
  { key: 'utilization', w: 4, h: 3 },
  { key: 'activity', w: 4, h: 3 },
]

const surfaceStyle = {
  background: 'var(--at-surface)',
  border: '1px solid var(--at-border)',
  color: 'var(--at-text)',
}

const mutedColor = { color: 'var(--at-muted)' }

const STATUS_COLOR: Record<string, string> = {
  Pending: 'var(--ac-fg-attention)', Confirmed: 'var(--ac-fg-info)', Waitlisted: 'var(--ac-fg-highlight)',
  Paid: 'var(--ac-fg-success-bright)', PartialPayment: 'var(--ac-fg-success-bright)', Cancelled: 'var(--ac-fg-danger-strong)', Transferred: 'var(--ac-fg-soft)', Rejected: 'var(--ac-fg-danger)',
}

interface UtilizationEntry {
  id: string
  title: string
  slug: string
  isPublished: boolean
  totalCapacity: number
  activeCount: number
  byStatus: Record<string, number>
}

interface ActivityEntry {
  date: string
  label: string
  registrations: number
  applications: number
}

interface DashboardData {
  utilization: UtilizationEntry[]
  activity: ActivityEntry[]
}

export default function DashboardPage() {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const { user } = useAuth()
  const { data: perms } = useMyPermissions()
  // Feste Admin-Rollen sehen alle Kacheln und die Auswertungen; eigene Rollen mit "Dashboard sehen" nur, wofür sie Rechte haben
  const globalRoles = useGlobalRoles()
  const access = useEventAccess()
  const hasAdminArea = globalRoles.some(r => ADMIN_ROLES.includes(r) && r !== 'CheckIn')
  // Admins: Hinweis, solange Impressum oder Datenschutzerklärung fehlen bzw. nicht veröffentlicht sind (Einstellungen → Rechtliches)
  const isAdminRole = (user?.roles ?? []).includes('Admin')
  const { data: legalStatus } = useQuery({
    queryKey: ['legal-admin'],
    queryFn: () => apiClient.get<{ imprint: { status: string }; privacy: { status: string } }>('/settings/legal/admin').then(r => r.data),
    enabled: isAdminRole,
    staleTime: 60_000,
  })
  const legalMissing = !!legalStatus && [legalStatus.imprint.status, legalStatus.privacy.status].some(s => s === 'missing' || s === 'unpublished')
  const navWidgets = NAV_WIDGETS
    .filter(w => w.key !== 'infomails' || perms?.canManageInfomails)
    .filter(w => hasAdminArea || w.key === 'infomails' || (w.key === 'events' && access.hasEventArea)
      || (w.key === 'tickets' && access.hasAny(TICKET_LIST_RIGHTS)))
    .concat(perms?.canAccessOrga ? [{ key: 'orga', w: 1, h: 1 }] : [])
  const { data: dash } = useQuery({
    queryKey: ['admin-dashboard'],
    queryFn: () => apiClient.get<DashboardData>('/admin/dashboard').then(r => r.data),
    enabled: hasAdminArea || access.hasAny(EventRight.View),
  })

  const addonText = useAddonText()
  const dockTiles = useAddonSlot('admin.dashboard')
  // Das Postfach (Webmail-Addon) gibt das Addon selbst frei — Admins und die dort gewählten Rollen, auch eigene Rollen ohne
  // Adminbereich. Seine Kachel richtet sich deshalb nach dem Zugang dort, nicht nach hasAdminArea: sonst fehlt sie Rollen mit
  // Freigabe, und Admin-Rollen ohne Freigabe landeten über die Kachel nur wieder hier. Gleiche Abfrage wie in der Admin-Leiste.
  const mailbox = useWebmailInbox()
  const addonTiles = dockTiles.filter(i => i.addon === WEBMAIL_ADDON ? mailbox.available : hasAdminArea)

  // Kleine Kacheln (feste Bereiche und Addons) im Raster, vom Admin anzuordnen und einzufärben — siehe DashboardTileGrid
  const gridTiles: DashboardTile[] = [
    ...navWidgets.flatMap(w => {
      const meta = TILE_META[w.key]
      const text = t(`admin.dashboard.tiles.${w.key}`, { returnObjects: true }) as { label: string; desc: string } | undefined
      if (!meta || !text) return []
      return [{
        key: w.key, label: text.label, title: text.desc, icon: meta.icon,
        link: ({ className, style, title, children }) => <Link to={meta.to} title={title} className={className} style={style}>{children}</Link>,
      } satisfies DashboardTile]
    }),
    ...addonTiles.map(i => ({
      key: `addon:${i.addon}:${i.id}`, label: addonText(i.label), title: addonText(i.description) || addonText(i.label), icon: addonIcon(i.icon),
      link: ({ className, style, title, children }) => <AddonDockLink item={i} title={title} className={className} style={style}>{children}</AddonDockLink>,
    } satisfies DashboardTile)),
  ]

  const maxActivity = Math.max(
    1,
    ...(dash?.activity.map(d => d.registrations + d.applications) ?? []),
  )

  // Handy: vier Spalten, Daten-Kacheln über die ganze Breite
  const gridColumns = isMobile ? 4 : GRID_COLUMNS

  // Auswertungen (Auslastung, Aktivität) — die kleinen Kacheln stehen im Raster darüber (DashboardTileGrid)
  function renderWidget(widget: GridWidget) {
    const itemStyle = {
      ...surfaceStyle,
      gridColumn: `span ${Math.min(widget.w, gridColumns)}`,
      gridRow: `span ${widget.h}`,
    }

    if (widget.key === 'utilization') {
      return (
        <div key={widget.key} className="rounded-lg p-5 overflow-y-auto" style={itemStyle}>
          <h2 className="text-[0.85rem] uppercase tracking-wide mb-4" style={mutedColor}>
            {t('admin.dashboard.utilizationTitle')}
          </h2>
          {!dash?.utilization.length && (
            <p className="text-sm" style={mutedColor}>{t('admin.dashboard.noEvents')}</p>
          )}
          <div className="flex flex-col gap-3">
            {dash?.utilization.map(ev => {
              const pct = ev.totalCapacity > 0
                ? Math.min(100, Math.round((ev.activeCount / ev.totalCapacity) * 100))
                : null
              const barColor = pct == null ? 'var(--at-muted)'
                : pct >= 90 ? 'var(--ac-danger-solid)'
                : pct >= 70 ? 'var(--ac-warning-solid)'
                : 'var(--ac-success-solid)'
              return (
                <div key={ev.id}>
                  <div className="flex justify-between items-baseline mb-1">
                    <Link to={`/admin/tickets/${ev.slug}`}
                      className="text-[0.88rem] font-medium no-underline hover:underline text-at-text">
                      {ev.title}
                    </Link>
                    <span className="text-[0.78rem] shrink-0 ml-2" style={mutedColor}>
                      {ev.activeCount}{ev.totalCapacity > 0 ? ` / ${ev.totalCapacity}` : ''} {t('admin.dashboard.seats')}
                    </span>
                  </div>
                  {pct !== null ? (
                    <div className="h-[5px] rounded-full overflow-hidden mb-2 bg-at-border">
                      <div className="h-full rounded-full transition-all" style={{ width: `${pct}%`, background: barColor }} />
                    </div>
                  ) : (
                    <p className="text-[0.75rem] mb-2" style={mutedColor}>{t('admin.dashboard.noQuotaDefined')}</p>
                  )}
                  {Object.keys(ev.byStatus).length > 0 && (
                    <div className="flex gap-1.5 flex-wrap">
                      {Object.entries(ev.byStatus)
                        .filter(([s]) => s !== 'Cancelled' && s !== 'Transferred')
                        .map(([status, count]) => {
                          const c = STATUS_COLOR[status] ?? 'var(--ac-fg-soft)'
                          return (
                            <span key={status} className="py-[0.1rem] px-[0.45rem] rounded-[10px] text-[length:0.72rem] font-semibold" style={{ background: `color-mix(in srgb, ${c} 13%, transparent)`, color: c, border: `1px solid color-mix(in srgb, ${c} 27%, transparent)` }}>
                              {t(`public.myBooking.status.${status}`, { defaultValue: status })}: {count}
                            </span>
                          )
                        })}
                    </div>
                  )}
                </div>
              )
            })}
          </div>
        </div>
      )
    }

    if (widget.key === 'activity') {
      return (
        <div key={widget.key} className="rounded-lg p-5 overflow-y-auto" style={itemStyle}>
          <h2 className="text-[0.85rem] uppercase tracking-wide mb-4" style={mutedColor}>
            {t('admin.dashboard.activityTitle')}
          </h2>
          {!dash?.activity.length && (
            <p className="text-sm" style={mutedColor}>{t('admin.dashboard.noData')}</p>
          )}
          <div className="flex flex-col gap-2">
            {dash?.activity.map(day => {
              const total = day.registrations + day.applications
              return (
                <div key={day.date} className="flex items-center gap-3">
                  <span className="text-[0.75rem] w-8 shrink-0 text-right" style={mutedColor}>
                    {day.label}
                  </span>
                  <div className="flex-1 h-[18px] rounded overflow-hidden relative bg-at-border">
                    {day.registrations > 0 && (
                      <div className="absolute top-0 left-0 h-full bg-[#4488cc]"
                        style={{ width: `${Math.round((day.registrations / maxActivity) * 100)}%` }} />
                    )}
                    {day.applications > 0 && (
                      <div className="absolute top-0 h-full bg-[#9944cc]"
                        style={{ left: `${Math.round((day.registrations / maxActivity) * 100)}%`, width: `${Math.round((day.applications / maxActivity) * 100)}%` }} />
                    )}
                  </div>
                  <span className="text-[0.75rem] w-5 shrink-0" style={mutedColor}>
                    {total || ''}
                  </span>
                </div>
              )
            })}
          </div>
          {dash && (
            <div className="flex gap-4 mt-4">
              <span className="flex items-center gap-1.5 text-[0.75rem]" style={mutedColor}>
                <span className="inline-block w-3 h-3 rounded-sm bg-[#4488cc]" />
                {t('admin.dashboard.registrations')}
              </span>
              <span className="flex items-center gap-1.5 text-[0.75rem]" style={mutedColor}>
                <span className="inline-block w-3 h-3 rounded-sm bg-[#9944cc]" />
                {t('admin.dashboard.applications')}
              </span>
            </div>
          )}
        </div>
      )
    }

    return null
  }

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <div className="mb-8">
        <h1>{t('admin.dashboard.title')}</h1>
      </div>

      {/* Lizenz: große Kachel nur bei Problemen (GET /api/licensing/details ist auf Admin beschränkt) */}
      {isAdminRole && <LicenseDashboardTile />}

      {legalMissing && (
        <div className="mb-6 rounded-lg px-4 py-3 text-sm flex flex-wrap items-center gap-x-3 gap-y-1 bg-[color:color-mix(in_srgb,#d9822b_14%,var(--color-surface))] border border-[color:color-mix(in_srgb,#d9822b_55%,var(--color-border))] text-[color:var(--color-content)]" data-legal-warning>
          <span>{t('admin.dashboard.legalWarning')}</span>
          <Link to="/admin/settings/legal" className="underline font-semibold text-[color:var(--color-content)]">{t('admin.dashboard.legalWarningLink')}</Link>
        </div>
      )}

      <DashboardTileGrid tiles={gridTiles} canEdit={isAdminRole} />

      {(hasAdminArea || access.hasAny(EventRight.View)) && <>
        <div className="grid gap-4 mb-6" style={{ gridTemplateColumns: `repeat(${gridColumns}, minmax(0, 1fr))`, gridAutoRows: isMobile ? '92px' : GRID_ROW_HEIGHT }}>
          {DATA_WIDGETS.map(renderWidget)}
        </div>

        <MaintenanceModeControl />
      </>}
    </div>
  )
}
