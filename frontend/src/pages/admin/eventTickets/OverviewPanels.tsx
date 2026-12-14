import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { useDialogs } from '../../../components/ui/DialogProvider'
import { useTheme } from '../../../context/ThemeContext'
import { useTickets } from './ticketsContext'
import type { CategoryCounts } from './useEventTickets'
import { useOnActionError } from './useTicketMutations'
import { ticketApplications } from './helpers'
import { sel } from './constants'
import { AddonCapacityPanel, SeatPanel } from './CapacityPanels'

/** Übersicht über der Liste: Plätze, Spätzahler, Infomail an alle, Zusatzbuchungen, Bewerbungen */
export function TicketsOverview({ counts }: { counts: CategoryCounts }) {
  const { isMobile } = useTickets()
  return (
    <div className="flex items-start mb-6">
      <div className="flex flex-col gap-3 flex-1" style={{ minWidth: isMobile ? 0 : 750 }}>
        <div className="flex gap-[12px] items-stretch" style={{ flexDirection: isMobile ? 'column' : 'row' }}>
          <SeatPanel counts={counts} />
          <LateFeeBulkPanel />
          <BroadcastPanel />
          <AddonCapacityPanel />
          <ApplicationsSummary />
        </div>
      </div>
    </div>
  )
}

