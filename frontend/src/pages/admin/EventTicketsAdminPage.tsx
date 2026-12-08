import { useState, useCallback, useMemo, useRef, type ReactNode } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { feeText, PHASE_COLORS } from '../../utils/cancellationPolicy'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import { applicationState } from '../../utils/applicationState'
import ApplicationDecision from '../../components/admin/ApplicationDecision'
import { GroupsModal } from '../../components/GroupsModal'
import BankSyncLink from '../../components/BankSyncLink'
import { RegistrationMailLog } from './RegistrationMailLog'
import { CharacterHistoryModal } from './CharacterHistory'
import { downloadInvoicePdf } from './pdf/invoicePdf'
import type { InvoiceData } from './pdf/types'
import { useIsMobile } from '../../hooks/useIsMobile'
import type { GroupScheme } from '../../utils/groupColors'
import { groupKey } from '../../utils/groupColors'
import type { CampGroup } from '../../types/campGroups'
import { CampBadge } from '../../components/CampBadge'
import { useTheme } from '../../context/ThemeContext'
import { EventRight, useEventAccess, useGlobalRoles } from '../../hooks/useEventAccess'
import { euro } from '../../utils/money'
import { uiLocale } from '../../utils/format'

// Pastellfarben für dunkle Themes, gesättigte Dunkelfarben für helles Theme
const STATUS_COLORS_DARK: Record<string, string> = {
  Pending:        'var(--acf-ffaa88,#ffaa88)',
  Confirmed:      'var(--acf-88aaff,#88aaff)',
  Waitlisted:     'var(--acf-dddd44,#dddd44)',
  Paid:           'var(--acf-66dd66,#66dd66)',
  PartialPayment: 'var(--acf-88cc88,#88cc88)',
  Cancelled:      'var(--acf-ff6666,#ff6666)',
  Transferred:    'var(--acf-9cc3ef,#9cc3ef)',
}
const STATUS_COLORS_LIGHT: Record<string, string> = {
  Pending:        '#a23c0c',
  Confirmed:      '#1a3acc',
  Waitlisted:     '#6e5600',
  Paid:           '#1a6a1a',
  PartialPayment: '#236623',
  Cancelled:      '#bb1111',
  Transferred:    '#1f5f9a',
}

// "Transferred" (Ticket an eine Ersatzperson übertragen) für Anzeige, Filter und Zähler; setzen lässt es sich nur über die
// Übertragung, nicht über die Statusauswahl
const STATUS_VALUES = ['Pending', 'Confirmed', 'Waitlisted', 'Paid', 'PartialPayment', 'Cancelled', 'Transferred']

// Blacklist-Markierung: rot, solange nicht bestätigt; gelb, wenn die Orga trotz Treffer bestätigt hat (auch bezahlt/angezahlt)
const BLACKLIST_RED = { badge: '#b01818', badgeText: '#fff', border: '#c03030', noticeBg: 'var(--ac-3a0e0e,#3a0e0e)', noticeText: 'var(--acf-ffd0d0,#ffd0d0)', link: '#ffb0b0', muted: 'var(--acf-e0a0a0,#e0a0a0)' }
const BLACKLIST_YELLOW = { badge: 'var(--ac-c9a227,#c9a227)', badgeText: 'var(--acf-1a1400,#1a1400)', border: 'var(--ac-b8961e,#b8961e)', noticeBg: 'var(--ac-2e2608,#2e2608)', noticeText: 'var(--acf-f3e2a8,#f3e2a8)', link: 'var(--acf-f0d270,#f0d270)', muted: 'var(--acf-d8c47a,#d8c47a)' }
const blacklistColors = (status: string) =>
  status === 'Confirmed' || status === 'Paid' || status === 'PartialPayment' ? BLACKLIST_YELLOW : BLACKLIST_RED
// Für diese Status vergibt der Server eine neue Rechnungsnummer (InvoiceService.InvoiceableStatuses)
const INVOICEABLE_STATUSES = ['Confirmed', 'PartialPayment', 'Paid']

const APP_COLORS_DARK: Record<string, string> = {
  Pending:  'var(--acf-ddaa22,#ddaa22)',
  Accepted: 'var(--acf-66dd66,#66dd66)',
  Rejected: 'var(--acf-ff6666,#ff6666)',
}
const APP_COLORS_LIGHT: Record<string, string> = {
  Pending:  '#8a6000',
  Accepted: '#1a6a1a',
  Rejected: '#bb1111',
}


type SortField = 'name' | 'category' | 'group' | 'room' | 'status' | 'date'

interface Application {
  id: string
  title?: string | null
  status: string
  isAdmitted?: boolean
  reviewNote?: string
  createdAt: string
  characterType: string
  imageUrls?: string[]
}

interface Registration {
  id: string
  firstName: string
  lastName: string
  email: string
  address: string
  birthDate: string
  participantCategoryId: string
  agbAccepted: boolean
  importantInfo?: string
  categoryInfo?: string
  additionalBookingIdsJson?: string
  characterName?: string
  characterGroup?: string
  characterDescription?: string
  characterType?: string
  characterImageUrl?: string
  // Charakterdaten selbst anpassen: null = wie die Veranstaltung, sonst freigeschaltet (true) oder gesperrt (false)
  characterEditOverride?: boolean | null
  // Letzte eigene Änderung der Person, bis die Orga sie im Verlauf abhakt
  characterChangedAt?: string | null
  status: string
  transferNote?: string
  assignedGroup?: string
  /** Nur die von Hand gesetzte Lagergruppe; die wirksame steht in campByRegistration */
  campGroupId?: string | null
  assignedRoom?: string
  paidAmount?: number
  paidSurcharge?: number | null
  paidDeposit?: number | null
  depositReturned?: number | null
  depositNote?: string | null
  // Rechnungsnummer, sobald eine Rechnung erstellt wurde (bleibt danach gleich)
  invoiceNumber?: string | null
  discountLabel?: string | null
  discountAmount?: number | null
  // Einzelne Rabatte (Summe in discountAmount); reason = Begründung bei "für Rabatt bewerben"
  discounts?: RegistrationDiscountRow[]
  lateFeeAmount?: number | null
  lateFeeAppliedAt?: string | null
  // Fällig gebliebene Gebühr selbst stornierter Zusatzbuchungen (Storno nach der kostenfreien Stufe)
  addonCancellationFee?: number | null
  invalidatedAt?: string | null
  invalidReason?: string | null
  checkedIn?: boolean
  checkedInAt?: string | null
  checkedOut?: boolean
  checkedOutAt?: string | null
  cryptCode: string
  ticketNumber?: number
  createdAt: string
  isDeleted: boolean
  deletedAt?: string
  customFieldAnswersJson?: string | null
  applicationRequestedAt?: string | null
  // Beginn der Zahlungsfrist (Bestätigung oder Zahlungsaufforderung von Hand), null = läuft noch nicht
  paymentPeriodStartedAt?: string | null
  // Beginn der Widerrufs-/Stornofristen "seit Bestätigung"/"seit Zahlung" (null bei Altdaten)
  confirmedAt?: string | null
  paidAt?: string | null
  // Storno: wann, durch die Teilnehmenden selbst ("Meine Buchung"), ob in der Stufe "kostenfrei" (volle Rückzahlung;
  // Feldname aus der früheren Widerrufsfrist) und die Stornogebühr der Stufe "gegen Gebühr"
  cancelledAt?: string | null
  cancelledBySelf?: boolean
  cancelledAsWithdrawal?: boolean
  cancellationFee?: number | null
  // Ticketübertragung: angefragt (Link an die Ersatzperson), Verweise zwischen altem und neuem Ticket
  transferRequestName?: string | null
  transferRequestEmail?: string | null
  transferRequestedAt?: string | null
  transferredFromId?: string | null
  transferredToId?: string | null
  // Link zum Übernahme-Formular ist verschickt und noch nicht benutzt
  transferLinkOpen?: boolean
  // Maßgebliche Bewerbung (zugelassen, sonst neueste angenommene, in Prüfung oder abgelehnte)
  application?: Application
  // Alle Bewerbungen der Anmeldung in der Reihenfolge des Einreichens
  applications?: Application[]
  selfServiceAddons?: SelfServiceAddon[]
}

// Bewerbungen eines Tickets: Ist eine zugelassen, ist nichts mehr offen. Sonst kann neben einer angenommenen noch eine auf ihre
// Prüfung warten, dann gilt beides, damit sie nicht untergeht.
function ticketApplications(r: Registration) {
  const apps = r.applications ?? (r.application ? [r.application] : [])
  const admitted = apps.some(a => a.isAdmitted)
  return {
    admitted,
    pending: !admitted && apps.some(a => a.status === 'Pending'),
    admissionOpen: !admitted && apps.some(a => a.status === 'Accepted'),
  }
}

interface EditForm {
  firstName: string
  lastName: string
  email: string
  address: string
  birthDate: string
  participantCategoryId: string
  importantInfo: string
  categoryInfo: string
  additionalBookingIds: string[]
  characterName: string
  characterGroup: string
  characterDescription: string
  transferNote: string
  // Rabatte: welche bleiben (Ids der Anmeldungs-Rabatte) und welche Rabattoptionen die Orga hinzufügt
  keepDiscountIds: string[]
  addDiscountOptionIds: string[]
}

// code = eingelöster Rabattcode (nur bei Optionen, die per Code freigeschaltet wurden)
interface RegistrationDiscountRow { id: string; discountOptionId?: string | null; label: string; amount: number; reason?: string | null; code?: string | null }
interface TicketsDiscountOption { id: string; label: string; amount?: number | null; perCategory: boolean; requiresReason: boolean; categoryAmounts: Record<string, number> }

interface AddonCapacity {
  totalCapacity: number | null
  isAvailableForSelfService: boolean
  bookedCount: number
  waitlistedCount: number
}

interface SelfServiceAddon {
  additionalBookingId: string
  status: string
  waitlistPosition?: number | null
  /** Wann über "Meine Buchung" nachgebucht wurde */
  createdAt?: string
}

interface CategoryPerm {
  categoryId: string
  canView: boolean
  canConfirm: boolean
  canManageApplications: boolean
  canMarkPaid: boolean
  canCancel: boolean
}

interface UserPermissions {
  isAdmin: boolean
  canViewAll: boolean
  canManageAllRegistrations: boolean
  canManageAllApplications: boolean
  canManageAllPayments: boolean
  canManageDistribution: boolean
  canEditLocations: boolean
  canManageInfomails?: boolean
  ticketPermissions: CategoryPerm[]
}

interface EventData {
  campGroups?: CampGroup[]
  campByRegistration?: Record<string, string>
  title: string
  slug: string
  // Bewerbungsveranstaltung: eingegangene Anmeldungen belegen noch keinen Platz
  isApplicationEvent?: boolean
  totalCapacity?: number
  showFreeSlots?: boolean
  freeSlots?: number | null
  categories: Record<string, string>
  categoryPrices: Record<string, number>
  categoryCapacities?: Record<string, number>
  additionalBookings: Record<string, string>
  additionalBookingPrices: Record<string, number>
  addonCapacities?: Record<string, AddonCapacity>
  registrations: Registration[]
  characterTypes: string[]
  // Was die Veranstaltung für Tickets ohne eigene Einstellung erlaubt (Charakterdaten anpassen)
  characterEditByEvent?: boolean
  registrationFields?: Array<{ id: string; label: string; fieldType: string }>
  // Zahlungsziel je Anmeldung (PaymentDue im Backend)
  paymentDue?: Record<string, string | null>
  // Fälliger Spätzahlerzuschlag je Anmeldung im Verzug (LateFees im Backend)
  lateFeesDue?: Record<string, number>
  // Storno-Staffel je Anmeldung (CancellationSchedules im Backend)
  cancellationSchedules?: Record<string, TicketCancellation>
  // Rabattoptionen der Veranstaltung (zum Hinzufügen in "Bearbeiten")
  discountOptions?: TicketsDiscountOption[]
  // Blacklist-Treffer je Anmeldung (BlacklistMatcher im Backend); entryId und reason nur für Admins
  blacklistHits?: Record<string, BlacklistHit>
  // Preisstufen: Politik der Veranstaltung und gültiger Ticketpreis je Anmeldung (festgeschrieben oder heutige Stufe)
  paymentPolicy?: string
  ticketPrices?: Record<string, { price?: number | null; locked: boolean; label?: string | null; endsOn?: string | null; nextPrice?: number | null; stageLockedOn?: string | null }> | null
}

interface BlacklistHit { kind: 'email' | 'nameBirthDate' | 'name'; entryId?: string | null; reason?: string | null }

const fmt = (v: number | null | undefined) => v == null ? '—' : euro(v)

// Storno-Staffel eines Tickets: aktuelle Stufe und Stufen mit Ende (lastDay, time nur wenn nicht am Tagesende)
interface TicketCancellation {
  configured: boolean
  phase: 'Open' | 'Free' | 'Fee' | 'Transfer' | 'Closed'
  stages: { phase: 'Free' | 'Fee' | 'Transfer'; lastDay: string; time?: string | null; current: boolean; past: boolean }[]
  feeType?: 'Percent' | 'Fixed' | null
  feeValue?: number | null
}

// Ticket-Detail: Stufen der Storno-Staffel (laufende hervorgehoben), nach einem Storno wer storniert hat, ob kostenfrei
// oder mit welcher Gebühr
function CancellationPanel({ reg, schedule, all, slug, canWrite }: {
  reg: Registration; schedule?: TicketCancellation; all?: Registration[]; slug?: string; canWrite?: boolean
}) {
  const { t, i18n } = useTranslation()
  // "Link erneut schicken" an die Ersatzperson (neuer Link, der vorige wird ungültig)
  const [resend, setResend] = useState<'idle' | 'sending' | 'sent' | 'error'>('idle')
  const [resendError, setResendError] = useState<string | null>(null)
  const resendLink = async () => {
    setResend('sending'); setResendError(null)
    try {
      await apiClient.post(`/events/${slug}/registrations/${reg.id}/transfer-link`)
      setResend('sent')
    } catch (err: unknown) {
      setResendError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? null)
      setResend('error')
    }
  }
  const tc = (key: string, opts?: Record<string, unknown>) => t(`admin.eventTickets.cancellation.${key}`, opts)
  const cancelled = reg.status === 'Cancelled' && reg.cancelledAt
  const showStages = schedule?.configured && !['Cancelled', 'Transferred'].includes(reg.status)
  // Übertragung: angefragt, übernommen von bzw. übertragen an (mit Ticketnummer, falls in der Liste)
  const other = (id?: string | null) => id ? all?.find(r => r.id === id) : undefined
  const label = (r?: Registration) => r ? `${r.ticketNumber != null ? `#${r.ticketNumber} ` : ''}${r.firstName} ${r.lastName}` : '?'
  const linkOpen = reg.transferLinkOpen && reg.transferRequestName && !['Cancelled', 'Transferred'].includes(reg.status)
  const transferLines = [
    reg.transferredFromId ? tc(reg.status === 'Pending' ? 'transferFromPending' : 'transferFrom', { ticket: label(other(reg.transferredFromId)) }) : null,
    reg.transferredToId ? tc('transferTo', { ticket: label(other(reg.transferredToId)) }) : null,
  ].filter(Boolean) as string[]
  if (!cancelled && !showStages && transferLines.length === 0 && !linkOpen) return null
  const fee = schedule?.feeType && schedule.feeValue != null ? feeText({ feeType: schedule.feeType, feeValue: schedule.feeValue }, i18n.language) : null
  const until = (lastDay: string, time?: string | null) => localDay(lastDay).toLocaleDateString(uiLocale()) + (time ? `, ${time}` : '')
  return (
    <div className="text-[0.75rem] mt-2 flex flex-col gap-0.5" style={{ color: 'var(--acf-999999,#999999)' }} data-testid="cancellation-deadlines">
      {cancelled && (
        <div>
          {tc(reg.cancelledBySelf ? 'cancelledBySelf' : 'cancelledByOrga', { date: new Date(reg.cancelledAt!).toLocaleDateString(uiLocale()) })}
          {reg.cancelledAsWithdrawal && (
            <span className="ml-2 font-semibold" style={{ color: 'var(--acf-7fcf7f,#7fcf7f)' }}>{tc('freeMark')}</span>
          )}
          {!reg.cancelledAsWithdrawal && reg.cancellationFee != null && reg.cancellationFee > 0 && (
            <span className="ml-2 font-semibold" style={{ color: 'var(--acf-e0a040,#e0a040)' }}>{tc('feeMark', { fee: fmt(reg.cancellationFee) })}</span>
          )}
        </div>
      )}
      {showStages && schedule!.stages.map(s => (
        <div key={s.phase} className="flex items-center gap-1.5" style={{ opacity: s.past ? 0.55 : 1, fontWeight: s.current ? 600 : 400 }}>
          <span className="inline-block w-2 h-2 rounded-full shrink-0" style={{ background: PHASE_COLORS[s.phase] }} />
          <span>{tc(`stage${s.phase}`, { fee })}: <span style={{ color: 'var(--acf-cccccc,#cccccc)' }}>{tc(s.past ? 'ended' : 'until', { date: until(s.lastDay, s.time) })}</span></span>
        </div>
      ))}
      {showStages && schedule!.phase === 'Closed' && <div style={{ fontWeight: 600 }}>{tc('stageClosed')}</div>}
      {linkOpen && (
        <div className="flex flex-wrap items-center gap-2" style={{ color: 'var(--acf-9cc3ef,#9cc3ef)' }} data-transfer-line>
          <span>{tc('transferDelivered', {
            name: reg.transferRequestName, email: reg.transferRequestEmail ?? '',
            date: reg.transferRequestedAt ? new Date(reg.transferRequestedAt).toLocaleDateString(uiLocale()) : '',
          })}</span>
          {slug && canWrite && (
            <button type="button" onClick={e => { e.stopPropagation(); void resendLink() }} disabled={resend === 'sending'}
              className="px-2 py-0.5 bg-[color:var(--ac-10263a,#10263a)] border border-[color:var(--ac-2a5a8a,#2a5a8a)] rounded text-[color:var(--acf-9cc3ef,#9cc3ef)] text-[0.72rem] font-semibold cursor-pointer disabled:opacity-50">
              {resend === 'sending' ? tc('transferResending') : tc('transferResend')}
            </button>
          )}
          {resend === 'sent' && <span style={{ color: 'var(--acf-88dd88,#88dd88)' }}>{tc('transferResent')}</span>}
          {resend === 'error' && <span style={{ color: 'var(--acf-ff8888,#ff8888)' }}>{resendError ?? tc('transferResendFailed')}</span>}
        </div>
      )}
      {transferLines.map(l => <div key={l} style={{ color: 'var(--acf-9cc3ef,#9cc3ef)' }} data-transfer-line>{l}</div>)}
    </div>
  )
}

type OverdueLevel = 'none' | 'warning' | 'critical'

function localDay(iso: string): Date {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
  return new Date(y, m - 1, d)
}

function getPaymentOverdueLevel(reg: Registration, dueDate: Date | null): OverdueLevel {
  if (!dueDate || reg.isDeleted) return 'none'
  if (['Paid', 'Cancelled', 'Transferred'].includes(reg.status)) return 'none'
  // Fällig am Ende des Zieltags
  const endOfDue = new Date(dueDate.getFullYear(), dueDate.getMonth(), dueDate.getDate() + 1)
  const now = new Date()
  if (now < endOfDue) return 'none'
  const criticalDate = new Date(endOfDue)
  criticalDate.setDate(criticalDate.getDate() + 14)
  return now > criticalDate ? 'critical' : 'warning'
}

