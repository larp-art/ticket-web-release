import { useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { EventRegistration } from '../../../types/registration'
import { uiLocale } from '../../../utils/format'
import { useTickets } from './ticketsContext'
import { useGroupMutation, usePaidMutation } from './useTicketMutations'
import { fmt, fmtDateTime, getPaymentOverdueLevel, localDay, registrationPrice } from './helpers'
import { blacklistColors, COLS, sel } from './constants'
import { ApplicationIcon, CheckinIcon } from './RowIcons'
import { RegistrationDetail } from './RegistrationDetail'

/** Eine Anmeldung in der Liste: zugeklappte Zeile mit Gruppe, Status und Zahlung, aufgeklappt mit Details */
export function RegistrationRow({ reg, expanded, onToggle, filterAddon }: {
  reg: EventRegistration
  expanded: boolean
  onToggle: () => void
  filterAddon: string
}) {
  const { t } = useTranslation()
  const { slug, data, isMobile, rights, statuses, statusMap, paidOn, todayIso, mutations, openTestPayment, openHistory } = useTickets()
  const groupMutation = useGroupMutation(slug)
  const paidMutation = usePaidMutation(slug, data.paymentPolicy, paidOn)
  // Eingaben nur, solange getippt wird: Danach zeigt das Feld wieder den Stand vom Server, auch wenn er sich andernorts ändert
  const [groupInput, setGroupInput] = useState<string | undefined>()
  const [paidInput, setPaidInput] = useState<string | undefined>()
  // Eingangstag (Details): angezeigter Wert während der Eingabe, gespeichert wird verzögert (Tastatureingabe
  // liefert Zwischenstände wie Jahr 0002) und nur für plausible Tage
  const [receivedInput, setReceivedInput] = useState<string | undefined>()
  const receivedTimer = useRef<number | undefined>(undefined)
  const [charTypeInput, setCharTypeInput] = useState<string | undefined>()

  const savePaid = (paidAmount: number | null, receivedOn?: string) =>
    paidMutation.mutate({ id: reg.id, paidAmount, receivedOn }, { onSuccess: () => setPaidInput(undefined) })
  const changeReceivedOn = (v: string) => {
    // Im Hintergrund speichern und die Preisstufe für diesen Tag neu prüfen (gleicher Betrag)
    setReceivedInput(v)
    window.clearTimeout(receivedTimer.current)
    if (!v || v < '2000-01-01' || v > todayIso) return
    receivedTimer.current = window.setTimeout(() => savePaid(reg.paidAmount ?? null, v), 700)
  }

  const st = statusMap[reg.status] ?? { label: reg.status, color: 'var(--ac-fg-soft)' }
  const price = registrationPrice(reg, data)
  const { endPrice, paidExtras, fullyPaid } = price
  const due = data.paymentDue?.[reg.id]
  const dueDate = due ? localDay(due) : null
  const overdue = getPaymentOverdueLevel(reg, dueDate)
  const blacklistHit = data.blacklistHits?.[reg.id]
  const bl = blacklistColors(reg.status)
  const canPay = rights.canChangePayment(reg.participantCategoryId)
  const rebooking = filterAddon ? (reg.selfServiceAddons ?? []).find(x => x.additionalBookingId === filterAddon) : undefined

  return (
    <div className="rounded-lg overflow-hidden"
      style={{
        background: reg.isDeleted ? 'var(--ac-danger-bg)' : overdue === 'critical' ? 'var(--ac-danger-bg)' : overdue === 'warning' ? 'var(--ac-warning-bg-strong)' : 'var(--ac-surface)',
        border: `1px solid ${
          reg.isDeleted ? 'var(--ac-danger-deep)'
          : blacklistHit ? bl.border
          : overdue === 'critical' ? 'var(--ac-danger-strong)'
          : overdue === 'warning' ? 'var(--ac-warning-strong)'
          : expanded ? 'var(--ac-line-mid)' : 'var(--ac-overlay)'
        }`,
        opacity: reg.isDeleted ? 0.7 : 1,
      }}>

      {/* Collapsed row — immer dunkler Hintergrund (var(--ac-surface)), daher feste helle Textfarbe */}
      {/* Handy: zweispaltige Karte (Name | Datum, Ticketart | Endpreis, Status | Gezahlt, Gruppe) */}
      <div className="grid gap-2 px-3 md:px-4 py-3 items-center cursor-pointer text-fg-strong" data-testid="registration-row"
        style={{ gridTemplateColumns: isMobile ? 'minmax(0,1fr) minmax(0,1fr)' : COLS }}
        onClick={onToggle}>

        {/* Name */}
        <div className="min-w-0 max-md:order-1">
          <div className="flex items-baseline gap-1.5 flex-wrap">
            {reg.ticketNumber != null && (
              <span className="text-[0.7rem] font-mono shrink-0 text-fg-muted">#{reg.ticketNumber}</span>
            )}
            <span className="font-semibold md:truncate max-md:break-words max-md:min-w-0" style={{ textDecoration: reg.isDeleted ? 'line-through' : undefined }}>{reg.lastName}, {reg.firstName}</span>
            {reg.isDeleted && (
              <span className="text-[0.65rem] font-bold px-1 rounded shrink-0 bg-ac-danger-deep text-fg-danger tracking-[0.05em]">{t('admin.eventTickets.deletedBadge')}</span>
            )}
            {reg.status === 'Cancelled' && reg.cancelledAsWithdrawal && (
              <span className="text-[0.65rem] font-bold px-1 rounded shrink-0 bg-ac-success-bg-strong text-fg-success-bright tracking-[0.05em]" title={t('admin.eventTickets.cancellation.freeMark')}>{t('admin.eventTickets.cancellation.freeBadge')}</span>
            )}
            {reg.status === 'Pending' && reg.transferredFromId && (
              <span className="text-[0.65rem] font-bold px-1 rounded shrink-0 bg-ac-info-bg-strong text-fg-info-soft tracking-[0.05em]" title={t('admin.eventTickets.cancellation.transferBadgeHint')} data-transfer-badge>{t('admin.eventTickets.cancellation.transferBadge')}</span>
            )}
          </div>
          {/* Immer in eigener Zeile unter dem Namen, unabhängig von der Namenslänge */}
          {blacklistHit && (
            <div className="mt-0.5">
              <span className="inline-block text-[0.65rem] font-bold px-1.5 rounded tracking-[0.04em]"
                title={blacklistHit.reason ?? t(`admin.blacklist.kind.${blacklistHit.kind}`)}
                style={{ background: bl.badge, color: bl.badgeText }} data-blacklist-badge>
                {t('admin.eventTickets.blacklistBadge')}
              </span>
            </div>
          )}
          {reg.characterChangedAt && (
            <div className="mt-0.5">
              <button type="button" data-testid="character-changed" title={t('admin.characterHistory.badgeHint', { date: fmtDateTime(reg.characterChangedAt) })}
                onClick={e => { e.stopPropagation(); openHistory(reg.id) }}
                className="inline-block text-[0.65rem] font-bold px-1.5 py-0 max-md:py-1 rounded border-0 cursor-pointer font-inherit bg-ac-info-bg-strong text-fg-info-soft tracking-[0.04em]">
                ✦ {t('admin.characterHistory.badge')}
              </button>
            </div>
          )}
          {rebooking && (
            <span className="text-[0.72rem] block" style={{ color: rebooking.status === 'Waitlisted' ? 'var(--ac-fg-attention)' : 'var(--ac-fg-warning)' }}>
              {rebooking.status === 'Waitlisted'
                ? t('admin.eventTickets.rebookedWaitlistOn', { date: fmtDateTime(rebooking.createdAt), position: rebooking.waitlistPosition })
                : t('admin.eventTickets.rebookedOn', { date: fmtDateTime(rebooking.createdAt) })}
            </span>
          )}
          {reg.characterGroup ? (
            <span className="text-[0.75rem] block truncate text-fg-muted">{reg.characterGroup}</span>
          ) : !reg.characterName ? (
            <span className="text-[0.75rem] block text-fg-faint">{t('admin.eventTickets.notApplicable')}</span>
          ) : null}
        </div>

        {/* Ticketart */}
        <div className="text-[0.82rem] max-md:order-3 min-w-0 truncate text-fg-soft">{data.categories[reg.participantCategoryId] ?? '—'}</div>

        {/* Gruppe */}
        <input list="assigned-groups"
          value={groupInput ?? reg.assignedGroup ?? ''}
          placeholder={t('admin.eventTickets.groupPlaceholder')}
          disabled={!rights.canWrite}
          onClick={e => e.stopPropagation()}
          onChange={e => setGroupInput(e.target.value)}
          onBlur={() => {
            const val = groupInput ?? reg.assignedGroup ?? ''
            if (val !== (reg.assignedGroup ?? ''))
              groupMutation.mutate({ id: reg.id, assignedGroup: val }, { onSuccess: () => setGroupInput(undefined) })
          }}
          onKeyDown={e => { if (e.key === 'Enter') (e.target as HTMLInputElement).blur() }}
          className={`${sel} w-full disabled:opacity-50 disabled:cursor-not-allowed max-md:order-7 max-md:col-span-2 text-fg-strong!`}
          aria-label={t('admin.eventTickets.colGroup')}
          style={{ background: groupInput !== undefined || reg.assignedGroup ? 'var(--ac-success-bg-strong)' : 'var(--ac-raised)', borderColor: groupInput !== undefined || reg.assignedGroup ? 'var(--ac-success-strong)' : 'var(--ac-line)' }}
        />

        {/* Status */}
        <select value={reg.status} onClick={e => e.stopPropagation()}
          disabled={!rights.canChangeStatus(reg.participantCategoryId) || reg.status === 'Transferred'}
          title={reg.status === 'Transferred' ? t('admin.eventTickets.transferredLocked') : undefined}
          onChange={e => { void mutations.changeStatus(reg, e.target.value) }}
          aria-label={t('admin.eventTickets.colStatus')}
          className={`${sel} disabled:opacity-50 disabled:cursor-not-allowed max-md:order-5 min-w-0 font-semibold!`}
          style={{ color: st.color, borderColor: `color-mix(in srgb, ${st.color} 33%, transparent)`, background: `color-mix(in srgb, ${st.color} 9%, transparent)` }}>
          {statuses.filter(s => s.value !== 'Transferred' || reg.status === 'Transferred').map(s => (
            <option key={s.value} value={s.value} className="bg-ac-raised text-fg-strong">{s.label}</option>
          ))}
        </select>

        {/* Endpreis */}
        <div className="text-[0.8rem] text-right font-medium max-md:order-4">{fmt(endPrice)}</div>

        {/* Gezahlt */}
        <div className="flex flex-col gap-0.5 min-w-0 max-md:order-6">
        <div className="flex gap-1 items-center" onClick={e => e.stopPropagation()}>
          <input
            value={paidInput ?? (reg.paidAmount != null ? String(reg.paidAmount) : '')}
            placeholder="0.00"
            inputMode="decimal"
            aria-label={t('admin.eventTickets.colPaid')}
            disabled={!canPay}
            onChange={e => setPaidInput(e.target.value)}
            onBlur={() => {
              const raw = paidInput
              if (raw === undefined) return
              const val = raw.trim() === '' ? null : parseFloat(raw.replace(',', '.'))
              const current = reg.paidAmount ?? null
              if ((val ?? null) !== current) savePaid(isNaN(val!) ? null : val)
              else setPaidInput(undefined)
            }}
            onKeyDown={e => { if (e.key === 'Enter') (e.target as HTMLInputElement).blur() }}
            className={`${sel} min-w-0 flex-1 text-right disabled:opacity-50 disabled:cursor-not-allowed`}
            style={{
              background: reg.paidAmount ? 'var(--ac-indigo-bg)' : 'var(--ac-raised)',
              borderColor: reg.paidAmount ? 'var(--ac-indigo-strong)' : 'var(--ac-line)',
            }}
          />
          <button
            title={t('admin.eventTickets.markAsPaidTooltip')}
            disabled={!canPay}
            onClick={() => {
              if (endPrice == null) return
              const newAmount = fullyPaid ? null : endPrice + paidExtras
              setPaidInput(newAmount != null ? String(newAmount) : '')
              savePaid(newAmount)
            }}
            className="shrink-0 rounded-[4px] text-[13px] flex items-center justify-center [transition:all_0.15s]!" style={{ width: isMobile ? 36 : 24, height: isMobile ? 36 : 24, border: fullyPaid ? '1px solid var(--ac-success-strong)' : '1px solid var(--ac-line-soft)', background: fullyPaid ? 'var(--ac-success-bg-strong)' : 'var(--ac-sunken)', color: fullyPaid ? 'var(--ac-fg-success-medium)' : 'var(--ac-fg-dim)', cursor: !canPay || endPrice == null ? 'not-allowed' : 'pointer', opacity: !canPay ? 0.5 : 1 }}
          >✓</button>
        </div>
        {!!reg.paidDeposit && (
          <div className="text-[0.7rem] text-right text-fg-warning-dim whitespace-nowrap">
            {t('admin.eventTickets.depositIncluded', { amount: fmt(reg.paidDeposit) })}
          </div>
        )}
        </div>

        {/* Datum + Admin-Testbutton */}
        <div className="text-right flex flex-col items-end gap-1 max-md:order-2" onClick={e => e.stopPropagation()}>
          <div className="text-[0.75rem] text-fg-soft">
            {new Date(reg.createdAt).toLocaleDateString(uiLocale())}
          </div>
          {overdue !== 'none' && (
            <span
              title={t('admin.eventTickets.overdueTooltipDate', { date: dueDate?.toLocaleDateString(uiLocale()) })}
              className="text-[0.65rem] font-bold px-1 rounded tracking-[0.03em]"
              style={{ background: overdue === 'critical' ? 'var(--ac-danger-deep)' : 'var(--ac-warning-line)', color: overdue === 'critical' ? 'var(--ac-fg-danger)' : 'var(--ac-fg-warning-bright)' }}>
              {overdue === 'critical' ? t('admin.eventTickets.overdueCritical') : t('admin.eventTickets.overdueWarning')}
            </span>
          )}
          <div className="flex gap-[4px]">
            <ApplicationIcon reg={reg} />
            {rights.staff && (
              <button
                title={t('admin.eventTickets.testPaymentRequestTooltip')}
                onClick={e => { e.stopPropagation(); openTestPayment(reg.id) }}
                className="w-[20px] h-[20px] rounded-[3px] border border-ac-warning-line bg-ac-warning-bg text-fg-warning-dim text-[11px] font-bold cursor-pointer flex items-center justify-center leading-none">
                €
              </button>
            )}
            <CheckinIcon reg={reg} />
          </div>
        </div>
      </div>

      {expanded && (
        <RegistrationDetail reg={reg} price={price} dueDate={dueDate}
          paidSaving={paidMutation.isPending}
          receivedOn={receivedInput} onReceivedOnChange={changeReceivedOn}
          charTypeInput={charTypeInput} onCharTypeInput={setCharTypeInput} />
      )}
    </div>
  )
}
