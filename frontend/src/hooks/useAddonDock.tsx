import type { CSSProperties, ReactNode } from 'react'
import { Link, NavLink } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import { useAuth } from '../context/AuthContext'
import { useContentText } from '../i18n/content'
import { localize } from '../utils/localize'

// Andockpunkte der Plugin-Addons (GET /api/plugins/dock, siehe AddonDockController und docs/addon-plugins.md "Andockpunkte"):
// Menüeinträge und Dashboard-Kacheln, die ein Addon in seiner addon.json anmeldet. Wo sie erscheinen und ob sie aus dem Backend als
// eigene Seite oder unter dem Backend-Menü öffnen, legt der Admin unter Einstellungen → Addons fest. Der Kern kennt dabei kein Addon
// beim Namen.

/** Stellen dieses Hosts, in der Reihenfolge der Einstellungsseite (wie AddonSlots.All im Backend). */
export const ADDON_SLOTS = ['admin.nav', 'admin.settings', 'admin.settings.locations', 'admin.distribution.plan', 'admin.dashboard', 'orga.dashboard', 'site.nav'] as const
export type AddonSlot = typeof ADDON_SLOTS[number]

/** "page": eigene Seite ohne Backend-Menü; "embedded": unter dem Backend-Menü (Seite /admin/addons/open/…). */
export type AddonDisplay = 'page' | 'embedded'

/** Text eines Addons: Deutsch, optional Englisch. */
export interface AddonText { de: string; en?: string | null }

export interface AddonDockItem {
  addon: string
  id: string
  type: 'menu' | 'tile'
  slot: AddonSlot
  label: AddonText
  description?: AddonText | null
  icon?: string | null
  path: string
  display: AddonDisplay
}

export function useAddonDock() {
  const { token } = useAuth()
  return useQuery({
    queryKey: ['addon-dock'],
    queryFn: () => apiClient.get<AddonDockItem[]>('/plugins/dock').then(r => r.data),
    enabled: !!token,
    staleTime: 5 * 60_000,
    retry: false,
  })
}

/** Einträge einer Stelle, in der Reihenfolge der Addons. */
export function useAddonSlot(slot: AddonSlot): AddonDockItem[] {
  const { data } = useAddonDock()
  return (data ?? []).filter(i => i.slot === slot)
}

/** Text in der Sprache der Oberfläche: Addons liefern Deutsch und wahlweise Englisch mit, alles Weitere regelt localize(). */
export function useAddonText() {
  const { i18n } = useTranslation()
  useContentText() // neu zeichnen, sobald Inhaltsübersetzungen eintreffen
  return (text?: AddonText | null) => (!text ? '' : localize(i18n.language || 'de', text.de, text.en) ?? text.de)
}

/** Seiten des Admin-Bereichs bleiben in dieser App; alles andere (Addon-Oberflächen unter /api/…/app/ usw.) ist ein Seitenwechsel. */
export const isAdminRoute = (path: string) => path === '/admin' || path.startsWith('/admin/')

/**
 * Ziel eines Eintrags an einer Stelle mit Zusammenhang (z. B. admin.distribution.plan im Zeltplatz-Zeichner): Platzhalter {name}
 * im Pfad werden ersetzt, übrige Angaben als Query angehängt. Solche Einträge öffnen immer als eigene Seite.
 */
export function addonContextPath(item: AddonDockItem, values: Record<string, string>, query: Record<string, string | null | undefined> = {}): string {
  const path = item.path.replace(/\{(\w+)\}/g, (all, name: string) => name in values ? encodeURIComponent(values[name]) : all)
  const extra = Object.entries(query).filter((e): e is [string, string] => !!e[1]).map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(v)}`).join('&')
  return extra ? `${path}${path.includes('?') ? '&' : '?'}${extra}` : path
}

/** Seite, die eine Addon-Oberfläche unter dem Backend-Menü zeigt (AddonEmbedPage). */
export const addonEmbedRoute = (addon: string, id: string) => `/admin/addons/open/${encodeURIComponent(addon)}/${encodeURIComponent(id)}`

/**
 * Ziel eines Eintrags: Im Backend (Menü, Dashboard) mit Darstellung "embedded" die Seite unter dem Backend-Menü, sonst das Ziel
 * selbst. Auf der Webseite gibt es kein Backend-Menü — dort öffnet der Eintrag immer als eigene Seite.
 */
export function addonHref(item: AddonDockItem): string {
  const embedded = item.display === 'embedded' && !item.slot.startsWith('site.') && !isAdminRoute(item.path)
  return embedded ? addonEmbedRoute(item.addon, item.id) : item.path
}

/** Link auf das Ziel eines Eintrags — NavLink (mit Aktiv-Zustand) innerhalb des Admin-Bereichs, sonst ein normaler Link. */
export function AddonDockLink({ item, className, style, title, children }: {
  item: AddonDockItem
  className: string | ((state: { isActive: boolean }) => string)
  style?: CSSProperties
  title?: string
  children: ReactNode
}) {
  const href = addonHref(item)
  if (isAdminRoute(href))
    return typeof className === 'function'
      ? <NavLink to={href} className={className} style={style} title={title}>{children}</NavLink>
      : <Link to={href} className={className} style={style} title={title}>{children}</Link>
  const cls = typeof className === 'function' ? className({ isActive: false }) : className
  return <a href={href} className={cls} style={style} title={title}>{children}</a>
}
