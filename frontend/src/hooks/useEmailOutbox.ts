import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../api/client'

interface OutboxItem {
  id: string
  to: string
  subject: string
  label: string
  registrationId: string | null
  createdAt: string
}

interface SendResult {
  sent: number
  failed: number
}

export function useEmailOutboxCount(enabled = true) {
  return useQuery<number>({
    enabled,
    queryKey: ['email-outbox-count'],
    queryFn: () =>
      apiClient.get<{ count: number }>('/admin/email-outbox/count').then(r => r.data.count),
    refetchInterval: 20_000,
    staleTime: 10_000,
  })
}

export function useEmailOutbox() {
  return useQuery<OutboxItem[]>({
    queryKey: ['email-outbox'],
    queryFn: () => apiClient.get<OutboxItem[]>('/admin/email-outbox').then(r => r.data),
  })
}

export function useSendAllEmails() {
  const qc = useQueryClient()
  return useMutation<SendResult>({
    mutationFn: () => apiClient.post<SendResult>('/admin/email-outbox/dispatches').then(r => r.data),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      qc.invalidateQueries({ queryKey: ['email-outbox'] })
    },
  })
}

export function useRemoveOutboxItem() {
  const qc = useQueryClient()
  return useMutation<void, Error, string>({
    mutationFn: (id: string) => apiClient.delete(`/admin/email-outbox/${id}`).then(() => {}),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      qc.invalidateQueries({ queryKey: ['email-outbox'] })
    },
  })
}
