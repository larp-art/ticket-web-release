import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'

export interface TicketEventSummary {
  id: string
  title: string
  slug: string
  startDate: string
  endDate: string
  counts: { status: string; count: number }[]
}

export const ACTIVE_REGISTRATION_STATUSES = new Set([
  'Pending', 'Confirmed', 'Waitlisted', 'Paid', 'PartialPayment',
])

export function useTicketManagementEvents() {
  return useQuery<TicketEventSummary[]>({
    queryKey: ['ticket-admin-events'],
    queryFn: () => apiClient.get<TicketEventSummary[]>('/admin/ticket-management/events').then(r => r.data),
  })
}

export function countActiveRegistrations(ev: TicketEventSummary): number {
  return ev.counts
    .filter(c => ACTIVE_REGISTRATION_STATUSES.has(c.status))
    .reduce((s, c) => s + c.count, 0)
}
