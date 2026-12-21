import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import Modal from '../../components/ui/Modal'
import { uiLocale } from '../../utils/format'

interface HistoryEntry {
  changedAt: string
  byParticipant: boolean
  changedBy?: string | null
  changes: { field: string; oldValue?: string | null; newValue?: string | null }[]
}

// Verlauf der Charakterdaten eines Tickets (Teilnehmende und Orga) mit altem und neuem Wert. changedAt = offene Markierung
// "Charakter geändert"; wer schreiben darf, hakt sie hier ab. Der Verlauf bleibt.
export function CharacterHistoryModal({ slug, registrationId, name, changedAt, canWrite, onClose }: {
  slug: string
  registrationId: string
  name: string
  changedAt?: string | null
  canWrite: boolean
  onClose: () => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [error, setError] = useState<string | null>(null)
  const { data, isLoading, isError, refetch } = useQuery<HistoryEntry[]>({
    queryKey: ['character-history', slug, registrationId, changedAt],
    queryFn: () => apiClient.get<HistoryEntry[]>(`/events/${slug}/registrations/${registrationId}/character-history`).then(r => r.data),
  })
  // Abgehakt wird nur, was hier zu sehen ist: die neueste angezeigte Änderung der Person
  const newest = data?.find(e => e.byParticipant)?.changedAt

  const seen = useMutation({
    mutationFn: () => apiClient.post(`/events/${slug}/registrations/${registrationId}/character-history/seen`, { changedAt: newest }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['event-tickets', slug] }); onClose() },
    onError: (e: unknown) => {
      const status = (e as { response?: { status?: number } })?.response?.status
      setError(t(status === 409 ? 'admin.characterHistory.changedAgain' : 'admin.characterHistory.seenFailed'))
      if (status === 409) void refetch()
    },
  })

  const value = (field: string, v?: string | null) =>
    !v ? <em className="text-fg-muted">{t('admin.characterHistory.empty')}</em>
      : field === 'application' ? t(`admin.characterApplication.status.${v}`, { defaultValue: v }) : v

  return (
    <Modal onClose={onClose} size="lg"
      title={<>
        {t('admin.characterHistory.title')}
        <span className="block text-[0.8rem] font-normal text-fg-muted mt-0.5 [overflow-wrap:anywhere]">{name}</span>
      </>}
      footer={changedAt && canWrite ? (
        <div className="w-full flex flex-wrap items-center gap-3">
          <button onClick={() => { setError(null); seen.mutate() }} disabled={seen.isPending || !newest}
            className="px-4 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-60">
            ✓ {t('admin.characterHistory.markSeen')}
          </button>
          <span className="text-[0.78rem] text-fg-muted">{error ?? t('admin.characterHistory.markSeenHint')}</span>
        </div>
      ) : undefined}>
      <div data-testid="character-history" className="flex flex-col gap-4">
        {isLoading && <p className="text-[0.85rem] text-fg-muted">{t('admin.common.loading')}</p>}
        {isError && <p className="text-[0.85rem] text-fg-danger">{t('admin.characterHistory.loadFailed')}</p>}
        {data?.length === 0 && <p className="text-[0.85rem] text-fg-muted">{t('admin.characterHistory.none')}</p>}
        {data?.map(entry => (
          <div key={`${entry.changedAt}-${entry.changedBy ?? ''}`} data-history-entry>
            <p className="text-[0.82rem] mb-2">
              <strong>{new Date(entry.changedAt).toLocaleString(uiLocale(), { dateStyle: 'medium', timeStyle: 'short' })}</strong>
              <span className="text-fg-muted [overflow-wrap:anywhere]">
                {' · '}{entry.byParticipant ? t('admin.characterHistory.byParticipant') : t('admin.characterHistory.byStaff', { name: entry.changedBy })}
              </span>
            </p>
            <div className="flex flex-col gap-2">
              {entry.changes.map(c => (
                <div key={c.field} className="rounded border border-ac-line-soft p-3 text-[0.85rem]">
                  <p className="text-[0.75rem] text-fg-muted mb-1">{t(`admin.characterHistory.fields.${c.field}`, { defaultValue: c.field })}</p>
                  <div className="grid grid-cols-1 md:grid-cols-2 gap-x-4 gap-y-2">
                    {([['before', c.oldValue], ['after', c.newValue]] as const).map(([key, v]) => (
                      <div key={key} className="min-w-0">
                        <span className="text-[0.72rem] text-fg-muted">{t(`admin.characterHistory.${key}`)}</span>
                        <p className="whitespace-pre-wrap [overflow-wrap:anywhere]">{value(c.field, v)}</p>
                      </div>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          </div>
        ))}
      </div>
    </Modal>
  )
}
