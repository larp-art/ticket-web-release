import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../api/client'

export function useEventTickets(slug: string) {
  return useQuery({
    queryKey: ['event-tickets', slug],
    queryFn: () => apiClient.get(`/events/${slug}/registrations`).then(r => r.data),
    enabled: !!slug,
  })
}

export function useUpdateTicketStatus(slug: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, status, transferNote }: { id: string; status: string; transferNote?: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/status`, { status, transferNote }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })
}

export function useSendStatusEmail(slug: string) {
  return useMutation({
    mutationFn: (id: string) =>
      apiClient.post(`/events/${slug}/registrations/${id}/send-status-email`, {}),
  })
}

export function useUpdatePaidAmount(slug: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, paidAmount }: { id: string; paidAmount: number | null }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/paid-amount`, { paidAmount }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })
}

export function useUpdateAssignedRoom(slug: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, assignedRoom }: { id: string; assignedRoom: string | null }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/assigned-room`, { assignedRoom }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })
}
