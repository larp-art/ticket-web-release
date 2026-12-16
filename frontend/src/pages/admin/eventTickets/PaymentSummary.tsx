import { useTranslation } from 'react-i18next'
import { useDialogs } from '../../../components/ui/DialogProvider'
import type { EventRegistration } from '../../../types/registration'
import { uiLocale } from '../../../utils/format'
import { useTickets } from './ticketsContext'
import { fmt, fmtDateTime, type RegistrationPrice } from './helpers'
import { CancellationPanel, LatePaymentPanel } from './PaymentPanels'

/** Preisaufstellung einer Anmeldung mit Zahlungsstand, Spätzahlung, Zahlungsfrist und Storno-Staffel */
export function PaymentSummary({ reg, price, dueDate, paidSaving, receivedOn, onReceivedOnChange }: {
  reg: EventRegistration
  price: RegistrationPrice
  dueDate: Date | null
  paidSaving: boolean
  receivedOn: string | undefined
  onReceivedOnChange: (day: string) => void
}) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const { data, rights, todayIso, mutations } = useTickets()
  const { stagePrice, ticketPrice, additionalIds, discount, endPrice, paidTowardsPrice } = price
  const canPay = rights.canChangePayment(reg.participantCategoryId)

  return (
    <div className="mt-1 pt-2 border-t border-ac-line-soft">
      <table className="w-full border-collapse text-[length:0.82rem]">
        <tbody>
          <tr>
            <td className="text-fg-soft pb-[3px]">
              {data.categories[reg.participantCategoryId] ?? '—'}
              {stagePrice?.label && (
                <span data-ticket-stage className="ml-[5px] text-[length:0.72rem]" style={{ color: stagePrice.locked ? 'var(--ac-fg-success)' : 'var(--ac-fg-warning-dim)' }}>
                  ({stagePrice.locked
                    ? t('admin.eventTickets.stageLocked', { label: stagePrice.label })
                    : t('admin.eventTickets.stageRunning', { label: stagePrice.label, next: stagePrice.nextPrice != null ? fmt(stagePrice.nextPrice) : '—' })})
                </span>
              )}
            </td>
            <td className="text-fg-strong text-right whitespace-nowrap pb-[3px]">{fmt(ticketPrice)}</td>
          </tr>
          {additionalIds.map(id => (
            <tr key={id}>
              <td className="text-fg-soft pb-[3px]">{data.additionalBookings[id] ?? id}</td>
              <td className="text-fg-strong text-right whitespace-nowrap pb-[3px]">
                {data.additionalBookingPrices?.[id] != null ? fmt(data.additionalBookingPrices[id]) : '—'}
              </td>
            </tr>
          ))}
          {(reg.selfServiceAddons ?? []).map(sa => (
            <tr key={sa.additionalBookingId}>
              <td className="text-fg-soft pb-[3px]">
                {data.additionalBookings[sa.additionalBookingId] ?? sa.additionalBookingId}
                {sa.status === 'Waitlisted'
                  ? <span className="text-fg-attention ml-[5px] text-[length:0.72rem]">({t('admin.eventTickets.rebookedWaitlistOn', { date: fmtDateTime(sa.createdAt), position: sa.waitlistPosition })})</span>
                  : <span className="text-fg-subtle ml-[5px] text-[length:0.72rem]">({t('admin.eventTickets.rebookedOn', { date: fmtDateTime(sa.createdAt) })})</span>}
                {rights.canWrite && <button
                  onClick={async e => {
                    e.stopPropagation()
                    if (await confirm({ message: t('admin.eventTickets.removeRebookingConfirm', { name: data.additionalBookings[sa.additionalBookingId] }), danger: true }))
                      void mutations.removeRebooking(reg.id, sa.additionalBookingId)
                  }}
                  className="ml-[8px] [background:none] border-none text-fg-danger-deep cursor-pointer text-[length:0.72rem] p-0">
                  ✕
                </button>}
              </td>
              <td className="text-fg-strong text-right whitespace-nowrap pb-[3px]">
                {data.additionalBookingPrices?.[sa.additionalBookingId] != null
                  ? fmt(data.additionalBookingPrices[sa.additionalBookingId])
                  : '—'}
              </td>
            </tr>
          ))}
          {(reg.addonCancellationFee ?? 0) > 0 && (
            <tr data-addon-cancellation-fee>
              <td className="text-fg-soft pb-[3px]">
                {t('admin.eventTickets.addonCancellationFeeRow')}
                {rights.canWrite && <button
                  title={t('admin.eventTickets.addonCancellationFeeWaive')}
                  onClick={async e => {
                    e.stopPropagation()
                    if (await confirm(t('admin.eventTickets.addonCancellationFeeWaiveConfirm', { amount: fmt(reg.addonCancellationFee) })))
                      void mutations.waiveAddonCancellationFee(reg.id)
                  }}
                  className="ml-[8px] [background:none] border-none text-fg-danger-deep cursor-pointer text-[length:0.72rem] p-0">
                  ✕
                </button>}
              </td>
              <td className="text-fg-caution text-right whitespace-nowrap pb-[3px]">{fmt(reg.addonCancellationFee)}</td>
            </tr>
          )}
          {(reg.lateFeeAmount ?? 0) > 0 && (
            <tr>
              <td className="text-fg-soft pb-[3px]">{t('admin.eventTickets.lateFeeRow')}</td>
              <td className="text-fg-caution text-right whitespace-nowrap pb-[3px]">{fmt(reg.lateFeeAmount)}</td>
            </tr>
          )}
          {discount > 0 && (
            <tr>
              <td className="text-fg-soft pb-[3px]">{t('admin.eventTickets.discountRow', { label: reg.discountLabel || t('admin.eventTickets.discountDefault') })}</td>
              <td className="text-fg-success text-right whitespace-nowrap pb-[3px]">−{fmt(discount)}</td>
            </tr>
          )}
          {(reg.discounts ?? []).filter(d => d.code).map(d => (
            <tr key={`${d.id}-code`} data-discount-code>
              <td colSpan={2} className="text-fg-soft text-[length:0.78rem] pb-[3px]">
                {t('admin.eventTickets.discountCode', { label: d.label || t('admin.eventTickets.discountDefault'), code: d.code })}
              </td>
            </tr>
          ))}
          {(reg.discounts ?? []).filter(d => d.reason).map(d => (
            <tr key={d.id} data-discount-reason>
              <td colSpan={2} className="text-fg-soft text-[length:0.78rem] pb-[3px] whitespace-pre-wrap">
                {t('admin.eventTickets.discountReason', { label: d.label || t('admin.eventTickets.discountDefault') })}: {d.reason}
              </td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr className="border-t border-t-ac-line-soft">
            <td className="text-fg-muted pt-[4px] text-[length:0.78rem]">{t('admin.eventTickets.endPrice')}</td>
            <td className="text-fg-strong text-right pt-[4px] font-semibold whitespace-nowrap">{fmt(endPrice)}</td>
          </tr>
          {reg.paidAmount != null && (
            <tr>
              <td className="text-fg-muted text-[length:0.78rem]">{t('admin.eventTickets.paid')}</td>
              <td className="text-fg-strong text-right whitespace-nowrap">{fmt(reg.paidAmount)}</td>
            </tr>
          )}
          {data.paymentPolicy === 'Stages' && reg.paidAmount != null && (
            <tr data-received-on>
              <td className="text-fg-muted text-[length:0.78rem]">{t('admin.eventTickets.receivedOnLabel')}</td>
              <td className="text-right whitespace-nowrap" onClick={e => e.stopPropagation()}>
                {paidSaving && (
                  <span className="text-fg-muted text-[length:0.72rem] mr-[6px]">{t('admin.eventTickets.receivedOnSaving')}</span>
                )}
                <input type="date" max={todayIso} min="2000-01-01"
                  value={receivedOn ?? stagePrice?.stageLockedOn ?? ''}
                  title={t('admin.eventTickets.receivedOnHint')}
                  disabled={!canPay}
                  onChange={e => onReceivedOnChange(e.target.value)}
                  className="px-1.5 py-0.5 bg-ac-bg border border-ac-line-strong rounded text-fg-strong text-[0.78rem] disabled:opacity-50" />
              </td>
            </tr>
          )}
          {!!reg.paidSurcharge && (
            <tr>
              <td className="text-fg-muted text-[length:0.78rem]">{t('admin.eventTickets.ofWhichSurcharge')}</td>
              <td className="text-fg-soft text-right whitespace-nowrap">{fmt(reg.paidSurcharge)}</td>
            </tr>
          )}
          {!!reg.paidDeposit && (
            <tr>
              <td className="text-fg-warning-dim text-[length:0.78rem]">{t('admin.eventTickets.ofWhichDeposit')}</td>
              <td className="text-fg-warning-dim text-right whitespace-nowrap">{fmt(reg.paidDeposit)}</td>
            </tr>
          )}
          {reg.depositReturned != null && (
            <tr>
              <td className="text-fg-muted text-[length:0.78rem]" title={reg.depositNote ?? undefined}>{t('admin.eventTickets.depositReturned')}</td>
              <td className="text-fg-soft text-right whitespace-nowrap">{fmt(reg.depositReturned)}</td>
            </tr>
          )}
          {/* Übertragene Tickets: Zahlung liegt am neuen Ticket, hier ist nichts mehr offen */}
          {endPrice != null && reg.status !== 'Transferred' && (() => {
            const remaining = Math.max(0, endPrice - paidTowardsPrice)
            return (
              <tr>
                <td className="text-fg-soft text-[length:0.78rem] font-semibold">{t('admin.eventTickets.remainingAmount')}</td>
                <td className="text-right font-bold whitespace-nowrap" style={{ color: remaining > 0 ? 'var(--ac-fg-danger)' : 'var(--ac-fg-success-soft)' }}>{fmt(remaining)}</td>
              </tr>
            )
          })()}
        </tfoot>
      </table>
      <LatePaymentPanel
        reg={reg}
        remaining={endPrice != null ? endPrice - paidTowardsPrice : null}
        dueAmount={data.lateFeesDue?.[reg.id]}
        canFee={canPay}
        canInvalidate={rights.canChangeStatus(reg.participantCategoryId)}
        onApply={() => mutations.lateFee.mutate(reg.id)}
        onRemove={() => mutations.removeLateFee.mutate(reg.id)}
        onInvalidate={reason => mutations.invalidateTicket.mutate({ id: reg.id, reason })}
      />
      {!['Cancelled', 'Transferred'].includes(reg.status) && (
        <p className="text-[0.75rem] mt-2" data-testid="payment-period" style={{ color: reg.paymentPeriodStartedAt ? 'var(--ac-fg-soft)' : 'var(--ac-fg-warning-dim)' }}>
          {reg.paymentPeriodStartedAt
            ? <>
                {t('admin.eventTickets.paymentPeriodSince', { date: new Date(reg.paymentPeriodStartedAt).toLocaleDateString(uiLocale()) })}
                {dueDate && ` · ${t('admin.eventTickets.paymentPeriodDue', { date: dueDate.toLocaleDateString(uiLocale()) })}`}
              </>
            : t('admin.eventTickets.paymentPeriodNotStarted')}
        </p>
      )}
      <CancellationPanel reg={reg} />
    </div>
  )
}
