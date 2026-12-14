import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { amount, euro } from '../../utils/money'
import Modal from '../../components/ui/Modal'

interface CheckInParticipant {
  id: string
  ticketNumber?: number | null
  firstName: string
  lastName: string
  email: string
  category: string
  status: string
  checkedIn: boolean
  checkedInAt?: string | null
  checkedOut?: boolean
  checkedOutAt?: string | null
  address: string
  birthDate: string
  importantInfo?: string | null
  assignedRoom?: string | null
  assignedGroup?: string | null
  paidAmount?: number | null
  characterName?: string | null
  onSitePaymentSurchargeAmount?: number | null
  categoryPrice?: number | null
  depositAmount?: number | null
  paidDeposit?: number | null
  depositReturned?: number | null
  // Endpreis ohne Zuschlag/Kaution (Ticket + Zusatzbuchungen inkl. nachgebuchter − Rabatt + Spätzahlerzuschlag) und seine Zeilen
  totalPrice?: number | null
  priceItems?: { name: string; price: number }[] | null
  // An der Tür schon kassierter Zuschlag (dann nicht mehr erlassbar)
  paidSurcharge?: number | null
}

// An der Tür kassierte Kaution, die beim Auschecken noch abzurechnen ist
export const depositHeld = (p: { paidDeposit?: number | null; depositReturned?: number | null }) =>
  p.depositReturned == null ? p.paidDeposit ?? 0 : 0

function Detail({ label, value }: { label: string; value: string }) {
  return (
    <div className="grid grid-cols-[120px_minmax(0,1fr)] gap-2 py-[0.35rem] px-0 border-b border-b-ac-overlay">
      <span className="text-fg-subtle text-[length:0.82rem]">{label}</span>
      <span className="text-fg-strong text-[length:0.88rem] wrap-anywhere min-w-0">{value}</span>
    </div>
  )
}