// Spätzahlung einer Anmeldung: Die Orga wendet den Zuschlag von Hand an und kann das Ticket für ungültig erklären.
function LatePaymentPanel({ reg, remaining, dueAmount, canFee, canInvalidate, onApply, onRemove, onInvalidate }: {
  reg: Registration
  remaining: number | null
  dueAmount?: number
  canFee: boolean
  canInvalidate: boolean
  onApply: () => void
  onRemove: () => void
  onInvalidate: (reason: string) => void
}) {
  const { t } = useTranslation()
  const [asking, setAsking] = useState(false)
  const [reason, setReason] = useState('')
  const inactive = ['Cancelled', 'Transferred'].includes(reg.status) || reg.isDeleted
  const date = (iso?: string | null) => iso ? new Date(iso).toLocaleDateString(uiLocale()) : ''

  if (reg.invalidatedAt) {
    return (
      <div className="mt-3 px-3 py-2 rounded border border-[color:var(--ac-5a2a2a,#5a2a2a)] bg-[color:var(--ac-1a0d0d,#1a0d0d)] text-[0.8rem]">
        <p className="m-0 font-semibold text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.eventTickets.invalidatedOn', { date: date(reg.invalidatedAt) })}</p>
        {reg.invalidReason && <p className="m-0 mt-1 text-[color:var(--acf-ccaaaa,#ccaaaa)]">{reg.invalidReason}</p>}
        <p className="m-0 mt-1 text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.invalidatedHint')}</p>
      </div>
    )
  }
  const hasFee = (reg.lateFeeAmount ?? 0) > 0
  if (inactive || (!hasFee && !(remaining != null && remaining > 0))) return null

  return (
    <div className="mt-3 px-3 py-2 rounded border border-[color:var(--ac-3a3020,#3a3020)] bg-[color:var(--ac-14110c,#14110c)] text-[0.8rem] flex flex-col gap-2" onClick={e => e.stopPropagation()}>
      <p className="m-0 font-semibold text-[color:var(--acf-c9a66b,#c9a66b)]">{t('admin.eventTickets.lateFeeTitle')}</p>
      {hasFee ? (
        <div className="flex items-center gap-3 flex-wrap">
          <span className="text-[color:var(--acf-dddddd,#dddddd)]">{t('admin.eventTickets.lateFeeApplied', { amount: fmt(reg.lateFeeAmount), date: date(reg.lateFeeAppliedAt) })}</span>
          {canFee && (
            <button onClick={() => { if (confirm(t('admin.eventTickets.lateFeeRemoveConfirm'))) onRemove() }}
              className="text-[color:var(--acf-88aaff,#88aaff)] bg-transparent border border-[color:var(--ac-333344,#333344)] rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.lateFeeRemove')}</button>
          )}
        </div>
      ) : canFee && (dueAmount != null ? (
        <div className="flex items-center gap-3 flex-wrap">
          <span className="text-[color:var(--acf-cccccc,#cccccc)]">{t('admin.eventTickets.lateFeeDue', { amount: fmt(dueAmount) })}</span>
          <button onClick={() => { if (confirm(t('admin.eventTickets.lateFeeApplyConfirm', { amount: fmt(dueAmount) }))) onApply() }}
            className="text-[color:var(--acf-e0a060,#e0a060)] bg-transparent border border-[color:var(--ac-8a5a2a,#8a5a2a)] rounded px-2 py-0.5 cursor-pointer">
            {t('admin.eventTickets.lateFeeApply')}
          </button>
        </div>
      ) : (
        <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.lateFeeNotDue')}</span>
      ))}
      {canInvalidate && (asking ? (
        <div className="flex flex-col gap-1">
          <input value={reason} onChange={e => setReason(e.target.value)} placeholder={t('admin.eventTickets.invalidateReason')} aria-label={t('admin.eventTickets.invalidateReason')}
            className="px-2 py-1 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-[0.8rem]" />
          <p className="m-0 text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.invalidateHint')}</p>
          <div className="flex gap-2">
            <button onClick={() => { onInvalidate(reason); setAsking(false); setReason('') }}
              className="text-[color:var(--acf-ff8888,#ff8888)] bg-transparent border border-[color:var(--ac-6a2a2a,#6a2a2a)] rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.invalidateConfirm')}</button>
            <button onClick={() => setAsking(false)} className="text-[color:var(--acf-888888,#888888)] bg-transparent border border-[color:var(--ac-333333,#333333)] rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.invalidateCancel')}</button>
          </div>
        </div>
      ) : (
        <button onClick={() => setAsking(true)} className="self-start text-[color:var(--acf-cc8888,#cc8888)] bg-transparent border border-[color:var(--ac-4a2a2a,#4a2a2a)] rounded px-2 py-0.5 cursor-pointer">{t('admin.eventTickets.invalidate')}</button>
      ))}
    </div>
  )
}

