import { useEffect, useState } from 'react'
import { createPortal } from 'react-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { closeInfoModal } from '../../components/admin/InfoModal'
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

  useEffect(() => {
    closeInfoModal()
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const value = (field: string, v?: string | null) =>
    !v ? <em className="text-[color:var(--acf-777777,#777777)]">{t('admin.characterHistory.empty')}</em>
      : field === 'application' ? t(`admin.characterApplication.status.${v}`, { defaultValue: v }) : v

  return createPortal(
    <div className="fixed inset-0 z-[1000] flex items-center justify-center p-4" style={{ background: 'rgba(0,0,0,0.6)' }} onClick={onClose}>
      <div role="dialog" aria-modal="true" aria-label={t('admin.characterHistory.title')} data-testid="character-history"
        className="w-full max-w-[760px] max-h-[90vh] flex flex-col rounded-lg border border-[color:var(--ac-333333,#333333)]"
        style={{ background: 'var(--ac-141414,#141414)', color: 'var(--acf-e0dcd4,#e0dcd4)' }} onClick={e => e.stopPropagation()}>
        <div className="flex items-start gap-3 px-4 py-3 border-b border-[color:var(--ac-2a2a2a,#2a2a2a)]">
          <div className="flex-1 min-w-0">
            <p className="font-semibold">{t('admin.characterHistory.title')}</p>
            <p className="text-[0.8rem] text-[color:var(--acf-888888,#888888)] mt-0.5 [overflow-wrap:anywhere]">{name}</p>
          </div>
          <button onClick={onClose} aria-label={t('admin.eventTickets.close')}
            className="text-[color:var(--acf-aaaaaa,#aaaaaa)] bg-transparent border-0 cursor-pointer text-lg leading-none px-1">✕</button>
        </div>

        <div className="p-4 overflow-auto flex flex-col gap-4">
          {isLoading && <p className="text-[0.85rem] text-[color:var(--acf-777777,#777777)]">{t('admin.common.loading')}</p>}
          {isError && <p className="text-[0.85rem] text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.characterHistory.loadFailed')}</p>}
          {data?.length === 0 && <p className="text-[0.85rem] text-[color:var(--acf-777777,#777777)]">{t('admin.characterHistory.none')}</p>}
          {data?.map(entry => (
            <div key={`${entry.changedAt}-${entry.changedBy ?? ''}`} data-history-entry>
              <p className="text-[0.82rem] mb-2">
                <strong>{new Date(entry.changedAt).toLocaleString(uiLocale(), { dateStyle: 'medium', timeStyle: 'short' })}</strong>
                <span className="text-[color:var(--acf-888888,#888888)] [overflow-wrap:anywhere]">
                  {' · '}{entry.byParticipant ? t('admin.characterHistory.byParticipant') : t('admin.characterHistory.byStaff', { name: entry.changedBy })}
                </span>
              </p>
              <div className="flex flex-col gap-2">
                {entry.changes.map(c => (
                  <div key={c.field} className="rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] p-3 text-[0.85rem]">
                    <p className="text-[0.75rem] text-[color:var(--acf-888888,#888888)] mb-1">{t(`admin.characterHistory.fields.${c.field}`, { defaultValue: c.field })}</p>
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-x-4 gap-y-2">
                      {([['before', c.oldValue], ['after', c.newValue]] as const).map(([key, v]) => (
                        <div key={key} className="min-w-0">
                          <span className="text-[0.72rem] text-[color:var(--acf-777777,#777777)]">{t(`admin.characterHistory.${key}`)}</span>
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

        {changedAt && canWrite && (
          <div className="flex flex-wrap items-center gap-3 px-4 py-3 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)]">
            <button onClick={() => { setError(null); seen.mutate() }} disabled={seen.isPending || !newest}
              className="px-4 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-60">
              ✓ {t('admin.characterHistory.markSeen')}
            </button>
            <span className="text-[0.78rem] text-[color:var(--acf-888888,#888888)]">{error ?? t('admin.characterHistory.markSeenHint')}</span>
          </div>
        )}
      </div>
    </div>,
    document.body,
  )
}