export function CheckInDetailModal({
  participant, canCheckout, canEditTickets, markPaidPending, checkinPending, checkoutEnabled, onMarkPaid, onCheckin, onUndoCheckin, onCheckout, onClose, onShowMap,
}: {
  participant: CheckInParticipant
  canCheckout: boolean
  canEditTickets: boolean
  markPaidPending: boolean
  checkinPending: boolean
  checkoutEnabled: boolean
  onMarkPaid: (waiveSurcharge: boolean) => void
  onCheckin: () => void
  onUndoCheckin: () => void
  onCheckout: (depositReturned?: number, depositNote?: string) => void
  onClose: () => void
  /** Wegweiser eingeschaltet: Platz auf der Karte zeigen */
  onShowMap?: () => void
}) {
  const { t } = useTranslation()
  const [waiveSurcharge, setWaiveSurcharge] = useState(false)
  const isPaid = participant.status === 'Paid'
  const onSite = participant.checkedIn && !participant.checkedOut
  // Kaution beim Auschecken: vorbelegt mit voller Rückgabe, Einbehalt nur mit Grund (prüft auch der Server)
  const held = depositHeld(participant)
  const [returnInput, setReturnInput] = useState(held > 0 ? held.toFixed(2) : '')
  const [depositNote, setDepositNote] = useState('')
  const returned = Number(returnInput.replace(',', '.'))
  const returnValid = returnInput.trim() !== '' && !isNaN(returned) && returned >= 0 && returned <= held
  const needsNote = returnValid && returned < held
  const canLeave = checkoutEnabled && (held <= 0 || (returnValid && (!needsNote || depositNote.trim() !== '')))
  const hasSurcharge = !isPaid && (participant.onSitePaymentSurchargeAmount ?? 0) > 0
  const hasDeposit = !isPaid && (participant.depositAmount ?? 0) > 0
  // Zuschlag schon kassiert (Teilzahlung an der Tür, danach nachgebucht): bleibt kassiert, Erlassen entfällt (so rechnet auch der Server)
  const surchargePaid = (participant.paidSurcharge ?? 0) > 0
  const waived = waiveSurcharge && !surchargePaid

  // Preiszeilen vom Server (inkl. Zusatzbuchungen, Rabatt, Spätzahlerzuschlag); ältere Server liefern nur den Ticketpreis
  const priceItems = participant.priceItems?.length
    ? participant.priceItems
    : [{ name: t('admin.checkInDetail.ticketPrice'), price: participant.categoryPrice ?? 0 }]
  const basePrice = participant.totalPrice ?? participant.categoryPrice ?? 0
  const surchargeAmount = participant.onSitePaymentSurchargeAmount ?? 0
  const depositAmount = participant.depositAmount ?? 0
  // Vor Bezahlung: live berechnete Vorschau (reagiert auf die Erlassen-Checkbox). Nach
  // Bezahlung: der tatsächlich berechnete Betrag ist bereits in paidAmount festgeschrieben.
  const dueAmount = isPaid
    ? (participant.paidAmount ?? basePrice)
    : basePrice + (hasSurcharge && !waived ? surchargeAmount : 0) + (hasDeposit ? depositAmount : 0)
  const paidAmount = participant.paidAmount ?? 0
  // Was an der Tür noch zu kassieren ist (z. B. nach einer Nachbuchung oder einer Teilüberweisung)
  const openAmount = Math.max(0, dueAmount - paidAmount)

  return (
    <Modal onClose={onClose} size="sm"
      title={<>
        {participant.firstName} {participant.lastName}
        {participant.ticketNumber != null && (
          <span className="block text-[length:0.8rem] font-normal text-fg-subtle">{t('admin.checkInDetail.ticketNumber', { number: participant.ticketNumber })}</span>
        )}
      </>}>
      <div className="mb-4">
        <Detail label={t('admin.checkInDetail.character')} value={participant.characterName || '—'} />
        <Detail label={t('admin.checkInDetail.ticketType')} value={participant.category} />
        <Detail label={t('admin.checkInDetail.seat')} value={participant.assignedRoom || '—'} />
        {onShowMap && (
          <button onClick={onShowMap} data-show-map
            className="w-full mt-2 mx-0 mb-1 p-[0.6rem] rounded-[8px] text-[length:0.95rem] font-bold cursor-pointer bg-ac-info-bg-strong border border-ac-info-strong text-fg-info-soft">
            {t('admin.eventCheckIn.map.show')}
          </button>
        )}
        {participant.assignedGroup && <Detail label={t('admin.checkInDetail.group')} value={participant.assignedGroup} />}
        <Detail label={t('admin.checkInDetail.email')} value={participant.email} />
        {participant.importantInfo && <Detail label={t('admin.checkInDetail.importantInfo')} value={participant.importantInfo} />}
      </div>

      <div className="bg-ac-bg border border-ac-overlay rounded-[8px] py-3 px-4 mb-4">
        {priceItems.map((item, i) => (
          <div key={i} data-price-item className="text-[length:0.85rem] text-fg-soft flex justify-between gap-3 py-[0.1rem] px-0">
            <span className="min-w-0 wrap-anywhere">{item.name}</span><span className="whitespace-nowrap">{item.price < 0 ? '−' : ''}{euro(Math.abs(item.price))}</span>
          </div>
        ))}
        {hasSurcharge && (
          <div className="text-[length:0.85rem] flex justify-between py-[0.1rem] px-0" style={{ color: waived ? 'var(--ac-fg-subtle)' : 'var(--ac-fg-soft)', textDecoration: waived ? 'line-through' : 'none' }}>
            <span>{t('admin.checkInDetail.cashSurcharge')}</span><span>{euro(surchargeAmount)}</span>
          </div>
        )}
        {hasDeposit && (
          <div className="text-[length:0.85rem] flex justify-between py-[0.1rem] px-0 text-fg-soft">
            <span>{t('admin.checkInDetail.deposit')}</span><span>{euro(depositAmount)}</span>
          </div>
        )}
        <div className="text-[length:0.9rem] font-bold text-fg-strong flex justify-between py-[0.3rem] px-0 mt-[0.15rem] border-t border-t-ac-overlay">
          <span>{t('admin.checkInDetail.amountDue')}</span><span>{euro(dueAmount)}</span>
        </div>
        <div className="text-[length:0.9rem] font-bold flex justify-between pt-[0.1rem] px-0 pb-[0.6rem]" style={{ color: paidAmount > 0 ? 'var(--ac-fg-success-bright)' : 'var(--ac-fg-muted)' }}>
          <span>{t('admin.checkInDetail.amountPaid')}</span><span>{euro(paidAmount)}</span>
        </div>
        {!isPaid && paidAmount > 0 && (
          <div data-amount-open className="text-[length:0.95rem] font-bold text-fg-warning-bright flex justify-between pt-0 px-0 pb-[0.6rem] mt-[-0.45rem]">
            <span>{t('admin.checkInDetail.amountOpen')}</span><span>{euro(openAmount)}</span>
          </div>
        )}

        <div className="flex items-center justify-between flex-wrap gap-2">
          <span className="text-[length:0.88rem] text-fg-normal">
            {t('admin.checkInDetail.status')}: <strong style={{ color: isPaid ? 'var(--ac-fg-success-bright)' : 'var(--ac-fg-attention)' }}>{t(`public.myBooking.status.${participant.status}`, { defaultValue: participant.status })}</strong>
          </span>
          {!isPaid && canEditTickets && (
            <button onClick={() => onMarkPaid(waived)} disabled={markPaidPending}
              className="py-[0.4rem] px-[0.8rem] rounded-[6px] text-[length:0.82rem] font-semibold bg-ac-info-line border border-ac-info-strong text-fg-info" style={{ cursor: markPaidPending ? 'default' : 'pointer' }}>
              {markPaidPending ? t('admin.common.saving') : t('admin.checkInDetail.markPaid')}
            </button>
          )}
        </div>
        {hasSurcharge && canEditTickets && !surchargePaid && (
          <label className="flex items-center gap-[0.4rem] mt-[0.6rem] text-[length:0.82rem] text-fg-warning-soft">
            <input type="checkbox" checked={waiveSurcharge} onChange={e => setWaiveSurcharge(e.target.checked)} />
            {t('admin.checkInDetail.waiveSurcharge', { amount: amount(participant.onSitePaymentSurchargeAmount!) })}
          </label>
        )}
        {!isPaid && !canEditTickets && (
          <p className="text-[length:0.78rem] text-fg-subtle mt-2">
            {t('admin.checkInDetail.noPermissionHint')}
          </p>
        )}
      </div>

      {onSite ? <>
        {held > 0 && (
          <div className="bg-ac-warning-bg border border-ac-warning-line rounded-[8px] py-3 px-4 mb-3 flex flex-col gap-2">
            <div className="text-[length:0.85rem] text-fg-warning flex justify-between">
              <span>{t('admin.checkInDetail.depositHeld')}</span><span>{euro(held)}</span>
            </div>
            <label className="flex items-center justify-between gap-2 text-[length:0.85rem] text-fg-normal">
              {t('admin.checkInDetail.depositReturned')}
              <input value={returnInput} onChange={e => setReturnInput(e.target.value)} inputMode="decimal"
                className="w-[100px] py-[0.3rem] px-2 rounded-[6px] bg-ac-bg! text-fg-strong! text-right" style={{ border: `1px solid ${returnValid ? 'var(--ac-line)' : 'var(--ac-danger-strong)'}` }} />
            </label>
            {needsNote && (
              <input value={depositNote} onChange={e => setDepositNote(e.target.value)} placeholder={t('admin.checkInDetail.depositNote')}
                className="py-[0.4rem] px-[0.6rem] rounded-[6px] bg-ac-bg! text-fg-strong! text-[length:0.85rem]!" style={{ border: `1px solid ${depositNote.trim() ? 'var(--ac-line)' : 'var(--ac-danger-strong)'}` }} />
            )}
          </div>
        )}
        <button onClick={() => held > 0 ? onCheckout(returned, needsNote ? depositNote.trim() : undefined) : onCheckout()}
          disabled={!canLeave || checkinPending}
          title={!checkoutEnabled ? t('admin.eventCheckIn.checkoutLocked') : undefined}
          className="w-full p-[0.85rem] rounded-[8px] text-[length:1rem] font-bold" style={{ cursor: !canLeave || checkinPending ? 'default' : 'pointer', background: canLeave ? 'var(--ac-warning-bg-strong)' : 'var(--ac-raised)', border: `1px solid ${canLeave ? 'var(--ac-warning-strong)' : 'var(--ac-line-soft)'}`, color: canLeave ? 'var(--ac-fg-warning-bright)' : 'var(--ac-fg-faint)' }}>
          {checkinPending ? t('admin.common.saving') : t('admin.eventCheckIn.leave')}
        </button>
        {canCheckout && (
          <div className="text-center mt-2">
            <button onClick={onUndoCheckin} disabled={checkinPending}
              className="bg-transparent border-0 text-[length:0.78rem] text-fg-muted underline" style={{ cursor: checkinPending ? 'default' : 'pointer' }}>
              {t('admin.checkInDetail.checkOut')}
            </button>
          </div>
        )}
      </> : (
        <button onClick={onCheckin} disabled={!isPaid || checkinPending}
          title={!isPaid ? t('admin.checkInDetail.onlyAfterPayment') : undefined}
          className="w-full p-[0.7rem] rounded-[8px] text-[length:0.95rem] font-bold" style={{ cursor: !isPaid || checkinPending ? 'default' : 'pointer', background: isPaid ? 'var(--ac-success-bg-strong)' : 'var(--ac-raised)', border: `1px solid ${isPaid ? 'var(--ac-success-strong)' : 'var(--ac-line-soft)'}`, color: isPaid ? 'var(--ac-fg-success-bright)' : 'var(--ac-fg-faint)' }}>
          {checkinPending ? t('admin.common.saving')
            : participant.checkedOut ? t('admin.eventCheckIn.checkInAgain') : t('admin.checkInDetail.checkIn')}
        </button>
      )}
    </Modal>
  )
}
