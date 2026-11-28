import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import { useAuth } from '../../context/AuthContext'

export type AreaKind = 'generic' | 'plot' | 'roles' | 'finance'
export type ItemType = 'link' | 'gdrive' | 'website' | 'planner' | 'file' | 'image' | 'text' | 'drawio'
export type WidgetMode = 'list' | 'tiles'

export interface OrgaItemSummary {
  id: string
  type: ItemType
  title: string
  url: string | null
  plannerBoardId: string | null
  fileName: string | null
  contentType: string | null
  updatedAt: string
  description: string | null
  fileSizeBytes: number | null
  sortOrder: number
  lastUsedAt: string | null
}

export interface OrgaWidget {
  id: string
  kind: AreaKind
  title: string
  description: string | null
  color: string | null
  sortOrder: number
  eventIds: string[]
  itemCount: number
  recentItems: OrgaItemSummary[]
  // nur bei kind === 'finance' (und Recht "Orga-Finanzen")
  finance?: { totals: FinanceTotals; recentEntries: { id: string; kind: 'expense' | 'income'; date: string; amount: number; description: string }[] } | null
}

export interface FinanceTotals {
  plannedIncome: number
  plannedExpense: number
  otherIncome: number
  expense: number
  registrationExpected: number
  registrationPaid: number
  actualIncome: number
  balance: number
  expectedBalance: number
}

export interface OrgaAreaDetail extends Omit<OrgaWidget, 'itemCount' | 'recentItems' | 'finance'> {
  canDelete: boolean
  items: OrgaItemSummary[]
}

export interface OrgaEvent { id: string; title: string; startDate: string }

export interface OrgaPrefs {
  eventId?: string | null
  widgets?: Record<string, { mode?: WidgetMode }>
}

export const AREA_KINDS: AreaKind[] = ['generic', 'plot', 'roles', 'finance']
export const KIND_ICON: Record<AreaKind, string> = { generic: '🗂️', plot: '📜', roles: '🎭', finance: '💶' }

export const ITEM_ICON: Record<ItemType, string> = {
  link: '🔗', gdrive: '📁', website: '🌐', planner: '🧭', file: '📄', image: '🖼️', text: '📝', drawio: '📐',
}

// Reihenfolge der "Hinzufügen"-Knöpfe je Art — Plot ist auf Texte/Boards, Rollen auf
// Charaktertexte und Bilder ausgerichtet; "upload" steht für Dateien und Bilder.
export const ADD_ORDER: Record<AreaKind, (ItemType | 'upload')[]> = {
  plot: ['text', 'drawio', 'planner', 'upload', 'gdrive', 'website', 'link'],
  roles: ['text', 'upload', 'planner', 'drawio', 'gdrive', 'link', 'website'],
  generic: ['upload', 'gdrive', 'text', 'drawio', 'planner', 'website', 'link'],
  finance: ['upload', 'gdrive', 'link', 'text'],
}

// Akzentfarben der Widgets (Schlüssel wird gespeichert).
export const AREA_COLORS: Record<string, string> = {
  blue: '#4a7dff', green: '#3fa66b', red: '#c8443c', orange: '#e08a2e',
  purple: '#8a5cd6', teal: '#2a9d9d', gray: '#7a7a7a',
}
export const accentOf = (color: string | null | undefined) => AREA_COLORS[color ?? ''] ?? AREA_COLORS.blue

export function useOrgaAccess() {
  const { token } = useAuth()
  const q = useQuery({
    queryKey: ['my-permissions'],
    queryFn: () => apiClient.get<{ canAccessOrga?: boolean; canManageOrgaFinance?: boolean }>('/permissions').then(r => r.data),
    enabled: !!token,
    staleTime: 60_000,
  })
  return { loading: !!token && q.isLoading, canAccess: !!q.data?.canAccessOrga, canFinance: !!q.data?.canManageOrgaFinance }
}

export function useOrgaEvents() {
  return useQuery({
    queryKey: ['orga-events'],
    queryFn: () => apiClient.get<OrgaEvent[]>('/orga/events').then(r => r.data),
    staleTime: 300_000,
  })
}

export function formatSize(bytes: number | null | undefined): string {
  if (bytes == null) return ''
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`
}

// Item öffnen und als "zuletzt benutzt" merken. Fenster für externe Ziele werden synchron
// geöffnet (sonst blockiert der Popup-Blocker), Dateien danach per Blob nachgeladen, weil die
// Orga-Ablage nur mit Token erreichbar ist.
export async function openItem(
  item: OrgaItemSummary,
  actions: { navigate: (to: string) => void; showImage: (item: OrgaItemSummary) => void; onUsed?: () => void },
) {
  apiClient.post(`/orga/items/${item.id}/used`).then(() => actions.onUsed?.()).catch(() => {})

  switch (item.type) {
    case 'link':
    case 'gdrive':
    case 'website':
      if (item.url) window.open(item.url, '_blank', 'noopener,noreferrer')
      return
    case 'planner':
      if (item.plannerBoardId) window.open(`/planner/board/${item.plannerBoardId}`, '_blank', 'noopener')
      return
    case 'text':
      actions.navigate(`/admin/orga/items/${item.id}`)
      return
    case 'drawio':
      actions.navigate(`/admin/orga/diagrams/${item.id}`)
      return
    case 'image':
      actions.showImage(item)
      return
    case 'file': {
      const isPdf = item.contentType === 'application/pdf'
      const win = isPdf ? window.open('', '_blank') : null
      const res = await apiClient.get(`/orga/items/${item.id}/file`, { responseType: 'blob' })
      const url = URL.createObjectURL(res.data as Blob)
      if (win) {
        win.location.href = url
      } else {
        const a = document.createElement('a')
        a.href = url; a.download = item.fileName ?? item.title; a.click()
        setTimeout(() => URL.revokeObjectURL(url), 60_000)
      }
    }
  }
}

// Bild aus der Orga-Ablage als Blob-URL (für <img>, da die Ablage ein Token braucht).
export function useOrgaImage(itemId: string | null, enabled = true) {
  return useQuery({
    queryKey: ['orga-image', itemId],
    queryFn: async () => {
      const res = await apiClient.get(`/orga/items/${itemId}/file`, { responseType: 'blob' })
      return URL.createObjectURL(res.data as Blob)
    },
    enabled: !!itemId && enabled,
    staleTime: Infinity,
    gcTime: 10 * 60_000,
  })
}

export function useMoney() {
  return (value: number | null | undefined, signed = false) => {
    if (value == null) return '—'
    const s = new Intl.NumberFormat('de-DE', { style: 'currency', currency: 'EUR' }).format(value)
    return signed && value > 0 ? `+${s}` : s
  }
}