export default function EventTicketsAdminPage() {
  const { t } = useTranslation()
  const fmtDateTime = (iso?: string) => iso
    ? new Date(iso).toLocaleString(uiLocale(), { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
    : '?'
  // Bei der Anmeldung gewählte Zusatzbuchungen (JSON-Liste an der Anmeldung)
  const registrationAddonIds = (r: { additionalBookingIdsJson?: string }): string[] => {
    if (!r.additionalBookingIdsJson) return []
    try { return JSON.parse(r.additionalBookingIdsJson) as string[] } catch { return [] }
  }
  const { slug } = useParams<{ slug: string }>()
  const isMobile = useIsMobile()
  const qc = useQueryClient()
  const { isLight } = useTheme()
  const roles = useGlobalRoles()
  const access = useEventAccess()
  // Muss mit den Authorize-Attributen der statisch geschützten Registrations-Endpunkte übereinstimmen
  // (Bearbeiten/Löschen/Wiederherstellen/Mails erneut senden/Bewerbung anfordern/Charaktertyp ändern = Admin,Registrar,Ticketverwaltung)
  const canWrite = roles.some(r => ['Admin', 'Registrar', 'Ticketverwaltung'].includes(r)) || access.has(slug, EventRight.Tickets)
  const statusColors = isLight ? STATUS_COLORS_LIGHT : STATUS_COLORS_DARK
  const appColors   = isLight ? APP_COLORS_LIGHT    : APP_COLORS_DARK
  const STATUSES = STATUS_VALUES.map(value => ({ value, label: t(`public.myBooking.status.${value}`) }))
  const statusMap = Object.fromEntries(
    STATUSES.map(s => [s.value, { ...s, color: statusColors[s.value] ?? 'var(--acf-aaaaaa,#aaaaaa)' }])
  )

  const handleExport = async () => {
    const res = await apiClient.get(`/events/${slug}/registrations/export`, { responseType: 'blob' })
    const url = URL.createObjectURL(res.data as Blob)
    const a = document.createElement('a')
    a.href = url
    a.download = t('admin.eventTickets.fileRegistrations', { slug, date: new Date().toISOString().slice(0, 10) })
    a.click()
    URL.revokeObjectURL(url)
  }

  // DSGVO-Auskunft zur Adresse eines Tickets (alle Veranstaltungen, Konto, Mails) — der Server protokolliert jeden Export
  const [dataExportId, setDataExportId] = useState<string | null>(null)
  const handleDataExport = async (id: string, lastName: string) => {
    setDataExportId(id)
    try {
      const res = await apiClient.get(`/events/${slug}/registrations/${id}/data-export`, { responseType: 'blob' })
      const url = URL.createObjectURL(res.data as Blob)
      const a = document.createElement('a')
      a.href = url
      a.download = t('admin.eventTickets.fileDataExport', { name: lastName.toLowerCase().replace(/[^a-z0-9]+/g, '-'), date: new Date().toISOString().slice(0, 10) })
      a.click()
      URL.revokeObjectURL(url)
    } catch {
      alert(t('admin.eventTickets.dataExportFailed'))
    } finally {
      setDataExportId(null)
    }
  }

  // Filters
  const [search, setSearch] = useState('')
  const [filterStatus, setFilterStatus] = useState('all')
  const [filterApp, setFilterApp] = useState('all')
  // Nur Tickets mit offener Markierung "Charakter geändert"; historyId = geöffneter Verlauf
  const [filterCharacter, setFilterCharacter] = useState(false)
  const [historyId, setHistoryId] = useState<string | null>(null)
  const closeHistory = useCallback(() => setHistoryId(null), [])
  const [filterGroup, setFilterGroup] = useState('')
  const [filterRoom, setFilterRoom] = useState('')
  const [filterCategory, setFilterCategory] = useState('')
  // Zusatzbuchung: '' = alle; sonst nur Tickets mit dieser Zusatzbuchung — wahlweise nur die nachgebuchten (über "Meine Buchung")
  const [filterAddon, setFilterAddon] = useState('')
  const [filterAddonSource, setFilterAddonSource] = useState<'all' | 'initial' | 'rebooked'>('all')

  // Sort
  const [sortBy, setSortBy] = useState<SortField>('date')
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('desc')

  // Edit modal
  const [editingId, setEditingId] = useState<string | null>(null)
  const [editForm, setEditForm] = useState<EditForm | null>(null)

  // Row state
  const [expandedId, setExpandedId] = useState<string | null>(null)
  // const [transferInput, setTransferInput] = useState<Record<string, string>>({}) // deaktiviert
  const [filterCamp, setFilterCamp] = useState('')
  const [groupInput, setGroupInput] = useState<Record<string, string>>({})
  // Nur solange getippt wird: Danach zeigt das Feld wieder den Stand vom Server, auch wenn er sich andernorts ändert
  const [paidInput, setPaidInput] = useState<Record<string, string>>({})
  // Preisstufen: Eingangstag für Zahlungen, die hier erfasst werden (Standard heute, nie in der Zukunft)
  const todayIso = (() => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` })()
  const [paidOn, setPaidOn] = useState(todayIso)
  // Eingangstag je Anmeldung (Details): angezeigter Wert während der Eingabe, gespeichert wird verzögert (Tastatureingabe
  // liefert Zwischenstände wie Jahr 0002) und nur für plausible Tage
  const [receivedInput, setReceivedInput] = useState<Record<string, string>>({})
  const receivedTimers = useRef<Record<string, number>>({})
  const clearPaidInput = (id: string) => setPaidInput(({ [id]: _, ...rest }) => rest)
  const [charTypeInput, setCharTypeInput] = useState<Record<string, string>>({})
  const [lightboxUrl, setLightboxUrl] = useState<string | null>(null)
  const [showGroupsModal, setShowGroupsModal] = useState(false)
  const [showDeleted, setShowDeleted] = useState(false)
  const [filterBlacklist, setFilterBlacklist] = useState(false)
  const [deletingId, setDeletingId] = useState<string | null>(null)
  const [deleteWithEmail, setDeleteWithEmail] = useState(false)
  const [groupColorOverrides, setGroupColorOverrides] = useState<Record<string, GroupScheme>>(() => {
    try {
      const raw = localStorage.getItem(`larp_dist_group_colors_${slug}`)
      return raw ? JSON.parse(raw) : {}
    } catch { return {} }
  })

  const { data, isLoading } = useQuery<EventData>({
    queryKey: ['event-tickets', slug],
    queryFn: () => apiClient.get<EventData>(`/events/${slug}/registrations`).then(r => r.data),
    // Änderungen aus der Check-In-App und von anderen Personen erscheinen ohne Neuladen
    refetchInterval: 15_000,
  })

  // Feingranulare, kategoriebasierte Berechtigungen (Status ändern / als bezahlt markieren /
  // Bewerbungen verwalten können pro Rolle auf einzelne Ticketkategorien beschränkt sein)
  const { data: perms } = useQuery<UserPermissions>({
    queryKey: ['my-permissions'],
    queryFn: () => apiClient.get<UserPermissions>('/permissions').then(r => r.data),
  })

  // Rechnung/Quittung (Einstellungen → Tickets) — Knöpfe nur, wenn eingeschaltet und mit dem Recht für Zahlungen
  const { data: invoiceFlags } = useQuery<{ invoicesEnabled: boolean; receiptsEnabled: boolean }>({
    queryKey: ['invoice-flags'],
    queryFn: () => apiClient.get('/invoices/flags').then(r => r.data),
  })
  const [pdfBusy, setPdfBusy] = useState<string | null>(null)
  const [pdfError, setPdfError] = useState<{ id: string; msg: string } | null>(null)
  async function downloadDocument(regId: string, kind: 'invoice' | 'receipt') {
    setPdfBusy(`${regId}:${kind}`)
    setPdfError(null)
    try {
      const url = `/events/${slug}/registrations/${regId}/${kind}`
      const res = kind === 'invoice' ? await apiClient.post<InvoiceData>(url) : await apiClient.get<InvoiceData>(url)
      await downloadInvoicePdf(res.data)
      // Die Rechnungsnummer steht danach an der Anmeldung
      if (kind === 'invoice') qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
    } catch (err: unknown) {
      const msg = (err as { response?: { data?: { error?: string } } })?.response?.data?.error
      setPdfError({ id: regId, msg: msg ?? t('admin.eventTickets.pdfFailed') })
    } finally {
      setPdfBusy(null)
    }
  }

  function canChangeStatus(categoryId: string) {
    if (!perms) return false
    if (perms.canManageAllRegistrations) return true
    return perms.ticketPermissions.some(p => p.categoryId === categoryId && (p.canConfirm || p.canCancel))
  }
  function canChangePayment(categoryId: string) {
    if (!perms) return false
    if (perms.canManageAllPayments) return true
    return perms.ticketPermissions.some(p => p.categoryId === categoryId && p.canMarkPaid)
  }
  function canReviewApplication(categoryId: string) {
    if (!perms) return false
    if (perms.canManageAllApplications) return true
    return perms.ticketPermissions.some(p => p.categoryId === categoryId && p.canManageApplications)
  }

  // Belegte Plätze je Kategorie — Tickets auf der Warteliste belegen keinen Platz und werden getrennt gezählt
  // Bewerbungsveranstaltung: "Eingegangen" belegt noch keinen Platz, erst die Zulassung bestätigt das Ticket (wie der Server)
  const applicationEvent = data?.isApplicationEvent ?? false
  const categoryBooked = useMemo(() => {
    const counts: Record<string, number> = {}
    data?.registrations
      .filter(r => !r.isDeleted && r.status !== 'Cancelled' && r.status !== 'Transferred' && r.status !== 'Waitlisted'
        && !(applicationEvent && r.status === 'Pending'))
      .forEach(r => { counts[r.participantCategoryId] = (counts[r.participantCategoryId] ?? 0) + 1 })
    return counts
  }, [data?.registrations, applicationEvent])
  // Status "Eingegangen": belegt schon einen Platz, kann aber noch ohne Bestätigung bleiben.
  // Platzanzeige: bestätigt (belegt ohne diese) / alle nicht stornierten samt Warteliste / Plätze
  const categoryPending = useMemo(() => {
    const counts: Record<string, number> = {}
    data?.registrations
      .filter(r => !r.isDeleted && r.status === 'Pending')
      .forEach(r => { counts[r.participantCategoryId] = (counts[r.participantCategoryId] ?? 0) + 1 })
    return counts
  }, [data?.registrations])
  const categoryWaitlisted = useMemo(() => {
    const counts: Record<string, number> = {}
    data?.registrations
      .filter(r => !r.isDeleted && r.status === 'Waitlisted')
      .forEach(r => { counts[r.participantCategoryId] = (counts[r.participantCategoryId] ?? 0) + 1 })
    return counts
  }, [data?.registrations])
  // Überbuchen (Warteliste -> bestätigt bei voller Kategorie) dürfen nur Admin und Eventmanager — der Server prüft das auch
  const canOverbook = roles.some(r => r === 'Admin' || r === 'EventManager') || access.has(slug, EventRight.Admin)
  // Überbuchte Zusatzbuchung: die zuletzt gebuchten über der Grenze auf die Warteliste der Zusatzbuchung (mit Rückfrage und Namen)
  async function resolveAddonOverbooking(addonId: string, name: string) {
    try {
      const { data: over } = await apiClient.get<{ firstName: string; lastName: string; rebooked: boolean; bookedAt: string; status: string }[]>(
        `/events/${slug}/registrations/addon-overbooking/${addonId}`)
      if (over.length === 0) return
      const list = over.map(h => `• ${h.firstName} ${h.lastName} — ${h.rebooked ? t('admin.eventTickets.rebookedOn', { date: fmtDateTime(h.bookedAt) }) : t('admin.eventTickets.addonAtRegistration', { date: fmtDateTime(h.bookedAt) })}${h.status === 'Paid' ? ` (${t('admin.eventTickets.addonResolvePaid')})` : ''}`).join('\n')
      if (!confirm(t('admin.eventTickets.addonResolveConfirm', { name, count: over.length, list }))) return
      await apiClient.post(`/events/${slug}/registrations/addon-overbooking/${addonId}/resolve`)
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
    } catch (err: unknown) {
      alert((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.eventTickets.addonResolveFailed'))
    }
  }
  function changeStatus(reg: { id: string; status: string; participantCategoryId: string }, status: string) {
    const occupies = !['Waitlisted', 'Cancelled', 'Transferred'].includes(status) && !(applicationEvent && status === 'Pending')
    const cap = data?.categoryCapacities?.[reg.participantCategoryId]
    const booked = categoryBooked[reg.participantCategoryId] ?? 0
    const takesNewPlace = reg.status === 'Waitlisted' || (applicationEvent && reg.status === 'Pending')
    if (takesNewPlace && occupies && cap != null && booked >= cap) {
      const name = data?.categories[reg.participantCategoryId] ?? ''
      if (!canOverbook) { alert(t('admin.eventTickets.overbookNotAllowed', { name, booked, cap })); return }
      if (!confirm(t('admin.eventTickets.overbookConfirm', { name, booked, cap }))) return
    }
    statusMutation.mutate({ id: reg.id, status })
  }

  const statusMutation = useMutation({
    mutationFn: ({ id, status, transferNote }: { id: string; status: string; transferNote?: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/status`, { status, transferNote }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['registration-mails', slug] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
    onError: (err: unknown) => {
      const msg = (err as { response?: { data?: { error?: string } } })?.response?.data?.error
      if (msg) alert(msg)
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
    },
  })

  const groupMutation = useMutation({
    mutationFn: ({ id, assignedGroup }: { id: string; assignedGroup: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/assigned-group`, { assignedGroup }),
    // Nach dem Neuladen gilt wieder der Wert vom Server (z. B. in der Schreibweise der Gruppenliste)
    onSuccess: async (_res, { id }) => {
      qc.invalidateQueries({ queryKey: ['groups'] })
      await qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      setGroupInput(({ [id]: _, ...rest }) => rest)
    },
  })

  const { data: groupList = [] } = useQuery<string[]>({
    queryKey: ['groups'],
    queryFn: () => apiClient.get<string[]>('/groups').then(r => r.data),
  })

  const campMutation = useMutation({
    mutationFn: ({ id, campGroupId }: { id: string; campGroupId: string | null }) =>
      apiClient.put(`/events/${slug}/camp-groups/registrations/${id}`, { campGroupId }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })

  // Direktes Einchecken aus der Ticketverwaltung (blaues "E"-Flag) — derselbe Endpunkt wie
  // die Check-In-Ansicht/Offline-App, inkl. serverseitigem Bezahlt-Gate (409, falls der
  // Status zwischenzeitlich nicht mehr "Paid" ist).
  const checkinMutation = useMutation({
    mutationFn: (id: string) => apiClient.post(`/checkin/${slug}/participants/${id}/checkin`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
    onError: (err: unknown) => {
      const msg = (err as { response?: { data?: { error?: string } } })?.response?.data?.error
      alert(msg ?? t('admin.eventTickets.checkinFailed'))
    },
  })


  // Fehler zeigen und die Liste neu laden
  const onActionError = (err: unknown) => {
    alert(errorText(err) ?? t('admin.eventTickets.actionFailed'))
    qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
  }
  const lateFeeMutation = useMutation({
    onError: onActionError,
    mutationFn: (id: string) => apiClient.post<{ mailQueued: boolean }>(`/events/${slug}/registrations/${id}/late-fee`),
    onSuccess: res => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      if (!res.data.mailQueued) alert(t('admin.eventTickets.lateFeeNoMail'))
    },
  })
  const removeLateFeeMutation = useMutation({
    onError: onActionError,
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/registrations/${id}/late-fee`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
  })
  const invalidateMutation = useMutation({
    onError: onActionError,
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiClient.post(`/events/${slug}/registrations/${id}/invalidate`, { reason, sendEmail: true }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
  })
  const [overdueResult, setOverdueResult] = useState<{ applied: number; mailsQueued: number } | null>(null)
  const applyOverdueMutation = useMutation({
    onError: onActionError,
    mutationFn: () => apiClient.post<{ applied: number; mailsQueued: number }>(`/events/${slug}/registrations/late-fees/apply-overdue`),
    onSuccess: res => {
      setOverdueResult(res.data)
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
  })

  // receivedOn: Eingangstag nur dieser Anmeldung (Feld in den Details); ohne Angabe gilt das Datum oben über der Liste
  const paidMutation = useMutation({
    onError: onActionError,
    mutationFn: ({ id, paidAmount, receivedOn }: { id: string; paidAmount: number | null; receivedOn?: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/paid-amount`,
        data?.paymentPolicy === 'Stages' ? { paidAmount, paidOn: receivedOn ?? (paidOn || null) } : { paidAmount }),
    onSuccess: async (_, { id }) => {
      await qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      clearPaidInput(id)
    },
  })

  const deleteMutation = useMutation({
    onError: onActionError,
    mutationFn: ({ id, sendEmail }: { id: string; sendEmail: boolean }) =>
      apiClient.delete(`/events/${slug}/registrations/${id}?sendEmail=${sendEmail}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      setDeletingId(null)
      setExpandedId(null)
    },
  })

  const restoreMutation = useMutation({
    onError: onActionError,
    mutationFn: (id: string) => apiClient.post(`/events/${slug}/registrations/${id}/restore`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })

  const charTypeMutation = useMutation({
    mutationFn: ({ id, characterType }: { id: string; characterType: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/character-type`, { characterType }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })

  const characterEditMutation = useMutation({
    mutationFn: ({ id, override }: { id: string; override: boolean | null }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/character-edit`, { override }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
    onError: () => alert(t('admin.characterHistory.editFailed')),
  })

  const reviewMutation = useMutation({
    onError: onActionError,
    mutationFn: ({ appId, ...request }: { appId: string; decision: string; note?: string; admit?: boolean }) =>
      apiClient.patch(`/character-applications/${appId}/status`, request),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })
  const admissionMutation = useMutation({
    onError: onActionError,
    mutationFn: ({ appId, admitted }: { appId: string; admitted: boolean }) =>
      apiClient.put(`/character-applications/${appId}/admission`, { admitted }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })

  const editMutation = useMutation({
    mutationFn: ({ id, form }: { id: string; form: EditForm }) =>
      apiClient.put(`/events/${slug}/registrations/${id}`, {
        ...form,
        birthDate: new Date(form.birthDate).toISOString(),
        transferNote: form.transferNote || null,
      }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      setEditingId(null)
      setEditForm(null)
    },
  })

  const [paymentSentId, setPaymentSentId] = useState<string | null>(null)
  const [paymentErrorMsg, setPaymentErrorMsg] = useState<string | null>(null)
  const [emailSentLabel, setEmailSentLabel] = useState<{ id: string; label: string } | null>(null)

  const paymentRequestMutation = useMutation({
    mutationFn: (id: string) =>
      apiClient.post(`/events/${slug}/registrations/${id}/resend-payment-request`),
    onSuccess: (_, id) => {
      setPaymentSentId(id)
      setPaymentErrorMsg(null)
      // Die erste Zahlungsaufforderung startet die Zahlungsfrist, im Mail-Protokoll steht sie sofort
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['registration-mails', slug, id] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      setTimeout(() => setPaymentSentId(null), 3000)
    },
    onError: (err: unknown) => {
      const msg = (err as { response?: { data?: { error?: string } } })?.response?.data?.error
      setPaymentErrorMsg(msg ?? t('admin.eventTickets.queueFailed'))
      setTimeout(() => setPaymentErrorMsg(null), 5000)
    },
  })

  const [testPayModal, setTestPayModal] = useState<{ regId: string } | null>(null)
  const [testPayEmail, setTestPayEmail] = useState('')
  const [testPaySent, setTestPaySent] = useState(false)
  const [testPayError, setTestPayError] = useState<string | null>(null)

  const testPaymentMutation = useMutation({
    mutationFn: ({ regId, email }: { regId: string; email: string }) =>
      apiClient.post(`/events/${slug}/registrations/${regId}/test-payment-request`, { email }),
    onSuccess: () => {
      setTestPaySent(true)
      setTestPayError(null)
      setTimeout(() => { setTestPaySent(false); setTestPayModal(null); setTestPayEmail('') }, 2500)
    },
    onError: (err: unknown) => {
      const msg = (err as { response?: { data?: { error?: string } } })?.response?.data?.error
      setTestPayError(msg ?? t('admin.eventTickets.sendFailed'))
    },
  })

  const resendConfirmationMutation = useMutation({
    mutationFn: (id: string) =>
      apiClient.post(`/events/${slug}/registrations/${id}/resend-confirmation`),
    onSuccess: (_, id) => {
      setEmailSentLabel({ id, label: t('admin.eventTickets.confirmationQueued') })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      setTimeout(() => setEmailSentLabel(null), 3000)
    },
  })

  const requestApplicationMutation = useMutation({
    mutationFn: (id: string) =>
      apiClient.post(`/events/${slug}/registrations/${id}/request-application`),
    onSuccess: (_, id) => {
      setEmailSentLabel({ id, label: t('admin.eventTickets.applicationRequestQueued') })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      setTimeout(() => setEmailSentLabel(null), 3000)
    },
  })

  // ── Broadcast ────────────────────────────────────────────────────────────────
  const [broadcastTemplateId, setBroadcastTemplateId] = useState('')
  const [broadcastSendToAll, setBroadcastSendToAll] = useState(true)
  const [broadcastResult, setBroadcastResult] = useState<{ queued: number; skipped: number } | null>(null)
  const [broadcastError, setBroadcastError] = useState<string | null>(null)

  const { data: infomailTemplates = [] } = useQuery<{ id: string; name: string }[]>({
    queryKey: ['infomail-templates'],
    queryFn: () => apiClient.get<{ id: string; name: string }[]>('/infomails/templates').then(r => r.data),
    enabled: !!perms?.canManageInfomails || access.has(slug, EventRight.Infomails),
  })

  const broadcastMutation = useMutation({
    mutationFn: ({ templateId, sendToAll }: { templateId: string; sendToAll: boolean }) =>
      apiClient.post<{ queued: number; skipped: number }>(`/events/${slug}/infomail-broadcast`, { templateId, sendToAll }),
    onSuccess: res => {
      setBroadcastResult(res.data)
      setBroadcastError(null)
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
    onError: () => setBroadcastError(t('admin.eventTickets.sendFailed')),
  })

  // ── Infomail an eine einzelne Person (Versand nur Admin, wie der Broadcast) ──
  const canSendInfomail = roles.includes('Admin') || access.has(slug, EventRight.Infomails)
  const [infomailSendMsg, setInfomailSendMsg] = useState<{ ok: boolean; text: string } | null>(null)
  const singleInfomailMutation = useMutation({
    mutationFn: ({ templateId, registrationId }: { templateId: string; registrationId: string }) =>
      apiClient.post<{ queued: number }>(`/events/${slug}/infomail-broadcast`, { templateId, sendToAll: false, registrationIds: [registrationId] }),
    onSuccess: res => {
      setInfomailSendMsg(res.data.queued > 0
        ? { ok: true, text: t('admin.eventTickets.sendToPersonDone') }
        : { ok: false, text: t('admin.eventTickets.sendToPersonEmpty') })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
    onError: () => setInfomailSendMsg({ ok: false, text: t('admin.eventTickets.sendFailed') }),
  })

  // ── Infosammlung-Vorschau ────────────────────────────────────────────────────
  const [infomailOpenId, setInfomailOpenId] = useState<string | null>(null)
  const [infomailPreviewTemplateId, setInfomailPreviewTemplateId] = useState('')
  const [infomailPreview, setInfomailPreview] = useState<{ html: string; templateName: string; ticketType: string } | null>(null)
  const [infomailLoading, setInfomailLoading] = useState(false)

  async function loadInfomailPreview(regId: string, templateId: string) {
    if (!templateId) return
    setInfomailLoading(true)
    setInfomailPreview(null)
    try {
      const res = await apiClient.get<{ html: string; templateName: string; ticketType: string }>(
        `/events/${slug}/registrations/${regId}/infomail-preview`,
        { params: { templateId } }
      )
      setInfomailPreview(res.data)
    } catch { /* ignore */ } finally {
      setInfomailLoading(false)
    }
  }

  function openEdit(reg: Registration) {
    const ids: string[] = reg.additionalBookingIdsJson
      ? (() => { try { return JSON.parse(reg.additionalBookingIdsJson) as string[] } catch { return [] } })()
      : []
    editMutation.reset()   // Fehler vom vorigen Bearbeiten nicht stehen lassen
    setEditForm({
      firstName: reg.firstName, lastName: reg.lastName, email: reg.email,
      address: reg.address, birthDate: reg.birthDate.slice(0, 10),
      participantCategoryId: reg.participantCategoryId, importantInfo: reg.importantInfo ?? '',
      categoryInfo: reg.categoryInfo ?? '',
      additionalBookingIds: ids, characterName: reg.characterName ?? '',
      characterGroup: reg.characterGroup ?? '', characterDescription: reg.characterDescription ?? '',
      transferNote: reg.transferNote ?? '',
      keepDiscountIds: (reg.discounts ?? []).map(d => d.id),
      addDiscountOptionIds: [],
    })
    setEditingId(reg.id)
  }

  const handleGroupColorChange = (g: string, scheme: GroupScheme | null) => {
    setGroupColorOverrides(prev => {
      const next = { ...prev }
      if (scheme === null) delete next[g]
      else next[g] = scheme
      try { localStorage.setItem(`larp_dist_group_colors_${slug}`, JSON.stringify(next)) } catch { /* */ }
      return next
    })
  }

  if (isLoading) return <div className="p-8 text-admin-muted">{t('admin.common.loading')}</div>
  if (!data) return <div className="p-8 text-admin-muted">{t('admin.eventTickets.notFound')}</div>

  const assignedGroups = [...new Set([
    ...data.registrations.map(r => r.assignedGroup).filter((g): g is string => !!g),
    ...data.registrations.map(r => r.characterGroup).filter((g): g is string => !!g),
  ])].sort()
  const campGroups = data.campGroups ?? []
  const campOf = (id: string) => campGroups.find(c => c.id === data.campByRegistration?.[id])
  const assignedRooms = [...new Set(
    data.registrations.map(r => r.assignedRoom).filter((r): r is string => !!r)
  )].sort()
  const usedCategoryIds = [...new Set(data.registrations.map(r => r.participantCategoryId))]

  const filtered = data.registrations.filter(r => {
    if (r.isDeleted && !showDeleted) return false
    const q = search.toLowerCase()
    const matchSearch = !search
      || r.firstName.toLowerCase().includes(q)
      || r.lastName.toLowerCase().includes(q)
    const matchStatus = filterStatus === 'all' || r.status === filterStatus
    const matchGroup = (!filterGroup || (r.assignedGroup ?? '') === filterGroup)
      && (!filterCamp || (filterCamp === 'none' ? !campOf(r.id) : campOf(r.id)?.id === filterCamp))
    const matchRoom = !filterRoom || (r.assignedRoom ?? '') === filterRoom
    const matchCategory = !filterCategory || r.participantCategoryId === filterCategory
    const addonInitial = !!filterAddon && registrationAddonIds(r).includes(filterAddon)
    const addonRebooked = !!filterAddon && (r.selfServiceAddons ?? []).some(sa => sa.additionalBookingId === filterAddon)
    const matchAddon = !filterAddon
      || (filterAddonSource === 'all' && (addonInitial || addonRebooked))
      || (filterAddonSource === 'initial' && addonInitial)
      || (filterAddonSource === 'rebooked' && addonRebooked)
    const requestedNotSubmitted = !r.application && !!r.applicationRequestedAt
    const matchApp = filterApp === 'all'
      || (filterApp === 'none' && !r.application && !r.applicationRequestedAt)
      || (filterApp === 'Pending' && (ticketApplications(r).pending || requestedNotSubmitted))
      || (filterApp === 'AdmissionOpen' && ticketApplications(r).admissionOpen)
      || (filterApp === 'Admitted' && ticketApplications(r).admitted)
      || (filterApp === 'Rejected' && r.application?.status === 'Rejected')
    const matchBlacklist = !filterBlacklist || !!data.blacklistHits?.[r.id]
    const matchCharacter = !filterCharacter || !!r.characterChangedAt
    return matchSearch && matchStatus && matchGroup && matchRoom && matchCategory && matchApp && matchAddon && matchBlacklist && matchCharacter
  })
  // Nur nachgebuchte: die jüngste Nachbuchung zuerst — so sieht man, wer zuletzt (über die Grenze) gebucht hat.
  const rebookedAt = (r: Registration) => (r.selfServiceAddons ?? []).find(sa => sa.additionalBookingId === filterAddon)?.createdAt ?? ''

  function toggleSort(field: SortField) {
    if (sortBy === field) setSortDir(d => d === 'asc' ? 'desc' : 'asc')
    else { setSortBy(field); setSortDir('asc') }
  }

  const sorted = [...filtered].sort((a, b) => {
    if (filterAddon && filterAddonSource === 'rebooked') return rebookedAt(b).localeCompare(rebookedAt(a))
    let cmp = 0
    switch (sortBy) {
      case 'name':     cmp = `${a.lastName}${a.firstName}`.localeCompare(`${b.lastName}${b.firstName}`, uiLocale()); break
      case 'category': cmp = (data.categories[a.participantCategoryId] ?? '').localeCompare(data.categories[b.participantCategoryId] ?? '', uiLocale()); break
      case 'group':    cmp = (a.assignedGroup ?? '￿').localeCompare(b.assignedGroup ?? '￿', uiLocale()); break
      case 'room':     cmp = (a.assignedRoom ?? '￿').localeCompare(b.assignedRoom ?? '￿', uiLocale()); break
      case 'status':   cmp = a.status.localeCompare(b.status); break
      case 'date':     cmp = new Date(a.createdAt).getTime() - new Date(b.createdAt).getTime(); break
    }
    return sortDir === 'asc' ? cmp : -cmp
  })

  const ColHdr = ({ label, field, right }: { label: string; field: SortField; right?: boolean }) => {
    const active = sortBy === field
    return (
      <button onClick={() => toggleSort(field)}
        className={`bg-transparent border-0 p-0 cursor-pointer text-[0.72rem] uppercase tracking-wider whitespace-nowrap ${right ? 'text-right w-full block' : 'text-left'} ${active ? 'text-[color:var(--acf-999999,#999999)]' : 'text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-777777,#777777)]'}`}>
        {label}{active ? (sortDir === 'asc' ? ' ↑' : ' ↓') : ''}
      </button>
    )
  }

  const cols = '262px 125px 150px 145px 62px 94px 80px'

  return (
    <div className="p-4 sm:p-8 w-full max-w-[1100px] mx-auto">
      <div className="flex flex-wrap items-center gap-2 md:gap-3">
        <Link to="/admin/tickets"
          style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>
          ← {t('admin.eventTickets.backToAllEvents')}
        </Link>
        <div className="hidden md:block" style={{ width: 2, height: 24, background: 'var(--ac-555555,#555555)', borderRadius: 1, flexShrink: 0 }} />
        <Link to={`/admin/tickets/${slug}/addons`}
          style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>
          {t('admin.eventTickets.addonBookings')}
        </Link>
        <Link to={`/admin/distribution/${slug}`}
          style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>
          {t('admin.eventTickets.playerDistribution')}
        </Link>
        <button onClick={() => setShowGroupsModal(true)}
          style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', cursor: 'pointer', fontSize: 13, fontWeight: 500, fontFamily: 'inherit' }}>
          {t('admin.playerDistribution.groups')}
        </button>
        <Link to={`/admin/druckvorlagen/${slug}`} target="_blank"
          style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>
          {t('admin.eventTickets.printTemplates')}
        </Link>
        <button onClick={handleExport}
          style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', cursor: 'pointer', fontSize: 13, fontWeight: 500, fontFamily: 'inherit' }}>
          {t('admin.eventTickets.excelExport')}
        </button>
        <BankSyncLink style={{ padding: '6px 16px', background: 'var(--ac-14251a,#14251a)', border: '1px solid var(--ac-2f6a3f,#2f6a3f)', borderRadius: 7, color: 'var(--acf-b8f0c6,#b8f0c6)', textDecoration: 'none', fontSize: 13, fontWeight: 500, whiteSpace: 'nowrap' }} />
      </div>
      <h1 className="text-[1.4rem] font-bold mt-4 mb-3">{data.title}</h1>
      {data.paymentPolicy === 'Stages' && (
        <label className="flex flex-wrap items-center gap-2 mb-4 text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)]" data-paid-on>
          {t('admin.eventTickets.paidOnLabel')}
          <input type="date" value={paidOn} max={todayIso} onChange={e => setPaidOn(e.target.value > todayIso ? todayIso : e.target.value)}
            className="px-2 py-1 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm" />
          <span className="text-[0.78rem] text-[color:var(--acf-777777,#777777)] basis-full">{t('admin.eventTickets.paidOnHint')}</span>
        </label>
      )}
      <div className="flex items-start mb-6">
        <div className="flex flex-col gap-3" style={{ minWidth: isMobile ? 0 : 750, flex: 1 }}>
          <div style={{ display: 'flex', flexDirection: isMobile ? 'column' : 'row', gap: 12, alignItems: 'stretch' }}>
          {data.totalCapacity != null && (
            <div style={{
              flex: 2, padding: '0.5rem 1rem', borderRadius: 6, border: '1px solid',
              borderColor: data.showFreeSlots ? 'var(--ac-4466ff,#4466ff)' : 'var(--ac-444444,#444444)',
              background: data.showFreeSlots ? 'var(--ac-0d1533,#0d1533)' : 'var(--ac-1a1a1a,#1a1a1a)',
            }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12, fontSize: '0.72rem', color: 'var(--acf-888888,#888888)', marginBottom: 6 }}>
                <span style={{ textTransform: 'uppercase', letterSpacing: '0.05em' }}>{t('admin.eventTickets.slotDisplay')}</span>
                <span>{t('admin.eventTickets.slotDisplayLegend')}</span>
              </div>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                <tbody>
                  {Object.entries(data.categories).map(([catId, catName]) => {
                    const cap = data.categoryCapacities?.[catId]
                    const booked = categoryBooked[catId] ?? 0
                    const waiting = categoryWaitlisted[catId] ?? 0
                    const pending = categoryPending[catId] ?? 0
                    // Rot: echt überbucht (mehr bestätigte als Plätze). Gelb: nur über die Warteliste überbucht
                    // (belegt + wartend > Plätze). Volle Kategorie ohne Warteliste: nur fett, ohne Farbe.
                    const over = cap != null && booked > cap
                    const waitOver = !over && cap != null && waiting > 0 && booked + waiting > cap
                    const full = cap != null && booked === cap
                    const color = over ? 'var(--ac-ff7a59,#ff7a59)' : waitOver ? 'var(--ac-e8c060,#e8c060)' : 'var(--ac-e8e8e8,#e8e8e8)'
                    return (
                      <tr key={catId} style={over ? { background: 'var(--ac-ff7a5918,#ff7a5918)' } : waitOver ? { background: 'var(--ac-e8c06014,#e8c06014)' } : undefined}
                        title={over ? t('admin.eventTickets.overbookedTitle', { count: booked - cap! })
                          : waitOver ? t('admin.eventTickets.waitlistOverTitle', { count: booked + waiting - cap! }) : undefined}>
                        <td style={{ color: over ? 'var(--acf-ff9a7f,#ff9a7f)' : waitOver ? 'var(--acf-e8c060,#e8c060)' : 'var(--acf-aaaaaa,#aaaaaa)', paddingRight: 12, paddingBottom: 2, whiteSpace: 'nowrap' }}>{catName}</td>
                        {/* Hinweise in eigener Spalte, damit die Zahlen rechts bündig bleiben */}
                        <td style={{ textAlign: 'right', whiteSpace: 'nowrap', paddingRight: 10 }}>
                          {over && <SeatBadge color="var(--ac-ff7a59,#ff7a59)">{t('admin.eventTickets.overbooked', { count: booked - cap! })}</SeatBadge>}
                          {waiting > 0 && <SeatBadge color="var(--ac-e8c060,#e8c060)">{t('admin.eventTickets.waitlistedCount', { count: waiting })}</SeatBadge>}
                        </td>
                        <td style={{ color, textAlign: 'right', whiteSpace: 'nowrap', fontVariantNumeric: 'tabular-nums', fontWeight: over || waitOver || full ? 700 : 400 }}>
                          {/* Bewerbungsveranstaltung: "belegt" enthält die eingegangenen schon nicht (bestätigt / alle Bewerbungen / Plätze) */}
                          {applicationEvent ? booked : booked - pending}/{applicationEvent ? booked + pending + waiting : booked + waiting}{cap != null ? `/${cap}` : ''}
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
                <tfoot>
                  <tr style={{ borderTop: '1px solid var(--ac-333333,#333333)' }}>
                    <td style={{ color: 'var(--acf-888888,#888888)', paddingRight: 12, paddingTop: 4, fontSize: '0.78rem' }}>{t('admin.eventTickets.total')}</td>
                    <td />
                    <td style={{ color: 'var(--acf-e8e8e8,#e8e8e8)', textAlign: 'right', paddingTop: 4, fontWeight: 600, fontVariantNumeric: 'tabular-nums' }}>
                      {(() => {
                        const booked = Object.values(categoryBooked).reduce((a, b) => a + b, 0)
                        const pending = Object.values(categoryPending).reduce((a, b) => a + b, 0)
                        const waiting = Object.values(categoryWaitlisted).reduce((a, b) => a + b, 0)
                        return applicationEvent
                          ? `${booked}/${booked + pending + waiting}/${data.totalCapacity}`
                          : `${booked - pending}/${booked + waiting}/${data.totalCapacity}`
                      })()}
                    </td>
                  </tr>
                </tfoot>
              </table>
            </div>
          )}
          {/* Spätzahler: Zuschlag aller im Verzug gesammelt anwenden */}
          {(Object.keys(data.lateFeesDue ?? {}).length > 0 || overdueResult != null) && (
            <div style={{ flex: 1, padding: '0.5rem 1rem', borderRadius: 6, border: '1px solid', borderColor: isLight ? '#ccaa88' : 'var(--ac-554433,#554433)', background: isLight ? '#fff8f0' : 'var(--ac-1a1410,#1a1410)' }}>
              <div style={{ fontSize: '0.72rem', color: 'var(--acf-888888,#888888)', textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: 8 }}>
                {t('admin.eventTickets.lateFeeBulkTitle')}
              </div>
              {Object.keys(data.lateFeesDue ?? {}).length > 0 && (
                <button disabled={applyOverdueMutation.isPending}
                  onClick={() => { if (confirm(t('admin.eventTickets.lateFeeBulkConfirm', { count: Object.keys(data.lateFeesDue ?? {}).length }))) applyOverdueMutation.mutate() }}
                  style={{ width: '100%', padding: '5px 0', background: isLight ? '#a86a2a' : 'var(--ac-2a1f10,#2a1f10)', border: '1px solid #8a5a2a', borderRadius: 4, color: isLight ? '#fff' : '#e0a060', fontSize: '0.82rem', cursor: 'pointer' }}>
                  {t('admin.eventTickets.lateFeeBulkButton', { count: Object.keys(data.lateFeesDue ?? {}).length })}
                </button>
              )}
              {overdueResult != null && <p style={{ fontSize: '0.78rem', color: 'var(--acf-77cc77,#77cc77)', margin: '6px 0 0' }}>{t('admin.eventTickets.lateFeeBulkResult', { count: overdueResult.applied, mails: overdueResult.mailsQueued })}</p>}
            </div>
          )}
          {/* Broadcast-Panel */}
          <div style={{ flex: 1, padding: '0.5rem 1rem', borderRadius: 6, border: '1px solid', borderColor: isLight ? '#aaaacc' : 'var(--ac-333344,#333344)', background: isLight ? '#f0f0f8' : 'var(--ac-111a22,#111a22)' }}>
            <div style={{ fontSize: '0.72rem', color: 'var(--acf-888888,#888888)', textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: 8 }}>
              {t('admin.eventTickets.infomailBroadcastTitle')}
            </div>
            {infomailTemplates.length === 0 ? (
              <p style={{ fontSize: '0.8rem', color: 'var(--acf-666666,#666666)', margin: 0 }}>{t('admin.eventTickets.noTemplatesAvailable')}</p>
            ) : (
              <>
                <select
                  value={broadcastTemplateId}
                  onChange={e => { setBroadcastTemplateId(e.target.value); setBroadcastResult(null); setBroadcastError(null) }}
                  className={sel}
                  style={{ width: '100%', marginBottom: 8, fontSize: '0.82rem' }}>
                  <option value="">{t('admin.eventTickets.chooseTemplatePlaceholder')}</option>
                  {infomailTemplates.map(tpl => <option key={tpl.id} value={tpl.id}>{tpl.name}</option>)}
                </select>
                <div style={{ display: 'flex', gap: 12, marginBottom: 8, fontSize: '0.82rem', color: 'var(--acf-aaaaaa,#aaaaaa)' }}>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 4, cursor: 'pointer' }}>
                    <input type="radio" checked={broadcastSendToAll} onChange={() => setBroadcastSendToAll(true)} />
                    {t('admin.eventTickets.all')}
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 4, cursor: 'pointer' }}>
                    <input type="radio" checked={!broadcastSendToAll} onChange={() => setBroadcastSendToAll(false)} />
                    {t('admin.eventTickets.onlyNewRecipients')}
                  </label>
                </div>
                <button
                  disabled={!broadcastTemplateId || broadcastMutation.isPending}
                  onClick={() => { setBroadcastResult(null); setBroadcastError(null); broadcastMutation.mutate({ templateId: broadcastTemplateId, sendToAll: broadcastSendToAll }) }}
                  style={{ width: '100%', padding: '5px 0', background: !broadcastTemplateId || broadcastMutation.isPending ? (isLight ? '#dddddd' : 'var(--ac-1a1a2a,#1a1a2a)') : (isLight ? '#2a4a8a' : 'var(--ac-1a2a4a,#1a2a4a)'), border: '1px solid', borderColor: isLight ? '#5588cc' : '#3a5a8a', borderRadius: 4, color: !broadcastTemplateId ? 'var(--acf-666666,#666666)' : (isLight ? '#fff' : '#88aaff'), fontSize: '0.82rem', cursor: !broadcastTemplateId || broadcastMutation.isPending ? 'default' : 'pointer' }}>
                  {broadcastMutation.isPending ? t('admin.eventTickets.queuing') : t('admin.eventTickets.sendInfomail')}
                </button>
                {broadcastResult && (
                  <p style={{ marginTop: 6, fontSize: '0.78rem', color: 'var(--acf-66aa66,#66aa66)', margin: '6px 0 0' }}>
                    {t('admin.eventTickets.broadcastResult', { queued: broadcastResult.queued, skipped: broadcastResult.skipped })}
                  </p>
                )}
                {broadcastError && (
                  <p style={{ marginTop: 6, fontSize: '0.78rem', color: 'var(--acf-ff8888,#ff8888)', margin: '6px 0 0' }}>{broadcastError}</p>
                )}
              </>
            )}
          </div>
          {Object.keys(data.additionalBookings).length > 0 && (
            <div style={{
              flex: 1, padding: '0.5rem 1rem', borderRadius: 6, border: '1px solid',
              borderColor: isLight ? '#cccccc' : 'var(--ac-444444,#444444)',
              background: isLight ? '#f5f5f5' : 'var(--ac-1a1a1a,#1a1a1a)',
            }}>
              <div style={{ fontSize: '0.72rem', color: 'var(--acf-888888,#888888)', textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: 6 }}>
                {t('admin.eventTickets.addonBookings')}
              </div>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                <tbody>
                  {Object.entries(data.additionalBookings).map(([id, name]) => {
                    const cap = data.addonCapacities?.[id]
                    const bookedCount = cap?.bookedCount ?? 0
                    const waitlistedCount = cap?.waitlistedCount ?? 0
                    // Farben wie in der Platzanzeige: rot = echt überbucht, gelb = nur mit der Warteliste über der Grenze, voll = fett
                    const total = cap?.totalCapacity ?? null
                    const overCount = total != null ? bookedCount - total : 0
                    const over = overCount > 0
                    const waitOver = !over && total != null && waitlistedCount > 0 && bookedCount + waitlistedCount > total
                    const full = total != null && bookedCount === total
                    const color = over ? 'var(--ac-ff7a59,#ff7a59)' : waitOver ? 'var(--ac-e8c060,#e8c060)' : (isLight ? '#222222' : 'var(--ac-e8e8e8,#e8e8e8)')
                    return (
                      <tr key={id} style={over ? { background: 'var(--ac-ff7a5918,#ff7a5918)' } : waitOver ? { background: 'var(--ac-e8c06014,#e8c06014)' } : undefined}
                        title={over ? t('admin.eventTickets.overbookedTitle', { count: overCount })
                          : waitOver ? t('admin.eventTickets.waitlistOverTitle', { count: bookedCount + waitlistedCount - total! }) : undefined}>
                        <td style={{ color: over ? 'var(--acf-ff9a7f,#ff9a7f)' : waitOver ? 'var(--acf-e8c060,#e8c060)' : (isLight ? '#555555' : 'var(--acf-aaaaaa,#aaaaaa)'), paddingRight: 12, paddingBottom: 2, whiteSpace: 'nowrap' }}>{name}</td>
                        <td style={{ textAlign: 'right', whiteSpace: 'nowrap', paddingRight: 10 }}>
                          {over && <SeatBadge color="var(--ac-ff7a59,#ff7a59)">{t('admin.eventTickets.overbooked', { count: overCount })}</SeatBadge>}
                          {waitlistedCount > 0 && <SeatBadge color={isLight ? '#a07a10' : 'var(--ac-e8c060,#e8c060)'}>{t('admin.eventTickets.waitlistedCount', { count: waitlistedCount })}</SeatBadge>}
                          {over && canOverbook && (
                            <button onClick={() => resolveAddonOverbooking(id, name)} title={t('admin.eventTickets.addonResolveTitle', { count: overCount })}
                              style={{ marginLeft: 4, fontSize: '0.68rem', fontWeight: 400, padding: '0 5px', borderRadius: 4, border: '1px solid var(--ac-ff7a5988,#ff7a5988)', background: 'transparent', color: 'var(--acf-ff7a59,#ff7a59)', cursor: 'pointer' }}>
                              {t('admin.eventTickets.addonResolveShort')}
                            </button>
                          )}
                        </td>
                        <td style={{ color, textAlign: 'right', whiteSpace: 'nowrap', fontVariantNumeric: 'tabular-nums', fontWeight: over || waitOver || full ? 700 : 400 }}>
                          {bookedCount}{total != null ? `/${total}` : ''}
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}
          {(() => {
            const activeRegs = data.registrations.filter(r => !r.isDeleted && r.status !== 'Cancelled' && r.status !== 'Transferred')
            const withType = activeRegs.filter(r => r.applicationRequestedAt).length
            // Je Ticket: Wer eine Bewerbung in Prüfung und eine angenommene hat, zählt bei beiden
            const pending  = activeRegs.filter(r => ticketApplications(r).pending).length
            const admissionOpen = activeRegs.filter(r => ticketApplications(r).admissionOpen).length
            const admitted = activeRegs.filter(r => ticketApplications(r).admitted).length
            const rejected = activeRegs.filter(r => r.application?.status === 'Rejected').length
            const submitted = activeRegs.filter(r => r.application).length
            if (withType === 0 && submitted === 0) return null
            return (
              <div style={{
                flex: 1, padding: '0.5rem 1rem', borderRadius: 6, border: '1px solid',
                borderColor: isLight ? '#bbbbcc' : 'var(--ac-333355,#333355)',
                background: isLight ? '#f0f0f8' : 'var(--ac-11111a,#11111a)',
              }}>
                <div style={{ fontSize: '0.72rem', color: 'var(--acf-888888,#888888)', textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: 6 }}>
                  {t('admin.eventTickets.applicationsTitle')}
                </div>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                  <tbody>
                    {withType > 0 && (
                      <tr>
                        <td style={{ color: isLight ? '#555555' : 'var(--acf-aaaaaa,#aaaaaa)', paddingRight: 12, paddingBottom: 4 }}>{t('admin.eventTickets.requests')}</td>
                        <td style={{ color: isLight ? '#222222' : 'var(--acf-e8e8e8,#e8e8e8)', textAlign: 'right' }}>{withType}</td>
                      </tr>
                    )}
                    {submitted > 0 && (
                      <tr>
                        <td style={{ color: isLight ? '#555555' : 'var(--acf-aaaaaa,#aaaaaa)', paddingRight: 12, paddingBottom: 6 }}>{t('admin.eventTickets.submitted')}</td>
                        <td style={{ color: isLight ? '#222222' : 'var(--acf-e8e8e8,#e8e8e8)', textAlign: 'right' }}>{submitted}</td>
                      </tr>
                    )}
                    {pending > 0 && (
                      <tr>
                        <td style={{ color: 'var(--acf-d4a840,#d4a840)', paddingRight: 12, paddingBottom: 2, paddingLeft: 8, fontSize: '0.78rem' }}>{t('admin.characterApplication.status.Pending')}</td>
                        <td style={{ color: 'var(--acf-d4a840,#d4a840)', textAlign: 'right', fontSize: '0.78rem' }}>{pending}</td>
                      </tr>
                    )}
                    {admissionOpen > 0 && (
                      <tr>
                        <td style={{ color: 'var(--acf-88aaff,#88aaff)', paddingRight: 12, paddingBottom: 2, paddingLeft: 8, fontSize: '0.78rem' }}>{t('admin.characterApplication.status.AdmissionOpen')}</td>
                        <td style={{ color: 'var(--acf-88aaff,#88aaff)', textAlign: 'right', fontSize: '0.78rem' }}>{admissionOpen}</td>
                      </tr>
                    )}
                    {admitted > 0 && (
                      <tr>
                        <td style={{ color: 'var(--acf-66cc66,#66cc66)', paddingRight: 12, paddingBottom: 2, paddingLeft: 8, fontSize: '0.78rem' }}>{t('admin.characterApplication.status.Admitted')}</td>
                        <td style={{ color: 'var(--acf-66cc66,#66cc66)', textAlign: 'right', fontSize: '0.78rem' }}>{admitted}</td>
                      </tr>
                    )}
                    {rejected > 0 && (
                      <tr>
                        <td style={{ color: 'var(--acf-cc6666,#cc6666)', paddingRight: 12, paddingBottom: 2, paddingLeft: 8, fontSize: '0.78rem' }}>{t('admin.characterApplication.status.Rejected')}</td>
                        <td style={{ color: 'var(--acf-cc6666,#cc6666)', textAlign: 'right', fontSize: '0.78rem' }}>{rejected}</td>
                      </tr>
                    )}
                  </tbody>
                </table>
              </div>
            )
          })()}
          </div>
        </div>
      </div>

      {/* Search + filters */}
      <div className="flex flex-col gap-2 mb-5">
        <input
          value={search}
          onChange={e => setSearch(e.target.value)}
          placeholder={t('admin.eventTickets.searchPlaceholder')}
          className={`${sel} w-full`}
        />
        <div className="flex gap-2 flex-wrap">
          <select value={filterCategory} onChange={e => setFilterCategory(e.target.value)} className={sel}>
            <option value="">{t('admin.eventTickets.allTicketTypes')}</option>
            {usedCategoryIds.map(id => (
              <option key={id} value={id}>{data.categories[id] ?? id}</option>
            ))}
          </select>
          <select value={filterStatus} onChange={e => setFilterStatus(e.target.value)} className={sel}>
            <option value="all">{t('admin.eventTickets.allStatuses')}</option>
            {STATUSES.map(s => <option key={s.value} value={s.value}>{s.label}</option>)}
          </select>
          {assignedGroups.length > 0 && (
            <select value={filterGroup} onChange={e => setFilterGroup(e.target.value)} className={sel}>
              <option value="">{t('admin.eventTickets.allGroups')}</option>
              {assignedGroups.map(g => <option key={g} value={g}>{g}</option>)}
            </select>
          )}
          {campGroups.length > 0 && (
            <select value={filterCamp} onChange={e => setFilterCamp(e.target.value)} className={sel} aria-label={t('admin.campGroups.title')}>
              <option value="">{t('admin.campGroups.all')}</option>
              {campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
              <option value="none">{t('admin.campGroups.without')}</option>
            </select>
          )}
          {assignedRooms.length > 0 && (
            <select value={filterRoom} onChange={e => setFilterRoom(e.target.value)} className={sel}>
              <option value="">{t('admin.eventTickets.allSlots')}</option>
              {assignedRooms.map(r => <option key={r} value={r}>{r}</option>)}
            </select>
          )}
          <select value={filterApp} onChange={e => setFilterApp(e.target.value)} className={sel}>
            <option value="all">{t('admin.eventTickets.allApplications')}</option>
            <option value="none">{t('admin.eventTickets.noApplication')}</option>
            <option value="Pending">{t('admin.characterApplication.status.Pending')}</option>
            <option value="AdmissionOpen">{t('admin.characterApplication.status.AdmissionOpen')}</option>
            <option value="Admitted">{t('admin.characterApplication.status.Admitted')}</option>
            <option value="Rejected">{t('admin.characterApplication.status.Rejected')}</option>
          </select>
          {Object.keys(data.additionalBookings ?? {}).length > 0 && (
            <select value={filterAddon} onChange={e => { setFilterAddon(e.target.value); if (!e.target.value) setFilterAddonSource('all') }} className={sel}>
              <option value="">{t('admin.eventTickets.allAddons')}</option>
              {Object.entries(data.additionalBookings).map(([id, name]) => <option key={id} value={id}>{name}</option>)}
            </select>
          )}
          {filterAddon && (
            <select value={filterAddonSource} onChange={e => setFilterAddonSource(e.target.value as 'all' | 'initial' | 'rebooked')} className={sel}
              style={filterAddonSource === 'rebooked' ? { borderColor: 'var(--ac-c9a227,#c9a227)', color: 'var(--acf-e8c060,#e8c060)' } : undefined}>
              <option value="all">{t('admin.eventTickets.addonSourceAll')}</option>
              <option value="initial">{t('admin.eventTickets.addonSourceInitial')}</option>
              <option value="rebooked">{t('admin.eventTickets.addonSourceRebooked')}</option>
            </select>
          )}
        </div>
      </div>

      {/* Status summary badges */}
      <div className="flex gap-2 flex-wrap mb-5">
        {STATUSES.map(s => {
          const count = data.registrations.filter(r => !r.isDeleted && r.status === s.value).length
          if (count === 0) return null
          const c = statusColors[s.value] ?? 'var(--ac-aaaaaa,#aaaaaa)'
          return (
            <button key={s.value} onClick={() => setFilterStatus(filterStatus === s.value ? 'all' : s.value)}
              className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border"
              style={{
                background: filterStatus === s.value ? `color-mix(in srgb, ${c} 20%, transparent)` : `color-mix(in srgb, ${c} 9%, transparent)`,
                color: c, borderColor: `color-mix(in srgb, ${c} 33%, transparent)`,
              }}>
              {s.label}: {count}
            </button>
          )
        })}
        {(() => {
          const deletedCount = data.registrations.filter(r => r.isDeleted).length
          if (deletedCount > 0) {
            return (
              <button onClick={() => setShowDeleted(v => !v)}
                className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border"
                style={{ background: showDeleted ? 'var(--ac-33111188,#33111188)' : 'var(--ac-33111144,#33111144)', color: 'var(--acf-ff8888,#ff8888)', borderColor: 'var(--ac-f8855a,#f8855a)' }}>
                {t('admin.eventTickets.deletedCount', { count: deletedCount })}
              </button>
            )
          }
          return null
        })()}
        {(() => {
          const appCount = data.registrations.filter(r => !r.isDeleted && r.status !== 'Cancelled' && r.status !== 'Transferred'
            && (ticketApplications(r).pending || (!r.application && !!r.applicationRequestedAt))).length
          if (appCount === 0) return null
          const c = appColors['Pending'] ?? 'var(--ac-aaaaaa,#aaaaaa)'
          return (
            <button onClick={() => setFilterApp(filterApp === 'Pending' ? 'all' : 'Pending')}
              className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border"
              style={{ background: `color-mix(in srgb, ${c} 13%, transparent)`, color: c, borderColor: `color-mix(in srgb, ${c} 33%, transparent)` }}>
              {t('admin.eventTickets.openApplicationsCount', { count: appCount })}
            </button>
          )
        })()}
        {(() => {
          const changedCount = data.registrations.filter(r => !r.isDeleted && !!r.characterChangedAt).length
          if (changedCount === 0 && !filterCharacter) return null
          return (
            <button onClick={() => setFilterCharacter(v => !v)} data-testid="character-changed-filter"
              className="px-3 py-1 rounded-xl text-[0.78rem] font-semibold cursor-pointer border border-[color:var(--ac-3a5a8a,#3a5a8a)]"
              style={{ background: filterCharacter ? 'var(--ac-1a3355,#1a3355)' : 'var(--ac-10263a,#10263a)', color: 'var(--acf-9cc3ef,#9cc3ef)' }}>
              {t('admin.characterHistory.changedCount', { count: changedCount })}
            </button>
          )
        })()}
        {(() => {
          const blCount = data.registrations.filter(r => !r.isDeleted && !!data.blacklistHits?.[r.id]).length
          if (blCount === 0) return null
          return (
            <button onClick={() => setFilterBlacklist(v => !v)}
              className="px-3 py-1 rounded-xl text-[0.78rem] font-bold cursor-pointer border"
              style={{ background: filterBlacklist ? '#7a1010' : 'var(--ac-5a101044,#5a101044)', color: '#ffb0b0', borderColor: '#c03030' }}>
              {t('admin.eventTickets.blacklistCount', { count: blCount })}
            </button>
          )
        })()}
      </div>

      <datalist id="assigned-groups">
        {/* Gruppen dieser Veranstaltung und die Gruppenliste der Instanz, jeder Name nur einmal */}
        {[...new Map([...assignedGroups, ...groupList].map(g => [groupKey(g), g] as const)).values()]
          .sort((a, b) => a.localeCompare(b, uiLocale()))
          .map(g => <option key={g} value={g} />)}
      </datalist>

      {/* Handy: Sortierung als Auswahl statt Spaltenköpfen */}
      {isMobile && (
        <div className="flex items-center gap-2 mb-3">
          <select value={sortBy} onChange={e => setSortBy(e.target.value as SortField)} className={`${sel} flex-1`}
            aria-label={t('admin.eventTickets.sortBy')}>
            <option value="date">{t('admin.eventTickets.colDate')}</option>
            <option value="name">{t('admin.eventTickets.colName')}</option>
            <option value="category">{t('admin.eventTickets.colTicketType')}</option>
            <option value="group">{t('admin.eventTickets.colGroup')}</option>
            <option value="status">{t('admin.eventTickets.colStatus')}</option>
          </select>
          <button onClick={() => setSortDir(d => d === 'asc' ? 'desc' : 'asc')} className={sel}
            aria-label={sortDir === 'asc' ? t('admin.eventTickets.sortAsc') : t('admin.eventTickets.sortDesc')}>
            {sortDir === 'asc' ? '↑' : '↓'}
          </button>
        </div>
      )}

      {/* Column headers */}
      {!isMobile && <div className="grid gap-2 px-4 py-1.5 mb-1" style={{ gridTemplateColumns: cols }}>
        <ColHdr label={t('admin.eventTickets.colName')} field="name" />
        <ColHdr label={t('admin.eventTickets.colTicketType')} field="category" />
        <ColHdr label={t('admin.eventTickets.colGroup')} field="group" />
        <ColHdr label={t('admin.eventTickets.colStatus')} field="status" />
        <div className="text-[0.72rem] uppercase tracking-wider text-[color:var(--acf-555555,#555555)] text-right">{t('admin.eventTickets.colTotal')}</div>
        <div className="text-[0.72rem] uppercase tracking-wider text-[color:var(--acf-555555,#555555)] text-right">{t('admin.eventTickets.colPaid')}</div>
        <ColHdr label={t('admin.eventTickets.colDate')} field="date" right />
      </div>}

      {filtered.length === 0 && !showDeleted && data.registrations.some(r => r.isDeleted) && (
        <p className="text-admin-muted text-[0.82rem]">
          {t('admin.eventTickets.noVisibleResultsHidden', { count: data.registrations.filter(r => r.isDeleted).length })}
        </p>
      )}
      {sorted.length === 0 && <p className="text-admin-muted">{t('admin.eventTickets.noResults')}</p>}

      <div className="flex flex-col gap-2">
        {sorted.map(reg => {
          const st = statusMap[reg.status] ?? { label: reg.status, color: 'var(--acf-aaaaaa,#aaaaaa)' }
          const expanded = expandedId === reg.id
          const apps = reg.applications ?? (reg.application ? [reg.application] : [])
          const admittedApp = apps.find(a => a.isAdmitted)
          const additionalIds: string[] = reg.additionalBookingIdsJson
            ? (() => { try { return JSON.parse(reg.additionalBookingIdsJson) as string[] } catch { return [] } })()
            : []

          // Preisstufen: gültiger Preis der Anmeldung statt des normalen Preises der Ticketart
          const stagePrice = data.ticketPrices?.[reg.id]
          const ticketPrice = data.ticketPrices ? (stagePrice?.price ?? null) : (data.categoryPrices?.[reg.participantCategoryId] ?? null)
          const addTotal = additionalIds.reduce((s, id) => s + (data.additionalBookingPrices?.[id] ?? 0), 0)
          const selfServiceTotal = (reg.selfServiceAddons ?? [])
            .filter(sa => sa.status === 'Booked')
            .reduce((s, sa) => s + (data.additionalBookingPrices?.[sa.additionalBookingId] ?? 0), 0)
          const subtotal = ticketPrice != null ? ticketPrice + addTotal + selfServiceTotal + (reg.addonCancellationFee ?? 0) : null
          // Wie RegistrationPricing.EffectiveDiscount im Backend: nie unter 0 €
          const discount = subtotal != null && reg.discountAmount ? Math.min(reg.discountAmount, subtotal) : 0
          const endPrice = subtotal != null ? subtotal - discount + (reg.lateFeeAmount ?? 0) : null
          // An der Tür mitkassiert: Barzahlerzuschlag und Kaution gehören nicht zum Endpreis
          const paidExtras = (reg.paidSurcharge ?? 0) + (reg.paidDeposit ?? 0)
          const paidTowardsPrice = (reg.paidAmount ?? 0) - paidExtras
          const fullyPaid = reg.paidAmount != null && endPrice != null && paidTowardsPrice === endPrice
          const due = data.paymentDue?.[reg.id]
          const dueDate = due ? localDay(due) : null
          const overdue = getPaymentOverdueLevel(reg, dueDate)
          const blacklistHit = data.blacklistHits?.[reg.id]
          const bl = blacklistColors(reg.status)

          return (
            <div key={reg.id} className="rounded-lg overflow-hidden"
              style={{
                background: reg.isDeleted ? 'var(--ac-1a0a0a,#1a0a0a)' : overdue === 'critical' ? 'var(--ac-2a1414,#2a1414)' : overdue === 'warning' ? 'var(--ac-2a2410,#2a2410)' : 'var(--ac-141414,#141414)',
                border: `1px solid ${
                  reg.isDeleted ? 'var(--ac-5a1a1a,#5a1a1a)'
                  : blacklistHit ? bl.border
                  : overdue === 'critical' ? 'var(--ac-8a2a2a,#8a2a2a)'
                  : overdue === 'warning' ? 'var(--ac-8a7a1a,#8a7a1a)'
                  : expanded ? 'var(--ac-3a3a3a,#3a3a3a)' : 'var(--ac-222222,#222222)'
                }`,
                opacity: reg.isDeleted ? 0.7 : 1,
              }}>

              {/* Collapsed row — immer dunkler Hintergrund (var(--ac-141414,#141414)), daher feste helle Textfarbe */}
              {/* Handy: zweispaltige Karte (Name | Datum, Ticketart | Endpreis, Status | Gezahlt, Gruppe) */}
              <div className="grid gap-2 px-3 md:px-4 py-3 items-center cursor-pointer" data-testid="registration-row"
                style={{ gridTemplateColumns: isMobile ? 'minmax(0,1fr) minmax(0,1fr)' : cols, color: 'var(--acf-e0dcd4,#e0dcd4)' }}
                onClick={() => setExpandedId(expanded ? null : reg.id)}>

                {/* Name */}
                <div className="min-w-0 max-md:order-1">
                  <div className="flex items-baseline gap-1.5 flex-wrap">
                    {reg.ticketNumber != null && (
                      <span className="text-[0.7rem] font-mono shrink-0" style={{ color: 'var(--acf-777777,#777777)' }}>#{reg.ticketNumber}</span>
                    )}
                    <span className="font-semibold md:truncate max-md:break-words max-md:min-w-0" style={{ textDecoration: reg.isDeleted ? 'line-through' : undefined }}>{reg.lastName}, {reg.firstName}</span>
                    {reg.isDeleted && (
                      <span className="text-[0.65rem] font-bold px-1 rounded shrink-0" style={{ background: 'var(--ac-5a1a1a,#5a1a1a)', color: 'var(--acf-ff8888,#ff8888)', letterSpacing: '0.05em' }}>{t('admin.eventTickets.deletedBadge')}</span>
                    )}
                    {reg.status === 'Cancelled' && reg.cancelledAsWithdrawal && (
                      <span className="text-[0.65rem] font-bold px-1 rounded shrink-0" title={t('admin.eventTickets.cancellation.freeMark')}
                        style={{ background: 'var(--ac-1a3a1a,#1a3a1a)', color: 'var(--acf-88ff88,#88ff88)', letterSpacing: '0.05em' }}>{t('admin.eventTickets.cancellation.freeBadge')}</span>
                    )}
                    {reg.status === 'Pending' && reg.transferredFromId && (
                      <span className="text-[0.65rem] font-bold px-1 rounded shrink-0" title={t('admin.eventTickets.cancellation.transferBadgeHint')}
                        style={{ background: 'var(--ac-10263a,#10263a)', color: 'var(--acf-9cc3ef,#9cc3ef)', letterSpacing: '0.05em' }} data-transfer-badge>{t('admin.eventTickets.cancellation.transferBadge')}</span>
                    )}
                  </div>
                  {/* Immer in eigener Zeile unter dem Namen, unabhängig von der Namenslänge */}
                  {blacklistHit && (
                    <div className="mt-0.5">
                      <span className="inline-block text-[0.65rem] font-bold px-1.5 rounded"
                        title={blacklistHit.reason ?? t(`admin.blacklist.kind.${blacklistHit.kind}`)}
                        style={{ background: bl.badge, color: bl.badgeText, letterSpacing: '0.04em' }} data-blacklist-badge>
                        {t('admin.eventTickets.blacklistBadge')}
                      </span>
                    </div>
                  )}
                  {reg.characterChangedAt && (
                    <div className="mt-0.5">
                      <button type="button" data-testid="character-changed" title={t('admin.characterHistory.badgeHint', { date: fmtDateTime(reg.characterChangedAt) })}
                        onClick={e => { e.stopPropagation(); setHistoryId(reg.id) }}
                        className="inline-block text-[0.65rem] font-bold px-1.5 py-0 max-md:py-1 rounded border-0 cursor-pointer font-inherit"
                        style={{ background: 'var(--ac-10263a,#10263a)', color: 'var(--acf-9cc3ef,#9cc3ef)', letterSpacing: '0.04em' }}>
                        ✦ {t('admin.characterHistory.badge')}
                      </button>
                    </div>
                  )}
                  {filterAddon && (() => {
                    const sa = (reg.selfServiceAddons ?? []).find(x => x.additionalBookingId === filterAddon)
                    if (!sa) return null
                    return (
                      <span className="text-[0.72rem] block" style={{ color: sa.status === 'Waitlisted' ? 'var(--acf-ffaa88,#ffaa88)' : 'var(--acf-e8c060,#e8c060)' }}>
                        {sa.status === 'Waitlisted'
                          ? t('admin.eventTickets.rebookedWaitlistOn', { date: fmtDateTime(sa.createdAt), position: sa.waitlistPosition })
                          : t('admin.eventTickets.rebookedOn', { date: fmtDateTime(sa.createdAt) })}
                      </span>
                    )
                  })()}
                  {reg.characterGroup ? (
                    <span className="text-[0.75rem] block truncate" style={{ color: 'var(--acf-888888,#888888)' }}>{reg.characterGroup}</span>
                  ) : !reg.characterName ? (
                    <span className="text-[0.75rem] block" style={{ color: 'var(--acf-555555,#555555)' }}>{t('admin.eventTickets.notApplicable')}</span>
                  ) : null}
                </div>

                {/* Ticketart */}
                <div className="text-[0.82rem] max-md:order-3 min-w-0 truncate" style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{data.categories[reg.participantCategoryId] ?? '—'}</div>

                {/* Gruppe */}
                <input list="assigned-groups"
                  value={groupInput[reg.id] ?? reg.assignedGroup ?? ''}
                  placeholder={t('admin.eventTickets.groupPlaceholder')}
                  disabled={!canWrite}
                  onClick={e => e.stopPropagation()}
                  onChange={e => setGroupInput(g => ({ ...g, [reg.id]: e.target.value }))}
                  onBlur={() => {
                    const val = groupInput[reg.id] ?? reg.assignedGroup ?? ''
                    if (val !== (reg.assignedGroup ?? '')) groupMutation.mutate({ id: reg.id, assignedGroup: val })
                  }}
                  onKeyDown={e => { if (e.key === 'Enter') (e.target as HTMLInputElement).blur() }}
                  className={`${sel} w-full disabled:opacity-50 disabled:cursor-not-allowed max-md:order-7 max-md:col-span-2`}
                  aria-label={t('admin.eventTickets.colGroup')}
                  style={{
                    background: groupInput[reg.id] !== undefined || reg.assignedGroup ? 'var(--ac-1e2a1e,#1e2a1e)' : 'var(--ac-1a1a1a,#1a1a1a)',
                    borderColor: groupInput[reg.id] !== undefined || reg.assignedGroup ? 'var(--ac-4a7a4a,#4a7a4a)' : 'var(--ac-333333,#333333)',
                    color: 'var(--acf-e0dcd4,#e0dcd4)',
                  }}
                />


                {/* Status */}
                <select value={reg.status} onClick={e => e.stopPropagation()}
                  disabled={!canChangeStatus(reg.participantCategoryId) || reg.status === 'Transferred'}
                  title={reg.status === 'Transferred' ? t('admin.eventTickets.transferredLocked') : undefined}
                  onChange={e => changeStatus(reg, e.target.value)}
                  aria-label={t('admin.eventTickets.colStatus')}
                  className={`${sel} disabled:opacity-50 disabled:cursor-not-allowed max-md:order-5 min-w-0`}
                  style={{ color: st.color, borderColor: `color-mix(in srgb, ${st.color} 33%, transparent)`, background: `color-mix(in srgb, ${st.color} 9%, transparent)`, fontWeight: 600 }}>
                  {STATUSES.filter(s => s.value !== 'Transferred' || reg.status === 'Transferred').map(s => (
                    <option key={s.value} value={s.value} style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', color: 'var(--acf-e8e8e8,#e8e8e8)' }}>{s.label}</option>
                  ))}
                </select>

                {/* Endpreis */}
                <div className="text-[0.8rem] text-right font-medium max-md:order-4">{fmt(endPrice)}</div>

                {/* Gezahlt */}
                <div className="flex flex-col gap-0.5 min-w-0 max-md:order-6">
                <div className="flex gap-1 items-center" onClick={e => e.stopPropagation()}>
                  <input
                    value={paidInput[reg.id] ?? (reg.paidAmount != null ? String(reg.paidAmount) : '')}
                    placeholder="0.00"
                    inputMode="decimal"
                    aria-label={t('admin.eventTickets.colPaid')}
                    disabled={!canChangePayment(reg.participantCategoryId)}
                    onChange={e => setPaidInput(p => ({ ...p, [reg.id]: e.target.value }))}
                    onBlur={() => {
                      const raw = paidInput[reg.id]
                      if (raw === undefined) return
                      const val = raw.trim() === '' ? null : parseFloat(raw.replace(',', '.'))
                      const current = reg.paidAmount ?? null
                      if ((val ?? null) !== current) paidMutation.mutate({ id: reg.id, paidAmount: isNaN(val!) ? null : val })
                      else clearPaidInput(reg.id)
                    }}
                    onKeyDown={e => { if (e.key === 'Enter') (e.target as HTMLInputElement).blur() }}
                    className={`${sel} min-w-0 flex-1 text-right disabled:opacity-50 disabled:cursor-not-allowed`}
                    style={{
                      background: reg.paidAmount ? 'var(--ac-1a1a2e,#1a1a2e)' : 'var(--ac-1a1a1a,#1a1a1a)',
                      borderColor: reg.paidAmount ? 'var(--ac-5a5a99,#5a5a99)' : 'var(--ac-333333,#333333)',
                    }}
                  />
                  <button
                    title={t('admin.eventTickets.markAsPaidTooltip')}
                    disabled={!canChangePayment(reg.participantCategoryId)}
                    onClick={() => {
                      if (endPrice == null) return
                      const newAmount = fullyPaid ? null : endPrice + paidExtras
                      setPaidInput(p => ({ ...p, [reg.id]: newAmount != null ? String(newAmount) : '' }))
                      paidMutation.mutate({ id: reg.id, paidAmount: newAmount })
                    }}
                    style={{
                      flexShrink: 0,
                      width: isMobile ? 36 : 24, height: isMobile ? 36 : 24,
                      borderRadius: 4,
                      border: fullyPaid ? '1px solid var(--ac-2a6a2a,#2a6a2a)' : '1px solid var(--ac-2a2a2a,#2a2a2a)',
                      background: fullyPaid ? 'var(--ac-1a3a1a,#1a3a1a)' : 'var(--ac-111111,#111111)',
                      color: fullyPaid ? 'var(--acf-4caf50,#4caf50)' : 'var(--acf-444444,#444444)',
                      cursor: !canChangePayment(reg.participantCategoryId) || endPrice == null ? 'not-allowed' : 'pointer',
                      fontSize: 13,
                      display: 'flex', alignItems: 'center', justifyContent: 'center',
                      transition: 'all 0.15s',
                      opacity: !canChangePayment(reg.participantCategoryId) ? 0.5 : 1,
                    }}
                  >✓</button>
                </div>
                {!!reg.paidDeposit && (
                  <div className="text-[0.7rem] text-right text-[color:var(--acf-c9a227,#c9a227)] whitespace-nowrap">
                    {t('admin.eventTickets.depositIncluded', { amount: fmt(reg.paidDeposit) })}
                  </div>
                )}
                </div>

                {/* Datum + Admin-Testbutton */}
                <div className="text-right flex flex-col items-end gap-1 max-md:order-2" onClick={e => e.stopPropagation()}>
                  <div className="text-[0.75rem]" style={{ color: 'var(--acf-999999,#999999)' }}>
                    {new Date(reg.createdAt).toLocaleDateString(uiLocale())}
                  </div>
                  {overdue !== 'none' && (
                    <span
                      title={t('admin.eventTickets.overdueTooltipDate', { date: dueDate?.toLocaleDateString(uiLocale()) })}
                      className="text-[0.65rem] font-bold px-1 rounded"
                      style={{
                        background: overdue === 'critical' ? 'var(--ac-5a1a1a,#5a1a1a)' : 'var(--ac-5a4a10,#5a4a10)',
                        color: overdue === 'critical' ? 'var(--acf-ff8888,#ff8888)' : 'var(--acf-ffdd66,#ffdd66)',
                        letterSpacing: '0.03em',
                      }}>
                      {overdue === 'critical' ? t('admin.eventTickets.overdueCritical') : t('admin.eventTickets.overdueWarning')}
                    </span>
                  )}
                  <div style={{ display: 'flex', gap: 4 }}>
                    {(() => {
                      const appStatus = reg.application?.status
                      const appStates = ticketApplications(reg)
                      if (appStates.admitted) {
                        return (
                          <span title={t('admin.eventTickets.applicationAdmittedTooltip')} style={{
                            width: 20, height: 20, borderRadius: 3,
                            border: '1px solid var(--ac-1a4a1a,#1a4a1a)', background: 'var(--ac-0a1e0a,#0a1e0a)',
                            color: 'var(--acf-66cc66,#66cc66)', fontSize: 11, fontWeight: 700,
                            display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1,
                          }}>B</span>
                        )
                      }
                      if (!appStates.pending && appStates.admissionOpen) {
                        return (
                          <span title={t('admin.eventTickets.applicationAdmissionOpenTooltip')} style={{
                            width: 20, height: 20, borderRadius: 3,
                            border: '1px solid var(--ac-1a2a5a,#1a2a5a)', background: 'var(--ac-0a1024,#0a1024)',
                            color: 'var(--acf-88aaff,#88aaff)', fontSize: 11, fontWeight: 700,
                            display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1,
                          }}>B</span>
                        )
                      }
                      if (appStates.pending) {
                        return (
                          <span title={t('admin.eventTickets.applicationPendingTooltip')} style={{
                            width: 20, height: 20, borderRadius: 3,
                            border: '1px solid var(--ac-4a3a10,#4a3a10)', background: 'var(--ac-1e1a05,#1e1a05)',
                            color: 'var(--acf-d4a840,#d4a840)', fontSize: 11, fontWeight: 700,
                            display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1,
                          }}>B</span>
                        )
                      }
                      if (reg.applicationRequestedAt || appStatus === 'Rejected') {
                        return (
                          <span title={t('admin.eventTickets.applicationRequestedTooltip')} style={{
                            width: 20, height: 20, borderRadius: 3,
                            border: '1px solid var(--ac-4a1a1a,#4a1a1a)', background: 'var(--ac-1e0a0a,#1e0a0a)',
                            color: 'var(--acf-dd6666,#dd6666)', fontSize: 11, fontWeight: 700,
                            display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1,
                          }}>B</span>
                        )
                      }
                      return null
                    })()}
                    {access.staff && (
                      <button
                        title={t('admin.eventTickets.testPaymentRequestTooltip')}
                        onClick={e => { e.stopPropagation(); setTestPayModal({ regId: reg.id }); setTestPayEmail(''); setTestPaySent(false); setTestPayError(null) }}
                        style={{
                          width: 20, height: 20, borderRadius: 3,
                          border: '1px solid var(--ac-4a3a1a,#4a3a1a)', background: 'var(--ac-1e1a0a,#1e1a0a)',
                          color: 'var(--acf-b8922a,#b8922a)', fontSize: 11, fontWeight: 700,
                          cursor: 'pointer', display: 'flex', alignItems: 'center', justifyContent: 'center',
                          lineHeight: 1,
                        }}>
                        €
                      </button>
                    )}
                    {(() => {
                      if (reg.checkedOut) {
                        return (
                          <span
                            title={t('admin.eventTickets.checkedOutTooltip', { when: reg.checkedOutAt ? ` (${new Date(reg.checkedOutAt).toLocaleString(uiLocale())})` : '' })}
                            style={{
                              width: 20, height: 20, borderRadius: 3,
                              border: '1px solid var(--ac-666666,#666666)', background: '#000',
                              color: '#fff', fontSize: 11, fontWeight: 700,
                              display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1,
                            }}>A</span>
                        )
                      }
                      if (reg.checkedIn) {
                        return (
                          <span
                            title={t('admin.eventTickets.checkedInTooltip', { when: reg.checkedInAt ? ` (${new Date(reg.checkedInAt).toLocaleString(uiLocale())})` : '' })}
                            style={{
                              width: 20, height: 20, borderRadius: 3,
                              border: '1px solid var(--ac-1a4a1a,#1a4a1a)', background: 'var(--ac-0a1e0a,#0a1e0a)',
                              color: 'var(--acf-66cc66,#66cc66)', fontSize: 11, fontWeight: 700,
                              display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1,
                            }}>E</span>
                        )
                      }
                      if (reg.status === 'Paid') {
                        const blueStyle = {
                          width: 20, height: 20, borderRadius: 3,
                          border: '1px solid var(--ac-1a3a6a,#1a3a6a)', background: 'var(--ac-0a1530,#0a1530)',
                          color: 'var(--acf-5599ee,#5599ee)', fontSize: 11, fontWeight: 700,
                          display: 'flex' as const, alignItems: 'center' as const, justifyContent: 'center' as const, lineHeight: 1,
                        }
                        // Klickbar nur für Admin/Registrar — dieselben Rollen, die
                        // POST /api/checkin/.../checkin serverseitig akzeptiert (siehe
                        // CheckInController). Für andere Admin-Rollen (Editor, Kassenwart,
                        // EventManager, Observer) bleibt es ein reiner Statushinweis, damit
                        // kein Klick ins Leere (403) läuft.
                        if (!canWrite) {
                          return <span title={t('admin.eventTickets.readyForCheckin')} style={blueStyle}>E</span>
                        }
                        return (
                          <button
                            title={t('admin.eventTickets.readyForCheckinClickable')}
                            onClick={e => { e.stopPropagation(); checkinMutation.mutate(reg.id) }}
                            disabled={checkinMutation.isPending && checkinMutation.variables === reg.id}
                            style={{ ...blueStyle, cursor: checkinMutation.isPending ? 'default' : 'pointer' }}>E</button>
                        )
                      }
                      return (
                        <span title={t('admin.eventTickets.notReadyForCheckin')} style={{
                          width: 20, height: 20, borderRadius: 3,
                          border: '1px solid var(--ac-444444,#444444)', background: 'var(--ac-1a1a1a,#1a1a1a)',
                          color: 'var(--acf-888888,#888888)', fontSize: 11, fontWeight: 700,
                          display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1,
                        }}>E</span>
                      )
                    })()}
                  </div>
                </div>
              </div>

              {/* Expanded detail */}
              {expanded && (
                <div className="border-t border-[color:var(--ac-2a2a2a,#2a2a2a)] p-3 md:p-5 bg-[color:var(--ac-111111,#111111)]">
                  {blacklistHit && (
                    <div className="mb-4 rounded px-4 py-3 text-[0.85rem]" style={{ background: bl.noticeBg, border: `1px solid ${bl.border}`, color: bl.noticeText }}>
                      <div className="font-bold mb-1">{t('admin.eventTickets.blacklistNoticeTitle')}</div>
                      <div>{t('admin.eventTickets.blacklistNoticeKind', { kind: t(`admin.blacklist.kind.${blacklistHit.kind}`) })}</div>
                      {blacklistHit.reason && <div className="mt-1 whitespace-pre-wrap">{t('admin.eventTickets.blacklistNoticeReason')} {blacklistHit.reason}</div>}
                      {blacklistHit.entryId
                        ? <Link to="/admin/settings/tickets/blacklist" className="inline-block mt-2 text-[0.8rem]" style={{ color: bl.link }}>{t('admin.eventTickets.blacklistOpen')}</Link>
                        : <div className="mt-1 text-[0.78rem]" style={{ color: bl.muted }}>{t('admin.eventTickets.blacklistAskAdmin')}</div>}
                    </div>
                  )}
                  <div className="flex justify-start md:justify-end items-center gap-1.5 mb-3 flex-wrap">
                    {paymentSentId === reg.id && (
                      <span className="text-[0.8rem] text-[color:var(--acf-88dd88,#88dd88)]">{t('admin.eventTickets.queuedInOutbox')}</span>
                    )}
                    {emailSentLabel?.id === reg.id && (
                      <span className="text-[0.8rem] text-[color:var(--acf-88dd88,#88dd88)]">{emailSentLabel.label}</span>
                    )}
                    {paymentErrorMsg && paymentRequestMutation.variables === reg.id && (
                      <span className="text-[0.8rem] text-[color:var(--acf-ff8888,#ff8888)]">{paymentErrorMsg}</span>
                    )}
                    {pdfError?.id === reg.id && <span className="text-[0.8rem] text-[color:var(--acf-ff8888,#ff8888)]">{pdfError.msg}</span>}
                    {!reg.isDeleted && canChangePayment(reg.participantCategoryId) && invoiceFlags?.invoicesEnabled
                      && (reg.invoiceNumber || INVOICEABLE_STATUSES.includes(reg.status)) && (
                      <button
                        onClick={e => { e.stopPropagation(); downloadDocument(reg.id, 'invoice') }}
                        disabled={pdfBusy !== null}
                        title={reg.invoiceNumber ? t('admin.eventTickets.invoiceNumberTooltip', { number: reg.invoiceNumber }) : t('admin.eventTickets.invoiceNewTooltip')}
                        className="px-2.5 py-1 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-555555,#555555)] rounded text-[color:var(--acf-dddddd,#dddddd)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer disabled:opacity-50">
                        {pdfBusy === `${reg.id}:invoice` ? t('admin.eventTickets.pdfGenerating') : t('admin.eventTickets.invoicePdf')}
                      </button>
                    )}
                    {!reg.isDeleted && canChangePayment(reg.participantCategoryId) && invoiceFlags?.receiptsEnabled && (reg.paidAmount ?? 0) > 0 && (
                      <button
                        onClick={e => { e.stopPropagation(); downloadDocument(reg.id, 'receipt') }}
                        disabled={pdfBusy !== null}
                        className="px-2.5 py-1 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-555555,#555555)] rounded text-[color:var(--acf-dddddd,#dddddd)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer disabled:opacity-50">
                        {pdfBusy === `${reg.id}:receipt` ? t('admin.eventTickets.pdfGenerating') : t('admin.eventTickets.receiptPdf')}
                      </button>
                    )}
                    {canWrite && (
                      <>
                        <button
                          onClick={e => { e.stopPropagation(); resendConfirmationMutation.mutate(reg.id) }}
                          disabled={resendConfirmationMutation.isPending && resendConfirmationMutation.variables === reg.id}
                          className="px-2.5 py-1 bg-[color:var(--ac-0a1a2a,#0a1a2a)] border border-[color:var(--ac-1a4a6a,#1a4a6a)] rounded text-[color:var(--acf-66aadd,#66aadd)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer disabled:opacity-50">
                          {t('admin.eventTickets.resendConfirmation')}
                        </button>
                        <button
                          onClick={e => { e.stopPropagation(); requestApplicationMutation.mutate(reg.id) }}
                          disabled={requestApplicationMutation.isPending && requestApplicationMutation.variables === reg.id}
                          className="px-2.5 py-1 bg-[color:var(--ac-1a0a2a,#1a0a2a)] border border-[color:var(--ac-4a1a6a,#4a1a6a)] rounded text-[color:var(--acf-aa66dd,#aa66dd)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer disabled:opacity-50">
                          {t('admin.eventTickets.requestApplication')}
                        </button>
                        <button
                          onClick={e => { e.stopPropagation(); paymentRequestMutation.mutate(reg.id) }}
                          disabled={paymentRequestMutation.isPending && paymentRequestMutation.variables === reg.id}
                          className="px-2.5 py-1 bg-[color:var(--ac-2a1e0a,#2a1e0a)] border border-[color:var(--ac-6a4a1a,#6a4a1a)] rounded text-[color:var(--acf-d4a84b,#d4a84b)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer disabled:opacity-50">
                          {t('admin.eventTickets.sendPaymentRequest')}
                        </button>
                        {reg.isDeleted ? (
                          <button
                            onClick={e => { e.stopPropagation(); restoreMutation.mutate(reg.id) }}
                            disabled={restoreMutation.isPending && restoreMutation.variables === reg.id}
                            className="px-2.5 py-1 bg-[color:var(--ac-0a2a0a,#0a2a0a)] border border-[color:var(--ac-1a6a1a,#1a6a1a)] rounded text-[color:var(--acf-88f888,#88f888)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer disabled:opacity-50">
                            {t('admin.eventTickets.restore')}
                          </button>
                        ) : (
                          <button onClick={e => { e.stopPropagation(); setDeletingId(reg.id); setDeleteWithEmail(false) }}
                            className="px-2.5 py-1 bg-[color:var(--ac-2a0a0a,#2a0a0a)] border border-[color:var(--ac-6a1a1a,#6a1a1a)] rounded text-[color:var(--acf-ff8888,#ff8888)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer">
                            {t('admin.eventTickets.delete')}
                          </button>
                        )}
                        <button onClick={e => { e.stopPropagation(); openEdit(reg) }}
                          className="px-2.5 py-1 bg-[color:var(--ac-1e2a3a,#1e2a3a)] border border-[color:var(--ac-3a5a8a,#3a5a8a)] rounded text-[color:var(--acf-88aaff,#88aaff)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer">
                          {t('admin.eventTickets.edit')}
                        </button>
                      </>
                    )}
                    {/* Wie der Server: Rolle mit Schreibzugriff und "Bestätigen & Stornieren (alle)" oder Admin */}
                    {canWrite && (perms?.isAdmin || perms?.canManageAllRegistrations) && (
                      <button onClick={e => { e.stopPropagation(); handleDataExport(reg.id, reg.lastName) }}
                        disabled={dataExportId === reg.id}
                        title={t('admin.eventTickets.dataExportHint')}
                        className="px-2.5 py-1 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-bbbbbb,#bbbbbb)] text-[0.78rem] whitespace-nowrap font-semibold cursor-pointer disabled:opacity-50">
                        {t('admin.eventTickets.dataExport')}
                      </button>
                    )}
                  </div>
                  <div className="grid grid-cols-1 md:grid-cols-2 gap-6 text-[0.85rem]">

                    {/* Links: OT-Infos */}
                    <div className="flex flex-col gap-2">
                      <Detail label={t('admin.eventTickets.detailName')} value={`${reg.firstName} ${reg.lastName}`} />
                      <Detail label={t('admin.eventTickets.detailEmail')} value={reg.email} />
                      <Detail label={t('admin.eventTickets.detailAddress')} value={reg.address} />
                      <Detail label={t('admin.eventTickets.detailBirthDate')} value={new Date(reg.birthDate).toLocaleDateString(uiLocale())} />
                      <Detail label={t('admin.eventTickets.detailCategory')} value={data.categories[reg.participantCategoryId] ?? '—'} />
                      {reg.importantInfo && <Detail label={t('admin.eventTickets.detailImportantInfo')} value={reg.importantInfo} />}
                      {reg.categoryInfo && <Detail label={data.categories[reg.participantCategoryId] ? t('admin.eventTickets.detailCategoryInfo', { category: data.categories[reg.participantCategoryId] }) : t('admin.eventTickets.detailExtraInfo')} value={reg.categoryInfo} />}
                      {reg.customFieldAnswersJson && (() => {
                        try {
                          const answers: Record<string, string | string[]> = JSON.parse(reg.customFieldAnswersJson)
                          return (data.registrationFields ?? []).map(f => {
                            const val = answers[f.id]
                            if (!val || (Array.isArray(val) && val.length === 0)) return null
                            return <Detail key={f.id} label={f.label} value={Array.isArray(val) ? val.join(', ') : val} />
                          })
                        } catch { return null }
                      })()}
                      <Detail label={t('admin.eventTickets.detailAgb')} value={reg.agbAccepted ? t('admin.eventTickets.yes') : t('admin.eventTickets.no')} />
                      {reg.ticketNumber != null && <Detail label={t('admin.eventTickets.detailTicketNumber')} value={`#${reg.ticketNumber}`} />}
                      {reg.invoiceNumber && <Detail label={t('admin.eventTickets.detailInvoiceNumber')} value={reg.invoiceNumber} />}
                      <Detail label={t('admin.eventTickets.detailCode')} value={reg.cryptCode} mono />
                      <div className="mt-1 pt-2 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)]">
                        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                          <tbody>
                            <tr>
                              <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', paddingBottom: 3 }}>
                                {data.categories[reg.participantCategoryId] ?? '—'}
                                {stagePrice?.label && (
                                  <span data-ticket-stage style={{ marginLeft: 5, fontSize: '0.72rem', color: stagePrice.locked ? 'var(--acf-66cc66,#66cc66)' : 'var(--acf-c9a227,#c9a227)' }}>
                                    ({stagePrice.locked
                                      ? t('admin.eventTickets.stageLocked', { label: stagePrice.label })
                                      : t('admin.eventTickets.stageRunning', { label: stagePrice.label, next: stagePrice.nextPrice != null ? fmt(stagePrice.nextPrice) : '—' })})
                                  </span>
                                )}
                              </td>
                              <td style={{ color: 'var(--acf-dddddd,#dddddd)', textAlign: 'right', whiteSpace: 'nowrap', paddingBottom: 3 }}>{fmt(ticketPrice)}</td>
                            </tr>
                            {additionalIds.map(id => (
                              <tr key={id}>
                                <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', paddingBottom: 3 }}>{data.additionalBookings[id] ?? id}</td>
                                <td style={{ color: 'var(--acf-dddddd,#dddddd)', textAlign: 'right', whiteSpace: 'nowrap', paddingBottom: 3 }}>
                                  {data.additionalBookingPrices?.[id] != null ? fmt(data.additionalBookingPrices[id]) : '—'}
                                </td>
                              </tr>
                            ))}
                            {(reg.selfServiceAddons ?? []).map(sa => (
                              <tr key={sa.additionalBookingId}>
                                <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', paddingBottom: 3 }}>
                                  {data.additionalBookings[sa.additionalBookingId] ?? sa.additionalBookingId}
                                  {sa.status === 'Waitlisted'
                                    ? <span style={{ color: 'var(--acf-ffaa88,#ffaa88)', marginLeft: 5, fontSize: '0.72rem' }}>({t('admin.eventTickets.rebookedWaitlistOn', { date: fmtDateTime(sa.createdAt), position: sa.waitlistPosition })})</span>
                                    : <span style={{ color: 'var(--acf-666666,#666666)', marginLeft: 5, fontSize: '0.72rem' }}>({t('admin.eventTickets.rebookedOn', { date: fmtDateTime(sa.createdAt) })})</span>}
                                  {canWrite && <button
                                    onClick={e => {
                                      e.stopPropagation()
                                      if (confirm(t('admin.eventTickets.removeRebookingConfirm', { name: data.additionalBookings[sa.additionalBookingId] })))
                                        apiClient.delete(`/events/${slug}/registrations/${reg.id}/selfservice-addons/${sa.additionalBookingId}`)
                                          .then(() => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }))
                                    }}
                                    style={{ marginLeft: 8, background: 'none', border: 'none', color: 'var(--acf-c04040,#c04040)', cursor: 'pointer', fontSize: '0.72rem', padding: 0 }}>
                                    ✕
                                  </button>}
                                </td>
                                <td style={{ color: 'var(--acf-dddddd,#dddddd)', textAlign: 'right', whiteSpace: 'nowrap', paddingBottom: 3 }}>
                                  {data.additionalBookingPrices?.[sa.additionalBookingId] != null
                                    ? fmt(data.additionalBookingPrices[sa.additionalBookingId])
                                    : '—'}
                                </td>
                              </tr>
                            ))}
                            {(reg.addonCancellationFee ?? 0) > 0 && (
                              <tr data-addon-cancellation-fee>
                                <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', paddingBottom: 3 }}>
                                  {t('admin.eventTickets.addonCancellationFeeRow')}
                                  {canWrite && <button
                                    title={t('admin.eventTickets.addonCancellationFeeWaive')}
                                    onClick={e => {
                                      e.stopPropagation()
                                      if (confirm(t('admin.eventTickets.addonCancellationFeeWaiveConfirm', { amount: fmt(reg.addonCancellationFee) })))
                                        apiClient.delete(`/events/${slug}/registrations/${reg.id}/addon-cancellation-fee`)
                                          .then(() => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }))
                                    }}
                                    style={{ marginLeft: 8, background: 'none', border: 'none', color: 'var(--acf-c04040,#c04040)', cursor: 'pointer', fontSize: '0.72rem', padding: 0 }}>
                                    ✕
                                  </button>}
                                </td>
                                <td style={{ color: 'var(--acf-e0a060,#e0a060)', textAlign: 'right', whiteSpace: 'nowrap', paddingBottom: 3 }}>{fmt(reg.addonCancellationFee)}</td>
                              </tr>
                            )}
                            {(reg.lateFeeAmount ?? 0) > 0 && (
                              <tr>
                                <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', paddingBottom: 3 }}>{t('admin.eventTickets.lateFeeRow')}</td>
                                <td style={{ color: 'var(--acf-e0a060,#e0a060)', textAlign: 'right', whiteSpace: 'nowrap', paddingBottom: 3 }}>{fmt(reg.lateFeeAmount)}</td>
                              </tr>
                            )}
                            {discount > 0 && (
                              <tr>
                                <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', paddingBottom: 3 }}>{t('admin.eventTickets.discountRow', { label: reg.discountLabel || t('admin.eventTickets.discountDefault') })}</td>
                                <td style={{ color: 'var(--acf-66cc66,#66cc66)', textAlign: 'right', whiteSpace: 'nowrap', paddingBottom: 3 }}>−{fmt(discount)}</td>
                              </tr>
                            )}
                            {(reg.discounts ?? []).filter(d => d.code).map(d => (
                              <tr key={`${d.id}-code`} data-discount-code>
                                <td colSpan={2} style={{ color: 'var(--acf-99aa99,#99aa99)', fontSize: '0.78rem', paddingBottom: 3 }}>
                                  {t('admin.eventTickets.discountCode', { label: d.label || t('admin.eventTickets.discountDefault'), code: d.code })}
                                </td>
                              </tr>
                            ))}
                            {(reg.discounts ?? []).filter(d => d.reason).map(d => (
                              <tr key={d.id} data-discount-reason>
                                <td colSpan={2} style={{ color: 'var(--acf-99aa99,#99aa99)', fontSize: '0.78rem', paddingBottom: 3, whiteSpace: 'pre-wrap' }}>
                                  {t('admin.eventTickets.discountReason', { label: d.label || t('admin.eventTickets.discountDefault') })}: {d.reason}
                                </td>
                              </tr>
                            ))}
                          </tbody>
                          <tfoot>
                            <tr style={{ borderTop: '1px solid var(--ac-2a2a2a,#2a2a2a)' }}>
                              <td style={{ color: 'var(--acf-888888,#888888)', paddingTop: 4, fontSize: '0.78rem' }}>{t('admin.eventTickets.endPrice')}</td>
                              <td style={{ color: 'var(--acf-dddddd,#dddddd)', textAlign: 'right', paddingTop: 4, fontWeight: 600, whiteSpace: 'nowrap' }}>{fmt(endPrice)}</td>
                            </tr>
                            {reg.paidAmount != null && (
                              <tr>
                                <td style={{ color: 'var(--acf-888888,#888888)', fontSize: '0.78rem' }}>{t('admin.eventTickets.paid')}</td>
                                <td style={{ color: 'var(--acf-dddddd,#dddddd)', textAlign: 'right', whiteSpace: 'nowrap' }}>{fmt(reg.paidAmount)}</td>
                              </tr>
                            )}
                            {data.paymentPolicy === 'Stages' && reg.paidAmount != null && (
                              <tr data-received-on>
                                <td style={{ color: 'var(--acf-888888,#888888)', fontSize: '0.78rem' }}>{t('admin.eventTickets.receivedOnLabel')}</td>
                                <td style={{ textAlign: 'right', whiteSpace: 'nowrap' }} onClick={e => e.stopPropagation()}>
                                  {paidMutation.isPending && paidMutation.variables?.id === reg.id && (
                                    <span style={{ color: 'var(--acf-888888,#888888)', fontSize: '0.72rem', marginRight: 6 }}>{t('admin.eventTickets.receivedOnSaving')}</span>
                                  )}
                                  <input type="date" max={todayIso} min="2000-01-01"
                                    value={receivedInput[reg.id] ?? stagePrice?.stageLockedOn ?? ''}
                                    title={t('admin.eventTickets.receivedOnHint')}
                                    disabled={!canChangePayment(reg.participantCategoryId)}
                                    onChange={e => {
                                      // Im Hintergrund speichern und die Preisstufe für diesen Tag neu prüfen (gleicher Betrag)
                                      const v = e.target.value
                                      setReceivedInput(p => ({ ...p, [reg.id]: v }))
                                      window.clearTimeout(receivedTimers.current[reg.id])
                                      if (!v || v < '2000-01-01' || v > todayIso) return
                                      receivedTimers.current[reg.id] = window.setTimeout(() =>
                                        paidMutation.mutate({ id: reg.id, paidAmount: reg.paidAmount ?? null, receivedOn: v }), 700)
                                    }}
                                    className="px-1.5 py-0.5 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-[0.78rem] disabled:opacity-50" />
                                </td>
                              </tr>
                            )}
                            {!!reg.paidSurcharge && (
                              <tr>
                                <td style={{ color: 'var(--acf-888888,#888888)', fontSize: '0.78rem' }}>{t('admin.eventTickets.ofWhichSurcharge')}</td>
                                <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', textAlign: 'right', whiteSpace: 'nowrap' }}>{fmt(reg.paidSurcharge)}</td>
                              </tr>
                            )}
                            {!!reg.paidDeposit && (
                              <tr>
                                <td style={{ color: 'var(--acf-c9a227,#c9a227)', fontSize: '0.78rem' }}>{t('admin.eventTickets.ofWhichDeposit')}</td>
                                <td style={{ color: 'var(--acf-c9a227,#c9a227)', textAlign: 'right', whiteSpace: 'nowrap' }}>{fmt(reg.paidDeposit)}</td>
                              </tr>
                            )}
                            {reg.depositReturned != null && (
                              <tr>
                                <td style={{ color: 'var(--acf-888888,#888888)', fontSize: '0.78rem' }} title={reg.depositNote ?? undefined}>{t('admin.eventTickets.depositReturned')}</td>
                                <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', textAlign: 'right', whiteSpace: 'nowrap' }}>{fmt(reg.depositReturned)}</td>
                              </tr>
                            )}
                            {/* Übertragene Tickets: Zahlung liegt am neuen Ticket, hier ist nichts mehr offen */}
                            {endPrice != null && reg.status !== 'Transferred' && (() => {
                              const remaining = Math.max(0, endPrice - paidTowardsPrice)
                              return (
                                <tr>
                                  <td style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', fontSize: '0.78rem', fontWeight: 600 }}>{t('admin.eventTickets.remainingAmount')}</td>
                                  <td style={{
                                    color: remaining > 0 ? 'var(--acf-e08080,#e08080)' : 'var(--acf-7fcf7f,#7fcf7f)',
                                    textAlign: 'right', fontWeight: 700, whiteSpace: 'nowrap',
                                  }}>{fmt(remaining)}</td>
                                </tr>
                              )
                            })()}
                          </tfoot>
                        </table>
                        <LatePaymentPanel
                          reg={reg}
                          remaining={endPrice != null ? endPrice - paidTowardsPrice : null}
                          dueAmount={data.lateFeesDue?.[reg.id]}
                          canFee={canChangePayment(reg.participantCategoryId)}
                          canInvalidate={canChangeStatus(reg.participantCategoryId)}
                          onApply={() => lateFeeMutation.mutate(reg.id)}
                          onRemove={() => removeLateFeeMutation.mutate(reg.id)}
                          onInvalidate={reason => invalidateMutation.mutate({ id: reg.id, reason })}
                        />
                        {!['Cancelled', 'Transferred'].includes(reg.status) && (
                          <p className="text-[0.75rem] mt-2" data-testid="payment-period" style={{ color: reg.paymentPeriodStartedAt ? 'var(--acf-999999,#999999)' : 'var(--acf-c9a227,#c9a227)' }}>
                            {reg.paymentPeriodStartedAt
                              ? <>
                                  {t('admin.eventTickets.paymentPeriodSince', { date: new Date(reg.paymentPeriodStartedAt).toLocaleDateString(uiLocale()) })}
                                  {dueDate && ` · ${t('admin.eventTickets.paymentPeriodDue', { date: dueDate.toLocaleDateString(uiLocale()) })}`}
                                </>
                              : t('admin.eventTickets.paymentPeriodNotStarted')}
                          </p>
                        )}
                        <CancellationPanel reg={reg} schedule={data.cancellationSchedules?.[reg.id]} all={data.registrations} slug={slug} canWrite={canWrite} />
                      </div>
                    </div>

                    {/* Rechts: IT / Charakter & Bewerbung */}
                    <div className="flex flex-col gap-4">
                      {reg.characterName && <Detail label={t('admin.eventTickets.detailCharacterName')} value={reg.characterName} />}

                      {/* Charaktertyp-Editor */}
                      {canWrite ? (
                        <div>
                          <p className="text-[color:var(--acf-777777,#777777)] text-[0.8rem] mb-1">{t('admin.eventTickets.characterTypeLabel')}</p>
                          <div className="flex gap-2">
                            {data.characterTypes.length > 0 ? (
                              <select
                                value={charTypeInput[reg.id] ?? reg.characterType ?? ''}
                                onChange={e => setCharTypeInput(ct => ({ ...ct, [reg.id]: e.target.value }))}
                                className={`${sel} flex-1 min-w-0`}>
                                <option value="">{t('admin.eventTickets.noTypeOption')}</option>
                                {data.characterTypes.map(ct => <option key={ct} value={ct}>{ct}</option>)}
                              </select>
                            ) : (
                              <input
                                value={charTypeInput[reg.id] ?? reg.characterType ?? ''}
                                onChange={e => setCharTypeInput(ct => ({ ...ct, [reg.id]: e.target.value }))}
                                placeholder={t('admin.eventTickets.characterTypePlaceholder')}
                                className={`${sel} flex-1 min-w-0`}
                              />
                            )}
                            <button
                              onClick={() => charTypeMutation.mutate({ id: reg.id, characterType: charTypeInput[reg.id] ?? reg.characterType ?? '' })}
                              className="px-3 py-1 bg-[color:var(--ac-2a2a2a,#2a2a2a)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-cccccc,#cccccc)] text-[0.82rem] cursor-pointer shrink-0">
                              {t('admin.eventTickets.save')}
                            </button>
                          </div>
                        </div>
                      ) : reg.characterType ? (
                        <Detail label={t('admin.eventTickets.detailCharacterType')} value={reg.characterType} />
                      ) : null}

                      <div>
                        <span className="text-[color:var(--acf-777777,#777777)] text-[0.8rem] block mb-1">{t('admin.characterHistory.editLabel')}</span>
                        <div className="flex flex-wrap items-center gap-2">
                          <select disabled={!canWrite || characterEditMutation.isPending} className={`${sel} min-w-0 max-w-full`}
                            aria-label={t('admin.characterHistory.editLabel')} data-testid="character-edit-override"
                            value={reg.characterEditOverride == null ? '' : String(reg.characterEditOverride)}
                            onChange={e => characterEditMutation.mutate({ id: reg.id, override: e.target.value === '' ? null : e.target.value === 'true' })}>
                            <option value="">{t(data.characterEditByEvent ? 'admin.characterHistory.editByEventOn' : 'admin.characterHistory.editByEventOff')}</option>
                            <option value="true">{t('admin.characterHistory.editOn')}</option>
                            <option value="false">{t('admin.characterHistory.editOff')}</option>
                          </select>
                          <button type="button" onClick={() => setHistoryId(reg.id)} data-testid="open-character-history"
                            className="text-[0.78rem] text-[color:var(--acf-88aaff,#88aaff)] bg-transparent border border-[color:var(--ac-333344,#333344)] rounded px-2 py-1 cursor-pointer">
                            {t('admin.characterHistory.open')}
                          </button>
                        </div>
                      </div>

                      {reg.characterGroup && <Detail label={t('admin.eventTickets.detailGroup')} value={reg.characterGroup} />}
                      {reg.assignedGroup && <Detail label={t('admin.eventTickets.detailAssignedGroup')} value={reg.assignedGroup} />}
                      {campGroups.length > 0 && (() => {
                        const camp = campOf(reg.id)
                        return (
                          <div>
                            <span className="text-[color:var(--acf-777777,#777777)] text-[0.8rem] block mb-1">{t('admin.campGroups.one')}</span>
                            <div className="flex items-center gap-2">
                              {camp && <CampBadge camp={camp} size={24} />}
                              {canWrite ? (
                                <select value={reg.campGroupId ?? ''} disabled={campMutation.isPending} className={`${sel} min-w-0`}
                                  aria-label={t('admin.campGroups.one')}
                                  onChange={e => campMutation.mutate({ id: reg.id, campGroupId: e.target.value || null })}>
                                  <option value="">{t('admin.campGroups.byGroup', {
                                    name: campGroups.find(c => c.groups.some(g => groupKey(g) === groupKey(reg.assignedGroup)))?.name ?? '—',
                                  })}</option>
                                  {campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
                                </select>
                              ) : <span>{camp?.name ?? '—'}</span>}
                            </div>
                          </div>
                        )
                      })()}
                      {reg.assignedRoom && <Detail label={t('admin.eventTickets.detailRoom')} value={reg.assignedRoom} />}
                      {reg.characterDescription && <Detail label={t('admin.eventTickets.detailCharacterDescription')} value={reg.characterDescription} />}
                      {reg.characterImageUrl && (
                        <div>
                          <span className="text-[color:var(--acf-777777,#777777)] text-[0.8rem] block mb-1">{t('admin.eventTickets.characterImageLabel')}</span>
                          <img
                            src={reg.characterImageUrl}
                            alt=""
                            onClick={() => setLightboxUrl(reg.characterImageUrl!)}
                            className="max-w-[150px] max-h-[150px] rounded object-cover border border-[color:var(--ac-333333,#333333)] cursor-zoom-in"
                          />
                        </div>
                      )}
                      {reg.transferNote && <Detail label={t('admin.eventTickets.detailTransferredTo')} value={reg.transferNote} />}

                      {/* Bewerbungen: je Bewerbung eine Karte, angenommen werden können mehrere, zugelassen höchstens eine */}
                      {apps.length > 1 && (
                        <p className="text-[0.82rem] font-semibold text-admin-muted">{t('admin.eventTickets.characterApplicationsCount', { count: apps.length })}</p>
                      )}
                      {apps.map((app, appIndex) => (
                        <div key={app.id} className="p-4 rounded-lg border"
                          style={{
                            background: app.isAdmitted ? 'var(--ac-0d1a0d,#0d1a0d)' : app.status === 'Accepted' ? 'var(--ac-0d1220,#0d1220)' : app.status === 'Rejected' ? 'var(--ac-1a0d0d,#1a0d0d)' : 'var(--ac-1a1500,#1a1500)',
                            borderColor: app.isAdmitted ? 'var(--ac-2a4a2a,#2a4a2a)' : app.status === 'Accepted' ? 'var(--ac-2a3a6a,#2a3a6a)' : app.status === 'Rejected' ? 'var(--ac-4a1a1a,#4a1a1a)' : 'var(--ac-4a4000,#4a4000)',
                          }}>
                          <div className="flex flex-wrap justify-between items-center gap-3 mb-3">
                            <span className="font-semibold text-[0.88rem] min-w-0" style={{ overflowWrap: 'anywhere' }}>
                              {apps.length > 1 ? t('admin.eventTickets.applicationNumbered', { number: appIndex + 1 }) : t('admin.eventTickets.characterApplicationTitle')}
                              {app.title ? ` · ${app.title}` : ''}
                            </span>
                            <span className="text-[0.75rem] text-admin-muted">
                              {t(`admin.characterApplication.status.${applicationState(app)}`, { defaultValue: app.status })}
                              {' · '}{new Date(app.createdAt).toLocaleDateString(uiLocale())}
                              {app.characterType ? ` · ${app.characterType}` : ''}
                            </span>
                          </div>

                          {app.reviewNote && (
                            <p className="text-[0.82rem] text-admin-muted mb-3">{t('admin.eventTickets.noteLabel', { note: app.reviewNote })}</p>
                          )}

                          {app.imageUrls?.[0] && (
                            <button onClick={() => setLightboxUrl(app.imageUrls![0])}
                              className="p-0 border-0 bg-transparent cursor-zoom-in block mb-3">
                              <img src={app.imageUrls[0]} alt={t('admin.eventTickets.characterImageLabel')}
                                className="w-[80px] h-[80px] object-cover rounded border border-admin-border hover:opacity-80 transition-opacity" />
                            </button>
                          )}

                          <a href={`/admin/character-applications/${app.id}`}
                            className="text-[color:var(--acf-88aaff,#88aaff)] text-[0.82rem] underline block mb-3">
                            {t('admin.eventTickets.viewFullApplication')}
                          </a>

                          {canReviewApplication(reg.participantCategoryId) && (
                            <ApplicationDecision app={app} otherAdmitted={!!admittedApp && admittedApp.id !== app.id}
                              busy={reviewMutation.isPending || admissionMutation.isPending}
                              onDecide={(decision, options) => reviewMutation.mutate({ appId: app.id, decision, ...options })}
                              onAdmission={admitted => admissionMutation.mutate({ appId: app.id, admitted })} />
                          )}
                        </div>
                      ))}
                    </div>
                  </div>

                  {/* Infosammlung-Vorschau */}
                  {infomailTemplates.length > 0 && (
                    <div className="mt-4 pt-4 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)]">
                      <div className="flex items-center gap-3 mb-3">
                        <span className="text-[0.8rem] text-[color:var(--acf-888888,#888888)] uppercase tracking-wide">{t('admin.eventTickets.infoCollectionLabel')}</span>
                        <button
                          onClick={() => {
                            if (infomailOpenId === reg.id) {
                              setInfomailOpenId(null)
                            } else {
                              setInfomailOpenId(reg.id)
                              setInfomailPreview(null)
                              setInfomailSendMsg(null)
                              if (infomailPreviewTemplateId)
                                loadInfomailPreview(reg.id, infomailPreviewTemplateId)
                            }
                          }}
                          className="text-[0.78rem] text-[color:var(--acf-88aaff,#88aaff)] bg-transparent border border-[color:var(--ac-333344,#333344)] rounded px-2 py-0.5 cursor-pointer">
                          {infomailOpenId === reg.id ? t('admin.eventTickets.close') : t('admin.eventTickets.show')}
                        </button>
                      </div>
                      {infomailOpenId === reg.id && (
                        <div>
                          <select
                            value={infomailPreviewTemplateId}
                            onChange={e => {
                              setInfomailPreviewTemplateId(e.target.value)
                              setInfomailPreview(null)
                              setInfomailSendMsg(null)
                              if (e.target.value) loadInfomailPreview(reg.id, e.target.value)
                            }}
                            className={`${sel} w-full mb-3`}
                            style={{ fontSize: '0.82rem' }}>
                            <option value="">{t('admin.eventTickets.chooseTemplatePlaceholder')}</option>
                            {infomailTemplates.map(tpl => <option key={tpl.id} value={tpl.id}>{tpl.name}</option>)}
                          </select>
                          {infomailLoading && (
                            <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)]">{t('admin.common.loading')}</p>
                          )}
                          {infomailPreview && (
                            <>
                              <p className="text-[0.75rem] mb-2" style={{ color: 'var(--acf-555555,#555555)' }}>
                                {t('admin.eventTickets.ticketTypePrefix')} <span style={{ color: infomailPreview.ticketType ? 'var(--acf-88aaff,#88aaff)' : 'var(--acf-ff8888,#ff8888)' }}>
                                  {infomailPreview.ticketType || t('admin.eventTickets.ticketTypeNotDetected')}
                                </span>
                              </p>
{/* Infomail-HTML stammt aus Vorlagen (auch von Rollen ohne Admin) — nur abgeschottet anzeigen */}
                              <iframe sandbox="" title={infomailPreview.templateName}
                                className="w-full border border-[color:var(--ac-333333,#333333)] rounded bg-white" style={{ height: 400 }}
                                srcDoc={`<style>body{margin:12px;font:14px sans-serif;color:#111}</style>${infomailPreview.html}`} />
                              {canSendInfomail && (
                                <div className="flex items-center gap-3 mt-2">
                                  <button
                                    disabled={singleInfomailMutation.isPending}
                                    onClick={() => {
                                      if (confirm(t('admin.eventTickets.confirmSendToPerson', { name: `${reg.firstName} ${reg.lastName}` })))
                                        singleInfomailMutation.mutate({ templateId: infomailPreviewTemplateId, registrationId: reg.id })
                                    }}
                                    className="text-[0.82rem] text-[color:var(--acf-88aaff,#88aaff)] bg-transparent border border-[color:var(--ac-333344,#333344)] rounded px-3 py-1 cursor-pointer">
                                    {t('admin.eventTickets.sendToPerson')}
                                  </button>
                                  {infomailSendMsg && <span className={`text-[0.78rem] ${infomailSendMsg.ok ? 'text-[color:var(--acf-77cc77,#77cc77)]' : 'text-[color:var(--acf-ff8888,#ff8888)]'}`}>{infomailSendMsg.text}</span>}
                                </div>
                              )}
                            </>
                          )}
                        </div>
                      )}
                    </div>
                  )}

                  {/* Mail-Protokoll */}
                  <RegistrationMailLog slug={slug!} registrationId={reg.id} />

                  {/* Transfer — deaktiviert */}
                </div>
              )}
            </div>
          )
        })}
      </div>

      {historyId && (() => {
        const reg = data.registrations.find(r => r.id === historyId)
        return reg && (
          <CharacterHistoryModal slug={slug!} registrationId={reg.id} name={`${reg.firstName} ${reg.lastName}`}
            changedAt={reg.characterChangedAt} canWrite={canWrite} onClose={closeHistory} />
        )
      })()}

      {/* Gelöschte anzeigen Checkbox */}
      {data.registrations.some(r => r.isDeleted) && (
        <div className="mt-5 pt-4 border-t border-[color:var(--ac-222222,#222222)]">
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer', fontSize: '0.85rem', color: 'var(--acf-888888,#888888)' }}>
            <input type="checkbox" checked={showDeleted} onChange={e => setShowDeleted(e.target.checked)} />
            {t('admin.eventTickets.showDeletedTickets', { count: data.registrations.filter(r => r.isDeleted).length })}
          </label>
        </div>
      )}

      {/* Lösch-Bestätigung Modal */}
      {deletingId && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.8)', zIndex: 200, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: isMobile ? '1rem' : 0 }}
          onClick={() => setDeletingId(null)}>
          <div style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-5a1a1a,#5a1a1a)', borderRadius: 8, width: '100%', maxWidth: 400, padding: isMobile ? '1.25rem' : '1.5rem', maxHeight: isMobile ? '85dvh' : '85vh', overflowY: 'auto' }}
            onClick={e => e.stopPropagation()}>
            <h2 style={{ fontSize: '1rem', fontWeight: 600, marginBottom: 12, color: 'var(--acf-ff8888,#ff8888)' }}>{t('admin.eventTickets.deleteConfirmTitle')}</h2>
            <p style={{ fontSize: '0.85rem', color: 'var(--acf-aaaaaa,#aaaaaa)', marginBottom: 16 }}>
              {(() => {
                const reg = data.registrations.find(r => r.id === deletingId)
                return reg ? `${reg.firstName} ${reg.lastName} — ${data.categories[reg.participantCategoryId] ?? ''}` : ''
              })()}
            </p>
            <p style={{ fontSize: '0.82rem', color: 'var(--acf-888888,#888888)', marginBottom: 20 }}>
              {t('admin.eventTickets.deleteWarning')}
            </p>
            <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: '0.85rem', color: 'var(--acf-cccccc,#cccccc)', marginBottom: 20, cursor: 'pointer' }}>
              <input type="checkbox" checked={deleteWithEmail} onChange={e => setDeleteWithEmail(e.target.checked)} />
              {t('admin.eventTickets.sendEmailToParticipant')}
            </label>
            <div style={{ display: 'flex', gap: 10, justifyContent: 'flex-end', flexWrap: 'wrap' }}>
              <button onClick={() => setDeletingId(null)}
                style={{ padding: isMobile ? '10px 18px' : '7px 18px', background: 'transparent', border: '1px solid var(--ac-444444,#444444)', borderRadius: 6, color: 'var(--acf-888888,#888888)', fontSize: '0.85rem', cursor: 'pointer' }}>
                {t('admin.eventTickets.cancel')}
              </button>
              <button
                disabled={deleteMutation.isPending}
                onClick={() => deleteMutation.mutate({ id: deletingId, sendEmail: deleteWithEmail })}
                style={{ padding: isMobile ? '10px 18px' : '7px 18px', background: 'var(--ac-5a1a1a,#5a1a1a)', border: '1px solid var(--ac-8a2a2a,#8a2a2a)', borderRadius: 6, color: 'var(--acf-ff8888,#ff8888)', fontSize: '0.85rem', fontWeight: 600, cursor: 'pointer' }}>
                {deleteMutation.isPending ? t('admin.eventTickets.deleting') : t('admin.eventTickets.deletePermanently')}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Edit modal */}
      {editingId && editForm && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.8)', zIndex: 200, display: 'flex', alignItems: 'flex-start', justifyContent: 'center', padding: isMobile ? '0.5rem 0.5rem 0' : '2rem 1rem', overflowY: 'auto' }}
          onClick={() => { setEditingId(null); setEditForm(null) }}>
          <div style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 8, width: '100%', maxWidth: 680, padding: isMobile ? '1rem 1rem 0' : '1.5rem', flexShrink: 0 }}
            onClick={e => e.stopPropagation()}>
            <div className="flex justify-between items-center mb-5">
              <h2 className="text-[1.1rem] font-semibold">{t('admin.eventTickets.editRegistrationTitle')}</h2>
              <button onClick={() => { setEditingId(null); setEditForm(null) }}
                className="text-[color:var(--acf-888888,#888888)] bg-transparent border-0 text-[1.3rem] cursor-pointer leading-none max-md:w-9 max-md:h-9 max-md:-mr-2">✕</button>
            </div>

            <div className="flex flex-col gap-4 text-[0.88rem]">
              <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                <label className="flex flex-col gap-1">
                  <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.firstName')}</span>
                  <input className={`${sel} w-full`} value={editForm.firstName}
                    onChange={e => setEditForm(f => f && ({ ...f, firstName: e.target.value }))} />
                </label>
                <label className="flex flex-col gap-1">
                  <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.lastName')}</span>
                  <input className={`${sel} w-full`} value={editForm.lastName}
                    onChange={e => setEditForm(f => f && ({ ...f, lastName: e.target.value }))} />
                </label>
              </div>
              <label className="flex flex-col gap-1">
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.email')}</span>
                <input type="email" className={`${sel} w-full`} value={editForm.email}
                  onChange={e => setEditForm(f => f && ({ ...f, email: e.target.value }))} />
              </label>
              <label className="flex flex-col gap-1">
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.address')}</span>
                <textarea className={`${sel} w-full`} style={{ minHeight: 70, resize: 'vertical' }} value={editForm.address}
                  onChange={e => setEditForm(f => f && ({ ...f, address: e.target.value }))} />
              </label>
              <label className="flex flex-col gap-1" style={{ width: 'fit-content' }}>
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.birthDate')}</span>
                <input type="date" className={sel} value={editForm.birthDate}
                  onChange={e => setEditForm(f => f && ({ ...f, birthDate: e.target.value }))} />
              </label>
              <label className="flex flex-col gap-1">
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.ticketCategory')}</span>
                <select className={`${sel} w-full`} value={editForm.participantCategoryId}
                  onChange={e => setEditForm(f => f && ({ ...f, participantCategoryId: e.target.value }))}>
                  {Object.entries(data.categories).map(([id, name]) => (
                    <option key={id} value={id}>{name}</option>
                  ))}
                </select>
              </label>
              {(() => {
                const editingReg = data.registrations.find(r => r.id === editingId)
                const selfServiceAddons = editingReg?.selfServiceAddons ?? []
                if (selfServiceAddons.length === 0) return null
                return (
                  <div className="flex flex-col gap-1">
                    <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.rebookedAddonsLabel')}</span>
                    <div className="flex flex-col gap-1 pl-1">
                      {selfServiceAddons.map(sa => (
                        <div key={sa.additionalBookingId} className="flex items-center gap-2 text-[0.85rem]">
                          <span className="text-[color:var(--acf-dddddd,#dddddd)]">{data.additionalBookings[sa.additionalBookingId] ?? sa.additionalBookingId}</span>
                          {sa.status === 'Waitlisted'
                            ? <span className="text-[0.75rem] text-[color:var(--acf-ffaa88,#ffaa88)]">{t('admin.eventTickets.waitlistPosition', { position: sa.waitlistPosition })}</span>
                            : <span className="text-[0.75rem] text-[color:var(--acf-666666,#666666)]">{t('admin.eventTickets.booked')}</span>}
                          <button
                            onClick={() => {
                              if (confirm(t('admin.eventTickets.removeRebookingSimpleConfirm')))
                                apiClient.delete(`/events/${slug}/registrations/${editingId}/selfservice-addons/${sa.additionalBookingId}`)
                                  .then(() => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }))
                            }}
                            style={{ background: 'none', border: 'none', color: 'var(--acf-c04040,#c04040)', cursor: 'pointer', fontSize: '0.75rem', padding: 0 }}>
                            {t('admin.eventTickets.removeShort')}
                          </button>
                        </div>
                      ))}
                    </div>
                  </div>
                )
              })()}
              {(() => {
                // Rabatte nach Prüfung entfernen oder nachträglich gewähren (Beträge der Option für die gewählte Ticketart)
                const reg = data.registrations.find(r => r.id === editingId)
                const current = reg?.discounts ?? []
                const addable = (data.discountOptions ?? [])
                  .filter(o => !current.some(d => d.discountOptionId === o.id))
                  .map(o => ({ o, amount: o.perCategory ? o.categoryAmounts[editForm.participantCategoryId] : o.amount }))
                  .filter((x): x is { o: TicketsDiscountOption; amount: number } => x.amount != null && x.amount > 0)
                if (current.length === 0 && addable.length === 0) return null
                const label = (l: string) => l || t('admin.eventTickets.discountDefault')
                const toggle = (field: 'keepDiscountIds' | 'addDiscountOptionIds', id: string, on: boolean) =>
                  setEditForm(f => f && ({ ...f, [field]: on ? [...f[field], id] : f[field].filter(x => x !== id) }))
                return (
                  <div className="flex flex-col gap-1" data-testid="edit-discounts">
                    <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.discountsLabel')}</span>
                    {current.map(d => (
                      <label key={d.id} className="flex items-start gap-2 cursor-pointer pl-1">
                        <input type="checkbox" className="mt-1" checked={editForm.keepDiscountIds.includes(d.id)}
                          onChange={e => toggle('keepDiscountIds', d.id, e.target.checked)} />
                        <span className="text-[color:var(--acf-dddddd,#dddddd)]">
                          {t('admin.eventTickets.discountEdit', { label: label(d.label), amount: fmt(d.amount) })}
                          {d.code && <span className="block text-[0.78rem] text-[color:var(--acf-99aa99,#99aa99)]">{t('admin.eventTickets.discountCode', { label: label(d.label), code: d.code })}</span>}
                          {d.reason && <span className="block text-[0.78rem] text-[color:var(--acf-99aa99,#99aa99)] whitespace-pre-wrap">{d.reason}</span>}
                        </span>
                      </label>
                    ))}
                    {addable.map(({ o, amount }) => (
                      <label key={o.id} className="flex items-center gap-2 cursor-pointer pl-1">
                        <input type="checkbox" checked={editForm.addDiscountOptionIds.includes(o.id)}
                          onChange={e => toggle('addDiscountOptionIds', o.id, e.target.checked)} />
                        <span className="text-[color:var(--acf-dddddd,#dddddd)]">{t('admin.eventTickets.discountEdit', { label: label(o.label), amount: fmt(amount) })}</span>
                      </label>
                    ))}
                  </div>
                )
              })()}
              {Object.keys(data.additionalBookings).length > 0 && (
                <div className="flex flex-col gap-1">
                  <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.adminAddonsLabel')}</span>
                  <div className="flex flex-col gap-1 pl-1">
                    {Object.entries(data.additionalBookings).map(([id, name]) => {
                      const cap = data.addonCapacities?.[id]
                      const remaining = cap?.totalCapacity != null ? Math.max(0, cap.totalCapacity - cap.bookedCount) : null
                      const isSoldOut = remaining === 0
                      return (
                        <label key={id} className="flex items-center gap-2 cursor-pointer">
                          <input type="checkbox"
                            checked={editForm.additionalBookingIds.includes(id)}
                            onChange={e => setEditForm(f => {
                              if (!f) return f
                              const ids = e.target.checked
                                ? [...f.additionalBookingIds, id]
                                : f.additionalBookingIds.filter(x => x !== id)
                              return { ...f, additionalBookingIds: ids }
                            })} />
                          <span className="text-[color:var(--acf-dddddd,#dddddd)]">{name}</span>
                          {remaining !== null && (
                            isSoldOut
                              ? <span className="text-[0.75rem] text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.eventTickets.soldOut')}</span>
                              : <span className="text-[0.75rem] text-[color:var(--acf-666666,#666666)]">{t('admin.eventTickets.remaining', { count: remaining })}</span>
                          )}
                          {cap?.waitlistedCount != null && cap.waitlistedCount > 0 && (
                            <span className="text-[0.75rem] text-[color:var(--acf-ffaa88,#ffaa88)]">{t('admin.eventTickets.waitlistShort', { count: cap.waitlistedCount })}</span>
                          )}
                        </label>
                      )
                    })}
                  </div>
                </div>
              )}
              <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                <label className="flex flex-col gap-1">
                  <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.detailCharacterName')}</span>
                  <input className={`${sel} w-full`} value={editForm.characterName}
                    onChange={e => setEditForm(f => f && ({ ...f, characterName: e.target.value }))} />
                </label>
                <label className="flex flex-col gap-1">
                  <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.characterGroup')}</span>
                  <input className={`${sel} w-full`} list="assigned-groups" maxLength={120} value={editForm.characterGroup}
                    onChange={e => setEditForm(f => f && ({ ...f, characterGroup: e.target.value }))} />
                </label>
              </div>
              <label className="flex flex-col gap-1">
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.characterDescription')}</span>
                <textarea className={`${sel} w-full`} style={{ minHeight: 90, resize: 'vertical' }} value={editForm.characterDescription}
                  onChange={e => setEditForm(f => f && ({ ...f, characterDescription: e.target.value }))} />
              </label>
              <label className="flex flex-col gap-1">
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.detailTransferredTo')}</span>
                <input className={`${sel} w-full`} value={editForm.transferNote}
                  onChange={e => setEditForm(f => f && ({ ...f, transferNote: e.target.value }))}
                  placeholder={t('admin.eventTickets.transferredToPlaceholder')} />
              </label>
              <label className="flex flex-col gap-1">
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.importantInfoOt')}</span>
                <textarea className={`${sel} w-full`} style={{ minHeight: 60, resize: 'vertical' }} value={editForm.importantInfo}
                  onChange={e => setEditForm(f => f && ({ ...f, importantInfo: e.target.value }))} />
              </label>
              <label className="flex flex-col gap-1">
                <span className="text-[color:var(--acf-888888,#888888)]">{t('admin.eventTickets.categoryInfoLabel')}</span>
                <input className={sel} value={editForm.categoryInfo}
                  onChange={e => setEditForm(f => f && ({ ...f, categoryInfo: e.target.value }))} />
              </label>
            </div>

            {/* Handy: Speichern-Leiste bleibt beim Scrollen unten sichtbar */}
            <div className="flex gap-3 mt-6 justify-end max-md:sticky max-md:bottom-0 max-md:-mx-4 max-md:px-4 max-md:py-3 max-md:mt-4 max-md:bg-[color:var(--ac-1a1a1a,#1a1a1a)] max-md:border-t max-md:border-[color:var(--ac-333333,#333333)]">
              <button onClick={() => { setEditingId(null); setEditForm(null) }}
                className="px-4 py-2 max-md:py-2.5 bg-transparent border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-888888,#888888)] text-[0.88rem] cursor-pointer">
                {t('admin.eventTickets.cancel')}
              </button>
              <button onClick={() => editMutation.mutate({ id: editingId, form: editForm })}
                disabled={editMutation.isPending}
                className="px-5 py-2 max-md:py-2.5 max-md:flex-1 bg-[#4466ff] border-0 rounded text-white font-semibold text-[0.88rem] cursor-pointer">
                {editMutation.isPending ? t('admin.eventTickets.saving') : t('admin.eventTickets.save')}
              </button>
            </div>
            {editMutation.isError && (
              <p className="text-[color:var(--acf-ff6666,#ff6666)] text-[0.82rem] mt-2 text-right max-md:pb-3" role="alert">{errorText(editMutation.error) ?? t('admin.eventTickets.saveFailed')}</p>
            )}
          </div>
        </div>
      )}

      {/* Lightbox */}
      {lightboxUrl && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center"
          style={{ background: 'rgba(0,0,0,0.85)' }}
          onClick={() => setLightboxUrl(null)}>
          <img src={lightboxUrl} alt=""
            className="max-w-[90vw] max-h-[90vh] rounded-lg shadow-2xl object-contain"
            onClick={e => e.stopPropagation()} />
          <button
            onClick={() => setLightboxUrl(null)}
            className="absolute top-4 right-6 text-white text-[2rem] leading-none bg-transparent border-0 cursor-pointer opacity-70 hover:opacity-100
              max-md:top-2 max-md:right-2 max-md:w-11 max-md:h-11 max-md:rounded-full max-md:bg-black/50">
            ×
          </button>
        </div>
      )}
      {showGroupsModal && (
        <GroupsModal
          slug={slug!}
          groups={assignedGroups}
          overrides={groupColorOverrides}
          onChange={handleGroupColorChange}
          onClose={() => setShowGroupsModal(false)}
        />
      )}

      {testPayModal && (
        <div style={{
          position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)',
          display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1000,
        }} onClick={() => setTestPayModal(null)}>
          <div style={{
            background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-3a3020,#3a3020)', borderRadius: 10,
            padding: isMobile ? '20px' : '28px 32px', width: 360, maxWidth: isMobile ? 'calc(100vw - 2rem)' : '90vw',
            maxHeight: isMobile ? '85dvh' : '85vh', overflowY: 'auto',
          }} onClick={e => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 6px', color: 'var(--acf-d4a84b,#d4a84b)', fontSize: '1rem', fontWeight: 700 }}>
              {t('admin.eventTickets.testPaymentRequestTitle')}
            </h3>
            <p style={{ margin: '0 0 18px', color: 'var(--acf-888888,#888888)', fontSize: '0.82rem' }}>
              {t('admin.eventTickets.testPaymentRequestHint')}
            </p>
            <label style={{ display: 'block', color: 'var(--acf-888888,#888888)', fontSize: '0.78rem', marginBottom: 6 }}>
              {t('admin.eventTickets.targetEmailLabel')}
            </label>
            <input
              autoFocus
              type="email"
              value={testPayEmail}
              onChange={e => setTestPayEmail(e.target.value)}
              onKeyDown={e => { if (e.key === 'Enter' && testPayEmail) testPaymentMutation.mutate({ regId: testPayModal.regId, email: testPayEmail }) }}
              placeholder={t('admin.eventTickets.testPayEmailPlaceholder')}
              style={{
                display: 'block', width: '100%', boxSizing: 'border-box',
                padding: '8px 12px', background: 'var(--ac-0f0f0f,#0f0f0f)', border: '1px solid var(--ac-444444,#444444)',
                borderRadius: 6, color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.9rem', marginBottom: 16,
              }}
            />
            {testPaySent && <p style={{ color: 'var(--acf-66dd66,#66dd66)', fontSize: '0.82rem', margin: '0 0 12px' }}>{t('admin.eventTickets.testMailQueued')}</p>}
            {testPayError && <p style={{ color: 'var(--acf-ff8888,#ff8888)', fontSize: '0.82rem', margin: '0 0 12px' }}>{testPayError}</p>}
            <div style={{ display: 'flex', gap: 10, justifyContent: 'flex-end', flexWrap: 'wrap' }}>
              <button
                onClick={() => setTestPayModal(null)}
                style={{ padding: '8px 18px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 6, color: 'var(--acf-aaaaaa,#aaaaaa)', cursor: 'pointer', fontSize: '0.88rem' }}>
                {t('admin.eventTickets.cancel')}
              </button>
              <button
                onClick={() => { if (testPayEmail) testPaymentMutation.mutate({ regId: testPayModal.regId, email: testPayEmail }) }}
                disabled={!testPayEmail || testPaymentMutation.isPending}
                style={{ padding: '8px 18px', background: 'var(--ac-3a2a0a,#3a2a0a)', border: '1px solid var(--ac-6a4a1a,#6a4a1a)', borderRadius: 6, color: 'var(--acf-d4a84b,#d4a84b)', cursor: 'pointer', fontWeight: 700, fontSize: '0.88rem', opacity: (!testPayEmail || testPaymentMutation.isPending) ? 0.5 : 1 }}>
                {testPaymentMutation.isPending ? t('admin.eventTickets.sending') : t('admin.eventTickets.sendTestMail')}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}

function Detail({ label, value, mono }: { label: string; value: string; mono?: boolean }) {
  return (
    <div className="flex gap-1 flex-wrap items-start">
      <span className="text-[color:var(--acf-777777,#777777)] min-w-[130px] shrink-0 text-[0.82rem] pt-0.5">{label}:</span>
      <span className="text-[color:var(--acf-dddddd,#dddddd)] whitespace-pre-wrap text-[0.85rem]"
        style={{ fontFamily: mono ? 'monospace' : undefined, letterSpacing: mono ? '0.04em' : undefined }}>
        {value}
      </span>
    </div>
  )
}

const sel = 'px-2 py-1.5 bg-admin-surface border border-admin-border rounded text-admin-text text-[0.85rem] cursor-pointer'

// Kleine Marke in der Platzanzeige (überbucht / Warteliste), farbig hinterlegt statt „+1“ neben den Zahlen
function SeatBadge({ color, children }: { color: string; children: ReactNode }) {
  return (
    <span style={{
      display: 'inline-block', marginLeft: 4, padding: '0 6px', borderRadius: 9, lineHeight: 1.5,
      fontSize: '0.7rem', fontWeight: 600, color, background: `color-mix(in srgb, ${color} 13%, transparent)`, border: `1px solid color-mix(in srgb, ${color} 40%, transparent)`,
    }}>
      {children}
    </span>
  )
}
