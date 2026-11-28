import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import CancellationPolicyEditor from '../../components/admin/CancellationPolicyEditor'
import { DEFAULT_POLICY, feeText, normalizePolicy, parsePolicy, type CancellationPolicy } from '../../utils/cancellationPolicy'
import { Radio } from './CheckInSection'

// Event-Editor, Abschnitt "Storno": Staffel aus den Zahlungsdaten übernehmen oder eine eigene für diese Veranstaltung.
// Gespeichert wird Event.cancellationPolicyJson (null = Standard).
export function EventCancellationSection({ value, onChange, canEdit, eventStart, eventHasTime }: {
  value: string | null
  onChange: (json: string | null) => void
  canEdit: boolean
  eventStart?: string | null
  eventHasTime?: boolean
}) {
  const { t, i18n } = useTranslation()
  const tc = (key: string, opts?: Record<string, unknown>) => t(`admin.cancellationPolicy.${key}`, opts)
  const own = parsePolicy(value)
  // Standard der Instanz zum Anzeigen und als Vorlage für eine eigene Staffel (ohne Recht auf Zahlungsdaten: Vorschlag)
  const { data: instance, isError } = useQuery({
    queryKey: ['cancellation-policy'],
    queryFn: () => apiClient.get<{ policy: CancellationPolicy | null }>('/settings/cancellation-policy').then(r => normalizePolicy(r.data.policy)),
    retry: false,
  })
  const set = (p: CancellationPolicy | null) => onChange(p ? JSON.stringify(p) : null)

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-col gap-1">
        <Radio checked={!own} onChange={() => set(null)} disabled={!canEdit}>{tc('useInstance')}</Radio>
        <Radio checked={!!own} onChange={() => set(instance ?? DEFAULT_POLICY)} disabled={!canEdit}>{tc('useOwn')}</Radio>
      </div>
      {!own && (
        <p className="text-[0.82rem] text-[color:var(--acf-888888,#888888)] m-0">
          {isError ? tc('instanceUnknown') : instance === undefined ? '' : instance === null ? tc('instanceNone') : tc('instanceSummary', {
            stages: [instance.free, instance.fee, instance.transfer].filter(s => s.enabled).length,
            fee: instance.fee.enabled ? feeText(instance, i18n.language) : '–',
          })}
        </p>
      )}
      {own && <CancellationPolicyEditor value={own} onChange={set} disabled={!canEdit} variant="dark"
        eventStart={eventStart} eventHasTime={eventHasTime} />}
    </div>
  )
}
