import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../api/client'

interface OutboxItem {
  id: string
  to: string
  subject: string
  label: string
  registrationId: string | null
  createdAt: string
  // Unclear = Versand unterbrochen, ob die Mail ankam, ist unbekannt
  status: 'Pending' | 'Failed' | 'Unclear'
  error: string | null
}

interface OutboxCount {
  count: number
  failed: number
}

// Ein Aufruf verschickt nur einen Stapel; stopped = Mailserver nicht nutzbar, der Rest wartet weiter
interface BatchResult {
  sent: number
  failed: number
  remaining: number
  stopped: boolean
  error: string | null
}

export type SendProgress = Pick<BatchResult, 'sent' | 'failed' | 'remaining' | 'error'>

export function useEmailOutboxCount(enabled = true) {
  return useQuery<OutboxCount>({
    enabled,
    queryKey: ['email-outbox-count'],
    queryFn: () =>
      apiClient.get<OutboxCount>('/admin/email-outbox/count').then(r => r.data),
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

function useOutboxRefresh() {
  const qc = useQueryClient()
  return () => {
    qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    qc.invalidateQueries({ queryKey: ['email-outbox'] })
  }
}

/** Alle wartenden Mails verschicken, Stapel für Stapel (der Server begrenzt die Dauer je Aufruf). */
export function useSendAllEmails() {
  const refresh = useOutboxRefresh()
  return useMutation<void, Error, (progress: SendProgress) => void>({
    mutationFn: async onProgress => {
      const total: SendProgress = { sent: 0, failed: 0, remaining: 0, error: null }
      for (;;) {
        const { data } = await apiClient.post<BatchResult>('/admin/email-outbox/dispatches')
        total.sent += data.sent
        total.failed += data.failed
        total.remaining = data.remaining
        total.error = data.error
        onProgress({ ...total })
        // Fehlgeschlagene kommen nicht wieder. Ohne Fortschritt (es verschickt gerade jemand anderes) nicht weiter nachfragen.
        if (!data.remaining || data.stopped || data.sent + data.failed === 0) return
      }
    },
    onSettled: refresh,
  })
}

/** Fehlgeschlagene Mails wieder einreihen: eine (auch unterbrochene) oder ohne id alle fehlgeschlagenen. */
export function useRequeueEmails() {
  const refresh = useOutboxRefresh()
  return useMutation<void, Error, string | undefined>({
    mutationFn: id => apiClient.post('/admin/email-outbox/requeue', null, { params: { id } }).then(() => {}),
    onSettled: refresh,
  })
}

export function useRemoveOutboxItem() {
  const refresh = useOutboxRefresh()
  return useMutation<void, Error, string>({
    mutationFn: (id: string) => apiClient.delete(`/admin/email-outbox/${id}`).then(() => {}),
    onSettled: refresh,
  })
}
