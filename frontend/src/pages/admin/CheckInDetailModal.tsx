import { useState } from 'react'
import { useTranslation } from 'react-i18next'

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
    <div style={{ display: 'grid', gridTemplateColumns: '120px minmax(0, 1fr)', gap: '0.5rem', padding: '0.35rem 0', borderBottom: '1px solid var(--ac-1e1e1e,#1e1e1e)' }}>
      <span style={{ color: 'var(--acf-666666,#666666)', fontSize: '0.82rem' }}>{label}</span>
      <span style={{ color: 'var(--acf-dddddd,#dddddd)', fontSize: '0.88rem', overflowWrap: 'anywhere', minWidth: 0 }}>{value}</span>
    </div>
  )
}

export function CheckInDetailModal({
  participant, canCheckout, canEditTickets, markPaidPending, checkinPending, checkoutEnabled, onMarkPaid, onCheckin, onUndoCheckin, onCheckout, onClose,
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
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', zIndex: 300, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: '1rem' }}
      onClick={onClose}>
      <div style={{ background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 10, padding: '1.5rem', width: '100%', maxWidth: 460, maxHeight: '90dvh', overflowY: 'auto' }}
        onClick={e => e.stopPropagation()}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: '0.75rem', marginBottom: '1rem' }}>
          <div style={{ minWidth: 0 }}>
            <h2 style={{ fontSize: '1.1rem', fontWeight: 700, color: 'var(--acf-e8e8e8,#e8e8e8)' }}>
              {participant.firstName} {participant.lastName}
            </h2>
            {participant.ticketNumber != null && (
              <span style={{ fontSize: '0.8rem', color: 'var(--acf-666666,#666666)' }}>{t('admin.checkInDetail.ticketNumber', { number: participant.ticketNumber })}</span>
            )}
          </div>
          <button onClick={onClose} style={{ background: 'transparent', border: 0, color: 'var(--acf-888888,#888888)', fontSize: '1.3rem', cursor: 'pointer', lineHeight: 1, padding: '0.25rem', margin: '-0.25rem' }}>✕</button>
        </div>

        <div style={{ marginBottom: '1rem' }}>
          <Detail label={t('admin.checkInDetail.character')} value={participant.characterName || '—'} />
          <Detail label={t('admin.checkInDetail.ticketType')} value={participant.category} />
          <Detail label={t('admin.checkInDetail.seat')} value={participant.assignedRoom || '—'} />
          {participant.assignedGroup && <Detail label={t('admin.checkInDetail.group')} value={participant.assignedGroup} />}
          <Detail label={t('admin.checkInDetail.email')} value={participant.email} />
          {participant.importantInfo && <Detail label={t('admin.checkInDetail.importantInfo')} value={participant.importantInfo} />}
        </div>

        <div style={{ background: 'var(--ac-0d0d0d,#0d0d0d)', border: '1px solid var(--ac-222222,#222222)', borderRadius: 8, padding: '0.75rem 1rem', marginBottom: '1rem' }}>
          {priceItems.map((item, i) => (
            <div key={i} data-price-item style={{ fontSize: '0.85rem', color: 'var(--acf-aaaaaa,#aaaaaa)', display: 'flex', justifyContent: 'space-between', gap: '0.75rem', padding: '0.1rem 0' }}>
              <span style={{ minWidth: 0, overflowWrap: 'anywhere' }}>{item.name}</span><span style={{ whiteSpace: 'nowrap' }}>{item.price < 0 ? '−' : ''}{Math.abs(item.price).toFixed(2)}&nbsp;€</span>
            </div>
          ))}
          {hasSurcharge && (
            <div style={{ fontSize: '0.85rem', display: 'flex', justifyContent: 'space-between', padding: '0.1rem 0', color: waived ? 'var(--acf-666666,#666666)' : 'var(--acf-aaaaaa,#aaaaaa)', textDecoration: waived ? 'line-through' : 'none' }}>
              <span>{t('admin.checkInDetail.cashSurcharge')}</span><span>{surchargeAmount.toFixed(2)}&nbsp;€</span>
            </div>
          )}
          {hasDeposit && (
            <div style={{ fontSize: '0.85rem', display: 'flex', justifyContent: 'space-between', padding: '0.1rem 0', color: 'var(--acf-aaaaaa,#aaaaaa)' }}>
              <span>{t('admin.checkInDetail.deposit')}</span><span>{depositAmount.toFixed(2)}&nbsp;€</span>
            </div>
          )}
          <div style={{ fontSize: '0.9rem', fontWeight: 700, color: 'var(--acf-e8e8e8,#e8e8e8)', display: 'flex', justifyContent: 'space-between', padding: '0.3rem 0', marginTop: '0.15rem', borderTop: '1px solid var(--ac-222222,#222222)' }}>
            <span>{t('admin.checkInDetail.amountDue')}</span><span>{dueAmount.toFixed(2)}&nbsp;€</span>
          </div>
          <div style={{ fontSize: '0.9rem', fontWeight: 700, color: paidAmount > 0 ? 'var(--acf-88ff88,#88ff88)' : 'var(--acf-888888,#888888)', display: 'flex', justifyContent: 'space-between', padding: '0.1rem 0 0.6rem' }}>
            <span>{t('admin.checkInDetail.amountPaid')}</span><span>{paidAmount.toFixed(2)}&nbsp;€</span>
          </div>
          {!isPaid && paidAmount > 0 && (
            <div data-amount-open style={{ fontSize: '0.95rem', fontWeight: 700, color: 'var(--acf-ffcc66,#ffcc66)', display: 'flex', justifyContent: 'space-between', padding: '0 0 0.6rem', marginTop: '-0.45rem' }}>
              <span>{t('admin.checkInDetail.amountOpen')}</span><span>{openAmount.toFixed(2)}&nbsp;€</span>
            </div>
          )}

          <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: '0.5rem' }}>
            <span style={{ fontSize: '0.88rem', color: 'var(--acf-cccccc,#cccccc)' }}>
              {t('admin.checkInDetail.status')}: <strong style={{ color: isPaid ? 'var(--acf-88ff88,#88ff88)' : 'var(--acf-ffaa88,#ffaa88)' }}>{t(`public.myBooking.status.${participant.status}`, { defaultValue: participant.status })}</strong>
            </span>
            {!isPaid && canEditTickets && (
              <button onClick={() => onMarkPaid(waived)} disabled={markPaidPending}
                style={{ padding: '0.4rem 0.8rem', borderRadius: 6, fontSize: '0.82rem', fontWeight: 600, cursor: markPaidPending ? 'default' : 'pointer', background: 'var(--ac-1a3060,#1a3060)', border: '1px solid var(--ac-2a50a0,#2a50a0)', color: 'var(--acf-88aaff,#88aaff)' }}>
                {markPaidPending ? t('admin.common.saving') : t('admin.checkInDetail.markPaid')}
              </button>
            )}
          </div>
          {hasSurcharge && canEditTickets && !surchargePaid && (
            <label style={{ display: 'flex', alignItems: 'center', gap: '0.4rem', marginTop: '0.6rem', fontSize: '0.82rem', color: 'var(--acf-ccccaa,#ccccaa)' }}>
              <input type="checkbox" checked={waiveSurcharge} onChange={e => setWaiveSurcharge(e.target.checked)} />
              {t('admin.checkInDetail.waiveSurcharge', { amount: participant.onSitePaymentSurchargeAmount!.toFixed(2) })}
            </label>
          )}
          {!isPaid && !canEditTickets && (
            <p style={{ fontSize: '0.78rem', color: 'var(--acf-666666,#666666)', marginTop: '0.5rem' }}>
              {t('admin.checkInDetail.noPermissionHint')}
            </p>
          )}
        </div>

        {onSite ? <>
          {held > 0 && (
            <div style={{ background: 'var(--ac-1a1408,#1a1408)', border: '1px solid var(--ac-4a3a1a,#4a3a1a)', borderRadius: 8, padding: '0.75rem 1rem', marginBottom: '0.75rem', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
              <div style={{ fontSize: '0.85rem', color: 'var(--acf-d8b870,#d8b870)', display: 'flex', justifyContent: 'space-between' }}>
                <span>{t('admin.checkInDetail.depositHeld')}</span><span>{held.toFixed(2)}&nbsp;€</span>
              </div>
              <label style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: '0.5rem', fontSize: '0.85rem', color: 'var(--acf-cccccc,#cccccc)' }}>
                {t('admin.checkInDetail.depositReturned')}
                <input value={returnInput} onChange={e => setReturnInput(e.target.value)} inputMode="decimal"
                  style={{ width: 100, padding: '0.3rem 0.5rem', borderRadius: 6, background: 'var(--ac-0d0d0d,#0d0d0d)', border: `1px solid ${returnValid ? 'var(--ac-333333,#333333)' : 'var(--ac-a04040,#a04040)'}`, color: 'var(--acf-e8e8e8,#e8e8e8)', textAlign: 'right' }} />
              </label>
              {needsNote && (
                <input value={depositNote} onChange={e => setDepositNote(e.target.value)} placeholder={t('admin.checkInDetail.depositNote')}
                  style={{ padding: '0.4rem 0.6rem', borderRadius: 6, background: 'var(--ac-0d0d0d,#0d0d0d)', border: `1px solid ${depositNote.trim() ? 'var(--ac-333333,#333333)' : 'var(--ac-a04040,#a04040)'}`, color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.85rem' }} />
              )}
            </div>
          )}
          <button onClick={() => held > 0 ? onCheckout(returned, needsNote ? depositNote.trim() : undefined) : onCheckout()}
            disabled={!canLeave || checkinPending}
            title={!checkoutEnabled ? t('admin.eventCheckIn.checkoutLocked') : undefined}
            style={{
              width: '100%', padding: '0.85rem', borderRadius: 8, fontSize: '1rem', fontWeight: 700,
              cursor: !canLeave || checkinPending ? 'default' : 'pointer',
              background: canLeave ? 'var(--ac-3a2a10,#3a2a10)' : 'var(--ac-1a1a1a,#1a1a1a)', border: `1px solid ${canLeave ? 'var(--ac-8a6a2a,#8a6a2a)' : 'var(--ac-2a2a2a,#2a2a2a)'}`, color: canLeave ? 'var(--acf-f0c870,#f0c870)' : 'var(--acf-555555,#555555)',
            }}>
            {checkinPending ? t('admin.common.saving') : t('admin.eventCheckIn.leave')}
          </button>
          {canCheckout && (
            <div style={{ textAlign: 'center', marginTop: '0.5rem' }}>
              <button onClick={onUndoCheckin} disabled={checkinPending}
                style={{ background: 'transparent', border: 0, fontSize: '0.78rem', color: 'var(--acf-888888,#888888)', textDecoration: 'underline', cursor: checkinPending ? 'default' : 'pointer' }}>
                {t('admin.checkInDetail.checkOut')}
              </button>
            </div>
          )}
        </> : (
          <button onClick={onCheckin} disabled={!isPaid || checkinPending}
            title={!isPaid ? t('admin.checkInDetail.onlyAfterPayment') : undefined}
            style={{
              width: '100%', padding: '0.7rem', borderRadius: 8, fontSize: '0.95rem', fontWeight: 700,
              cursor: !isPaid || checkinPending ? 'default' : 'pointer',
              background: isPaid ? 'var(--ac-1a3a1a,#1a3a1a)' : 'var(--ac-1a1a1a,#1a1a1a)',
              border: `1px solid ${isPaid ? 'var(--ac-3a7a3a,#3a7a3a)' : 'var(--ac-2a2a2a,#2a2a2a)'}`,
              color: isPaid ? 'var(--acf-88ff88,#88ff88)' : 'var(--acf-555555,#555555)',
            }}>
            {checkinPending ? t('admin.common.saving')
              : participant.checkedOut ? t('admin.eventCheckIn.checkInAgain') : t('admin.checkInDetail.checkIn')}
          </button>
        )}
      </div>
    </div>
  )
}
