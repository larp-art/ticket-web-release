import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { feeText, PHASE_COLORS } from '../../../utils/cancellationPolicy'
import { apiClient } from '../../../api/client'
import { errorText } from '../../../utils/errorText'
import { useDialogs } from '../../../components/ui/DialogProvider'
import type { EventRegistration } from '../../../types/registration'
import { uiLocale } from '../../../utils/format'
import { useTickets } from './ticketsContext'
import { fmt, localDay } from './helpers'

// Ticket-Detail: Stufen der Storno-Staffel (laufende hervorgehoben), nach einem Storno wer storniert hat, ob kostenfrei
// oder mit welcher Gebühr
export function CancellationPanel({ reg }: { reg: EventRegistration }) {
  const { t, i18n } = useTranslation()
  const { slug, data, rights } = useTickets()
  const schedule = data.cancellationSchedules?.[reg.id]
  // "Link erneut schicken" an die Ersatzperson (neuer Link, der vorige wird ungültig)
  const [resend, setResend] = useState<'idle' | 'sending' | 'sent' | 'error'>('idle')
  const [resendError, setResendError] = useState<string | null>(null)
  const resendLink = async () => {
    setResend('sending'); setResendError(null)
    try {
      await apiClient.post(`/events/${slug}/registrations/${reg.id}/transfer-link`)
      setResend('sent')
    } catch (err: unknown) {
      setResendError(errorText(err) ?? null)
      setResend('error')
    }
  }
  const tc = (key: string, opts?: Record<string, unknown>) => t(`admin.eventTickets.cancellation.${key}`, opts)
  const cancelled = reg.status === 'Cancelled' && reg.cancelledAt
  const showStages = schedule?.configured && !['Cancelled', 'Transferred'].includes(reg.status)
  // Übertragung: angefragt, übernommen von bzw. übertragen an (mit Ticketnummer, falls in der Liste)
  const other = (id?: string | null) => id ? data.registrations.find(r => r.id === id) : undefined
  const label = (r?: EventRegistration) => r ? `${r.ticketNumber != null ? `#${r.ticketNumber} ` : ''}${r.firstName} ${r.lastName}` : '?'
  const linkOpen = reg.transferLinkOpen && reg.transferRequestName && !['Cancelled', 'Transferred'].includes(reg.status)
  const transferLines = [
    reg.transferredFromId ? tc(reg.status === 'Pending' ? 'transferFromPending' : 'transferFrom', { ticket: label(other(reg.transferredFromId)) }) : null,
    reg.transferredToId ? tc('transferTo', { ticket: label(other(reg.transferredToId)) }) : null,
  ].filter(Boolean) as string[]
  if (!cancelled && !showStages && transferLines.length === 0 && !linkOpen) return null
  const fee = schedule?.feeType && schedule.feeValue != null ? feeText({ feeType: schedule.feeType, feeValue: schedule.feeValue }, i18n.language) : null
  const until = (lastDay: string, time?: string | null) => localDay(lastDay).toLocaleDateString(uiLocale()) + (time ? `, ${time}` : '')
  return (
    <div className="text-[0.75rem] mt-2 flex flex-col gap-0.5 text-fg-soft" data-testid="cancellation-deadlines">
      {cancelled && (
        <div>
          {tc(reg.cancelledBySelf ? 'cancelledBySelf' : 'cancelledByOrga', { date: new Date(reg.cancelledAt!).toLocaleDateString(uiLocale()) })}
          {reg.cancelledAsWithdrawal && (
            <span className="ml-2 font-semibold text-fg-success-soft">{tc('freeMark')}</span>
          )}
          {!reg.cancelledAsWithdrawal && reg.cancellationFee != null && reg.cancellationFee > 0 && (
            <span className="ml-2 font-semibold text-fg-caution">{tc('feeMark', { fee: fmt(reg.cancellationFee) })}</span>
          )}
        </div>
      )}
      {showStages && schedule!.stages.map(s => (
        <div key={s.phase} className="flex items-center gap-1.5" style={{ opacity: s.past ? 0.55 : 1, fontWeight: s.current ? 600 : 400 }}>
          <span className="inline-block w-2 h-2 rounded-full shrink-0" style={{ background: PHASE_COLORS[s.phase] }} />
          <span>{tc(`stage${s.phase}`, { fee })}: <span className="text-fg-normal">{tc(s.past ? 'ended' : 'until', { date: until(s.lastDay, s.time) })}</span></span>
        </div>
      ))}
      {showStages && schedule!.phase === 'Closed' && <div className="font-semibold">{tc('stageClosed')}</div>}
      {linkOpen && (
        <div className="flex flex-wrap items-center gap-2 text-fg-info-soft" data-transfer-line>
          <span>{tc('transferDelivered', {
            name: reg.transferRequestName, email: reg.transferRequestEmail ?? '',
            date: reg.transferRequestedAt ? new Date(reg.transferRequestedAt).toLocaleDateString(uiLocale()) : '',
          })}</span>
          {rights.canWrite && (
            <button type="button" onClick={e => { e.stopPropagation(); void resendLink() }} disabled={resend === 'sending'}
              className="px-2 py-0.5 bg-ac-info-bg-strong border border-ac-info-strong rounded text-fg-info-soft text-[0.72rem] font-semibold cursor-pointer disabled:opacity-50">
              {resend === 'sending' ? tc('transferResending') : tc('transferResend')}
            </button>
          )}
          {resend === 'sent' && <span className="text-fg-success-soft">{tc('transferResent')}</span>}
          {resend === 'error' && <span className="text-fg-danger">{resendError ?? tc('transferResendFailed')}</span>}
        </div>
      )}
      {transferLines.map(l => <div key={l} className="text-fg-info-soft" data-transfer-line>{l}</div>)}
    </div>
  )
}

