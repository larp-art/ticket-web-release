import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import type { AdminEventListItem } from '../types/event'

// Einziger Cache für GET /admin/events: Alle Seiten, die die Liste brauchen (Veranstaltungen, Infomails, Zahlungsdaten,
// Location-Berichte), lesen über diesen Hook. Wer Veranstaltungen ändert, invalidiert ADMIN_EVENTS_KEY und erwischt damit alle.
export const ADMIN_EVENTS_KEY = ['admin-events'] as const

export function useAdminEvents({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery<AdminEventListItem[]>({
    queryKey: ADMIN_EVENTS_KEY,
    queryFn: () => apiClient.get<AdminEventListItem[]>('/admin/events').then(r => r.data),
    enabled,
  })
}