// Spätzahler: Zuschlag aller im Verzug gesammelt anwenden
function LateFeeBulkPanel() {
  const { t } = useTranslation()
  const { isLight } = useTheme()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const { slug, data } = useTickets()
  const onActionError = useOnActionError(slug)
  const [overdueResult, setOverdueResult] = useState<{ applied: number; mailsQueued: number } | null>(null)
  const applyOverdue = useMutation({
    onError: onActionError,
    mutationFn: () => apiClient.post<{ applied: number; mailsQueued: number }>(`/events/${slug}/registrations/late-fees/apply-overdue`),
    onSuccess: res => {
      setOverdueResult(res.data)
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
  })
  const dueCount = Object.keys(data.lateFeesDue ?? {}).length
  if (dueCount === 0 && overdueResult == null) return null
  return (
    <div className="flex-1 py-2 px-4 rounded-[6px] border" style={{ borderColor: isLight ? '#ccaa88' : 'var(--ac-warning-line)', background: isLight ? '#fff8f0' : 'var(--ac-surface)' }}>
      <div className="text-[length:0.72rem] text-fg-muted uppercase tracking-[0.05em] mb-[8px]">
        {t('admin.eventTickets.lateFeeBulkTitle')}
      </div>
      {dueCount > 0 && (
        <button disabled={applyOverdue.isPending}
          onClick={async () => { if (await confirm(t('admin.eventTickets.lateFeeBulkConfirm', { count: dueCount }))) applyOverdue.mutate() }}
          className="w-full py-[5px] px-0 border border-[#8a5a2a] rounded-[4px] text-[length:0.82rem] cursor-pointer" style={{ background: isLight ? '#a86a2a' : 'var(--ac-warning-bg-strong)', color: isLight ? '#fff' : '#e0a060' }}>
          {t('admin.eventTickets.lateFeeBulkButton', { count: dueCount })}
        </button>
      )}
      {overdueResult != null && <p className="text-[length:0.78rem] text-fg-success mt-[6px] mx-0 mb-0">{t('admin.eventTickets.lateFeeBulkResult', { count: overdueResult.applied, mails: overdueResult.mailsQueued })}</p>}
    </div>
  )
}

// Infomail an alle Teilnehmenden der Veranstaltung
function BroadcastPanel() {
  const { t } = useTranslation()
  const { isLight } = useTheme()
  const qc = useQueryClient()
  const { slug, infomailTemplates } = useTickets()
  const [templateId, setTemplateId] = useState('')
  const [sendToAll, setSendToAll] = useState(true)
  const [result, setResult] = useState<{ queued: number; skipped: number } | null>(null)
  const [error, setError] = useState<string | null>(null)
  const broadcast = useMutation({
    mutationFn: (request: { templateId: string; sendToAll: boolean }) =>
      apiClient.post<{ queued: number; skipped: number }>(`/events/${slug}/infomail-broadcast`, request),
    onSuccess: res => {
      setResult(res.data)
      setError(null)
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
    onError: () => setError(t('admin.eventTickets.sendFailed')),
  })

  return (
    <div className="flex-1 py-2 px-4 rounded-[6px] border" style={{ borderColor: isLight ? '#aaaacc' : 'var(--ac-indigo-line)', background: isLight ? '#f0f0f8' : 'var(--ac-info-bg)' }}>
      <div className="text-[length:0.72rem] text-fg-muted uppercase tracking-[0.05em] mb-[8px]">
        {t('admin.eventTickets.infomailBroadcastTitle')}
      </div>
      {infomailTemplates.length === 0 ? (
        <p className="text-[length:0.8rem] text-fg-subtle m-0">{t('admin.eventTickets.noTemplatesAvailable')}</p>
      ) : (
        <>
          <select
            value={templateId}
            onChange={e => { setTemplateId(e.target.value); setResult(null); setError(null) }}
            className={sel}
            style={{ width: '100%', marginBottom: 8, fontSize: '0.82rem' }}>
            <option value="">{t('admin.eventTickets.chooseTemplatePlaceholder')}</option>
            {infomailTemplates.map(tpl => <option key={tpl.id} value={tpl.id}>{tpl.name}</option>)}
          </select>
          <div className="flex gap-[12px] mb-[8px] text-[length:0.82rem] text-fg-soft">
            <label className="flex items-center gap-[4px] cursor-pointer">
              <input type="radio" checked={sendToAll} onChange={() => setSendToAll(true)} />
              {t('admin.eventTickets.all')}
            </label>
            <label className="flex items-center gap-[4px] cursor-pointer">
              <input type="radio" checked={!sendToAll} onChange={() => setSendToAll(false)} />
              {t('admin.eventTickets.onlyNewRecipients')}
            </label>
          </div>
          <button
            disabled={!templateId || broadcast.isPending}
            onClick={() => { setResult(null); setError(null); broadcast.mutate({ templateId, sendToAll }) }}
            className="w-full py-[5px] px-0 border rounded-[4px] text-[length:0.82rem]" style={{ background: !templateId || broadcast.isPending ? (isLight ? '#dddddd' : 'var(--ac-indigo-bg)') : (isLight ? '#2a4a8a' : 'var(--ac-info-bg-strong)'), borderColor: isLight ? '#5588cc' : '#3a5a8a', color: !templateId ? 'var(--ac-fg-subtle)' : (isLight ? '#fff' : '#88aaff'), cursor: !templateId || broadcast.isPending ? 'default' : 'pointer' }}>
            {broadcast.isPending ? t('admin.eventTickets.queuing') : t('admin.eventTickets.sendInfomail')}
          </button>
          {result && (
            <p className="mt-[6px] text-[length:0.78rem] text-fg-success-medium mt-[6px] mx-0 mb-0">
              {t('admin.eventTickets.broadcastResult', { queued: result.queued, skipped: result.skipped })}
            </p>
          )}
          {error && (
            <p className="mt-[6px] text-[length:0.78rem] text-fg-danger mt-[6px] mx-0 mb-0">{error}</p>
          )}
        </>
      )}
    </div>
  )
}

// Stand der Bewerbungen (nur, wenn es angeforderte oder eingereichte gibt)
function ApplicationsSummary() {
  const { t } = useTranslation()
  const { isLight } = useTheme()
  const { data } = useTickets()
  const activeRegs = data.registrations.filter(r => !r.isDeleted && r.status !== 'Cancelled' && r.status !== 'Transferred')
  const withType = activeRegs.filter(r => r.applicationRequestedAt).length
  // Je Ticket: Wer eine Bewerbung in Prüfung und eine angenommene hat, zählt bei beiden
  const pending  = activeRegs.filter(r => ticketApplications(r).pending).length
  const admissionOpen = activeRegs.filter(r => ticketApplications(r).admissionOpen).length
  const admitted = activeRegs.filter(r => ticketApplications(r).admitted).length
  const rejected = activeRegs.filter(r => r.application?.status === 'Rejected').length
  const submitted = activeRegs.filter(r => r.application).length
  if (withType === 0 && submitted === 0) return null
  const labelColor = isLight ? '#555555' : 'var(--ac-fg-soft)'
  const valueColor = isLight ? '#222222' : 'var(--ac-fg-strong)'
  // Unterzeilen je Bewerbungsstand: [Anzahl, Status-Schlüssel, Farbklasse]
  const states: [number, string, string][] = [
    [pending, 'Pending', 'text-fg-warning-dim'],
    [admissionOpen, 'AdmissionOpen', 'text-fg-info'],
    [admitted, 'Admitted', 'text-fg-success'],
    [rejected, 'Rejected', 'text-fg-danger-dim'],
  ]
  return (
    <div className="flex-1 py-2 px-4 rounded-[6px] border" style={{ borderColor: isLight ? '#bbbbcc' : 'var(--ac-indigo-line)', background: isLight ? '#f0f0f8' : 'var(--ac-indigo-bg)' }}>
      <div className="text-[length:0.72rem] text-fg-muted uppercase tracking-[0.05em] mb-[6px]">
        {t('admin.eventTickets.applicationsTitle')}
      </div>
      <table className="w-full border-collapse text-[length:0.82rem]">
        <tbody>
          {withType > 0 && (
            <tr>
              <td className="pr-[12px] pb-[4px]" style={{ color: labelColor }}>{t('admin.eventTickets.requests')}</td>
              <td className="text-right" style={{ color: valueColor }}>{withType}</td>
            </tr>
          )}
          {submitted > 0 && (
            <tr>
              <td className="pr-[12px] pb-[6px]" style={{ color: labelColor }}>{t('admin.eventTickets.submitted')}</td>
              <td className="text-right" style={{ color: valueColor }}>{submitted}</td>
            </tr>
          )}
          {states.map(([count, key, color]) => count > 0 && (
            <tr key={key}>
              <td className={`${color} pr-[12px] pb-[2px] pl-[8px] text-[length:0.78rem]`}>{t(`admin.characterApplication.status.${key}`)}</td>
              <td className={`${color} text-right text-[length:0.78rem]`}>{count}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