// Spätzahlung einer Anmeldung: Die Orga wendet den Zuschlag von Hand an und kann das Ticket für ungültig erklären.
export function LatePaymentPanel({ reg, remaining, dueAmount, canFee, canInvalidate, onApply, onRemove, onInvalidate }: {
  reg: EventRegistration
  remaining: number | null
  dueAmount?: number
  canFee: boolean
  canInvalidate: boolean
  onApply: () => void
  onRemove: () => void
  onInvalidate: (reason: string) => void
}) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const [asking, setAsking] = useState(false)
  const [reason, setReason] = useState('')
  const inactive = ['Cancelled', 'Transferred'].includes(reg.status) || reg.isDeleted
  const date = (iso?: string | null) => iso ? new Date(iso).toLocaleDateString(uiLocale()) : ''

  if (reg.invalidatedAt) {
    return (
      <div className="mt-3 px-3 py-2 rounded border border-ac-danger-line bg-ac-danger-bg text-[0.8rem]">
        <p className="m-0 font-semibold text-fg-danger">{t('admin.eventTickets.invalidatedOn', { date: date(reg.invalidatedAt) })}</p>
        {reg.invalidReason && <p className="m-0 mt-1 text-fg-danger-soft">{reg.invalidReason}</p>}
        <p className="m-0 mt-1 text-fg-muted">{t('admin.eventTickets.invalidatedHint')}</p>
      </div>
    )
  }
  const hasFee = (reg.lateFeeAmount ?? 0) > 0
  if (inactive || (!hasFee && !(remaining != null && remaining > 0))) return null

  return (
    <div className="mt-3 px-3 py-2 rounded border border-ac-warning-bg-strong bg-ac-sunken text-[0.8rem] flex flex-col gap-2" onClick={e => e.stopPropagation()}>
      <p className="m-0 font-semibold text-fg-caution">{t('admin.eventTickets.lateFeeTitle')}</p>
      {hasFee ? (
        <div className="flex items-center gap-3 flex-wrap">
          <span className="text-fg-strong">{t('admin.eventTickets.lateFeeApplied', { amount: fmt(reg.lateFeeAmount), date: date(reg.lateFeeAppliedAt) })}</span>
          {canFee && (
            <button onClick={async () => { if (await confirm({ message: t('admin.eventTickets.lateFeeRemoveConfirm'), danger: true })) onRemove() }}
              className="text-fg-info bg-transparent border border-ac-indigo-line rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.lateFeeRemove')}</button>
          )}
        </div>
      ) : canFee && (dueAmount != null ? (
        <div className="flex items-center gap-3 flex-wrap">
          <span className="text-fg-normal">{t('admin.eventTickets.lateFeeDue', { amount: fmt(dueAmount) })}</span>
          <button onClick={async () => { if (await confirm(t('admin.eventTickets.lateFeeApplyConfirm', { amount: fmt(dueAmount) }))) onApply() }}
            className="text-fg-caution bg-transparent border border-ac-warning-strong rounded px-2 py-0.5 cursor-pointer">
            {t('admin.eventTickets.lateFeeApply')}
          </button>
        </div>
      ) : (
        <span className="text-fg-muted">{t('admin.eventTickets.lateFeeNotDue')}</span>
      ))}
      {canInvalidate && (asking ? (
        <div className="flex flex-col gap-1">
          <input value={reason} onChange={e => setReason(e.target.value)} placeholder={t('admin.eventTickets.invalidateReason')} aria-label={t('admin.eventTickets.invalidateReason')}
            className="px-2 py-1 bg-ac-bg border border-ac-line-strong rounded text-fg-strong text-[0.8rem]" />
          <p className="m-0 text-fg-muted">{t('admin.eventTickets.invalidateHint')}</p>
          <div className="flex gap-2">
            <button onClick={() => { onInvalidate(reason); setAsking(false); setReason('') }}
              className="text-fg-danger bg-transparent border border-ac-danger-line rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.invalidateConfirm')}</button>
            <button onClick={() => setAsking(false)} className="text-fg-muted bg-transparent border border-ac-line rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.invalidateCancel')}</button>
          </div>
        </div>
      ) : (
        <button onClick={() => setAsking(true)} className="self-start text-fg-danger bg-transparent border border-ac-danger-deep rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.invalidate')}</button>
      ))}
    </div>
  )
}
