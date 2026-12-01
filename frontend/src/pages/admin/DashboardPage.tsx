import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { ADMIN_ROLES, useAuth } from '../../context/AuthContext'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import { EventRight, TICKET_LIST_RIGHTS, useEventAccess, useGlobalRoles } from '../../hooks/useEventAccess'
import MaintenanceModeControl from './MaintenanceModeControl'
import { AddonDockLink, useAddonSlot, useAddonText } from '../../hooks/useAddonDock'
import { useIsMobile } from '../../hooks/useIsMobile'
import MaterialIcon, { isMaterialIcon, type MaterialIconName } from '../../components/MaterialIcon'
import LicenseDashboardTile from '../../components/LicenseDashboardTile'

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

const TILE_ICON_SIZE = 34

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
  Pending: 'var(--acf-ffaa88,#ffaa88)', Confirmed: 'var(--acf-88aaff,#88aaff)', Waitlisted: 'var(--acf-ffff88,#ffff88)',
  Paid: 'var(--acf-88ff88,#88ff88)', PartialPayment: 'var(--acf-aaffaa,#aaffaa)', Cancelled: 'var(--acf-ff6666,#ff6666)', Transferred: 'var(--acf-aaaaaa,#aaaaaa)', Rejected: 'var(--acf-ff8888,#ff8888)',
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
  const addonTiles = hasAdminArea ? dockTiles : []

  const maxActivity = Math.max(
    1,
    ...(dash?.activity.map(d => d.registrations + d.applications) ?? []),
  )

  // Handy: vier Spalten, Daten-Kacheln über die ganze Breite
  const gridColumns = isMobile ? 4 : GRID_COLUMNS

  function renderWidget(widget: GridWidget) {
    const meta = TILE_META[widget.key]
    const tileText = t(`admin.dashboard.tiles.${widget.key}`, { returnObjects: true }) as { label: string; desc: string } | undefined
    const itemStyle = {
      ...surfaceStyle,
      gridColumn: `span ${Math.min(widget.w, gridColumns)}`,
      gridRow: `span ${widget.h}`,
    }

    if (meta && tileText) {
      return (
        <Link key={widget.key} to={meta.to} title={tileText.desc}
          className="flex flex-col items-center justify-center gap-2 rounded-2xl p-2 no-underline"
          style={itemStyle}>
          <MaterialIcon name={meta.icon} size={TILE_ICON_SIZE} />
          <span className="text-[0.76rem] text-center font-medium leading-tight" style={{ color: 'var(--at-text)' }}>
            {tileText.label}
          </span>
        </Link>
      )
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
                : pct >= 90 ? 'var(--ac-e06060,#e06060)'
                : pct >= 70 ? 'var(--ac-e0a040,#e0a040)'
                : 'var(--ac-60c060,#60c060)'
              return (
                <div key={ev.id}>
                  <div className="flex justify-between items-baseline mb-1">
                    <Link to={`/admin/tickets/${ev.slug}`}
                      className="text-[0.88rem] font-medium no-underline hover:underline"
                      style={{ color: 'var(--at-text)' }}>
                      {ev.title}
                    </Link>
                    <span className="text-[0.78rem] shrink-0 ml-2" style={mutedColor}>
                      {ev.activeCount}{ev.totalCapacity > 0 ? ` / ${ev.totalCapacity}` : ''} {t('admin.dashboard.seats')}
                    </span>
                  </div>
                  {pct !== null ? (
                    <div className="h-[5px] rounded-full overflow-hidden mb-2" style={{ background: 'var(--at-border)' }}>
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
                          const c = STATUS_COLOR[status] ?? 'var(--acf-aaaaaa,#aaaaaa)'
                          return (
                            <span key={status} style={{
                              padding: '0.1rem 0.45rem', borderRadius: 10, fontSize: '0.72rem', fontWeight: 600,
                              background: `color-mix(in srgb, ${c} 13%, transparent)`, color: c, border: `1px solid color-mix(in srgb, ${c} 27%, transparent)`,
                            }}>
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
                  <div className="flex-1 h-[18px] rounded overflow-hidden relative"
                    style={{ background: 'var(--at-border)' }}>
                    {day.registrations > 0 && (
                      <div className="absolute top-0 left-0 h-full"
                        style={{ width: `${Math.round((day.registrations / maxActivity) * 100)}%`, background: '#4488cc' }} />
                    )}
                    {day.applications > 0 && (
                      <div className="absolute top-0 h-full"
                        style={{
                          left: `${Math.round((day.registrations / maxActivity) * 100)}%`,
                          width: `${Math.round((day.applications / maxActivity) * 100)}%`,
                          background: '#9944cc',
                        }} />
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
                <span className="inline-block w-3 h-3 rounded-sm" style={{ background: '#4488cc' }} />
                {t('admin.dashboard.registrations')}
              </span>
              <span className="flex items-center gap-1.5 text-[0.75rem]" style={mutedColor}>
                <span className="inline-block w-3 h-3 rounded-sm" style={{ background: '#9944cc' }} />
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
        <div className="mb-6 rounded-lg px-4 py-3 text-sm flex flex-wrap items-center gap-x-3 gap-y-1" data-legal-warning
          style={{ background: 'color-mix(in srgb, #d9822b 14%, var(--color-surface))', border: '1px solid color-mix(in srgb, #d9822b 55%, var(--color-border))', color: 'var(--color-content)' }}>
          <span>{t('admin.dashboard.legalWarning')}</span>
          <Link to="/admin/settings/legal" className="underline font-semibold" style={{ color: 'var(--color-content)' }}>{t('admin.dashboard.legalWarningLink')}</Link>
        </div>
      )}

      <div className="grid gap-4 mb-6" style={{ gridTemplateColumns: `repeat(${gridColumns}, minmax(0, 1fr))`, gridAutoRows: isMobile ? '92px' : GRID_ROW_HEIGHT }}>
        {navWidgets.map(renderWidget)}
        {addonTiles.map(i => (
          <AddonDockLink key={`${i.addon}:${i.id}`} item={i} title={addonText(i.description) || addonText(i.label)}
            className="flex flex-col items-center justify-center gap-2 rounded-2xl p-2 no-underline"
            style={{ ...surfaceStyle, gridColumn: 'span 1', gridRow: 'span 1' }}>
            <MaterialIcon name={addonIcon(i.icon)} size={TILE_ICON_SIZE} />
            <span className="text-[0.76rem] text-center font-medium leading-tight" style={{ color: 'var(--at-text)' }}>
              {addonText(i.label)}
            </span>
          </AddonDockLink>
        ))}
      </div>

      {(hasAdminArea || access.hasAny(EventRight.View)) && <>
        <div className="grid gap-4 mb-6" style={{ gridTemplateColumns: `repeat(${gridColumns}, minmax(0, 1fr))`, gridAutoRows: isMobile ? '92px' : GRID_ROW_HEIGHT }}>
          {DATA_WIDGETS.map(renderWidget)}
        </div>

        <MaintenanceModeControl />
      </>}
    </div>
  )
}
