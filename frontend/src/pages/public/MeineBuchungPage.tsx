import { useState, useEffect, useEffectEvent, useMemo } from 'react'
import { useSearchParams, Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { applicationState } from '../../utils/applicationState'
import { apiClient } from '../../api/client'
import { localize } from '../../utils/localize'
import { useContentText } from '../../i18n/content'
import TicketCodeCard, { type TicketCodeInfo } from '../../components/TicketCodeCard'
import MyPlaceSection from '../../components/public/MyPlaceSection'
import CurrentPaymentRequest from '../../components/public/CurrentPaymentRequest'
import type { InvoiceData } from '../admin/pdf/types'
import { eventDate } from '../../utils/eventDate'
import { feeText, money, PHASE_COLORS } from '../../utils/cancellationPolicy'
import { addonCancellationText } from '../../utils/addonCancellation'
import { amount, euro } from '../../utils/money'
import { uiLocale } from '../../utils/format'
import { localeOf } from '../../i18n/languages'
import { useDialogs } from '../../components/ui/DialogProvider'
import type { ApiError } from '../../types'
import { errorText } from '../../utils/errorText'

interface Booking {
  id: string
  firstName: string
  lastName: string
  email: string
  status: string
  transferNote?: string
  createdAt: string
  characterName?: string
  characterGroup?: string
  characterType?: string
  // Nur wenn die Charakterdaten gerade angepasst werden dürfen; lastDay = letzter Tag der Frist
  characterEdit?: { lastDay?: string | null } | null
  event: { title: string; titleEn?: string | null; slug: string; startDate: string; endDate: string; vatPercent?: number | null }
  category?: { name: string; price?: number }
  priceItems?: { name: string; price: number }[]
  paidAmount?: number | null
  // Maßgebliche Bewerbung (zugelassen, sonst neueste angenommene, in Prüfung oder abgelehnte); alle stehen in applications
  application?: {
    id: string
    status: string
    isAdmitted?: boolean
    reviewNote?: string
    createdAt: string
    characterType?: string
    description: string
    imageUrls?: string[]
  }
  applications?: { id: string; title?: string | null; status: string; isAdmitted?: boolean; createdAt: string; characterType?: string | null }[]
  requiresApplication?: boolean
  characterTypes?: string[]
  ticketNumber?: number | null
  ticketCode?: TicketCodeInfo | null
  // Knopf "Mit PayPal bezahlen" (offener Betrag), nur wenn die Veranstaltung PayPal anbietet und zur Zahlung aufgefordert wurde
  payPal?: { url: string; amount: number; reference: string } | null
  // Knopf "Jetzt online bezahlen" (offener Betrag über Stripe), nur wenn die Online-Zahlung eingerichtet ist und die Veranstaltung sie anbietet
  stripe?: { amount: number } | null
  // Knopf "Zahlungsdaten neu anfordern": Zahlung offen und Zahlungsdaten hinterlegt
  canRequestPaymentData?: boolean
  cancellation?: CancellationInfoData
  // Preisstufen: festgeschriebener Preis bzw. Preis der laufenden Stufe und was danach gilt
  priceStage?: {
    locked: boolean; lockedLabel?: string | null; lockedOn?: string | null; price?: number | null
    label?: string | null; customLabel?: string | null; endsOn?: string | null; nextPrice?: number | null; nextEndsOn?: string | null
  } | null
  // Angefragte Übertragung (Link an die Ersatzperson verschickt) bzw. Übernahme, die auf die Bestätigung der Orga wartet
  transferRequest?: { name: string; email: string; requestedAt: string } | null
  transferPendingApproval?: { name: string; email: string } | null
  // Rechnung/Quittung zum Herunterladen (nur wenn die Orga das freigegeben hat)
  documents?: { invoice: boolean; receipt: boolean }
}

// Storno-Staffel des Tickets (TicketPortalController.CancellationDto): aktuelle Stufe, Stufen mit Ende (lastDay, time nur
// wenn nicht am Tagesende), Gebühr/Rückzahlung beim Storno jetzt, was selbst geht und wie ein Storno ausgegangen ist
type CancellationPhaseName = 'Open' | 'Free' | 'Fee' | 'Transfer' | 'Closed'
interface CancellationStageInfo { phase: 'Free' | 'Fee' | 'Transfer'; lastDay: string; time?: string | null; current: boolean; past: boolean }
interface CancellationInfoData {
  configured: boolean
  phase: CancellationPhaseName
  unconfirmedFree: boolean
  stages: CancellationStageInfo[]
  canSelfCancel: boolean
  canTransfer: boolean
  fee?: { feeType: 'Percent' | 'Fixed'; feeValue: number; amount: number; paid: number; refund: number; outstanding: number } | null
  paid: number
  cancelledAt?: string | null
  cancelledBySelf?: boolean
  cancelledFree?: boolean
  cancellationFee?: number | null
}

// "2026-07-04" als Kalendertag (ohne Zeitzonenverschiebung)
function formatDay(iso: string, lang: string) {
  const [y, m, d] = iso.split('-').map(Number)
  return new Date(y, m - 1, d).toLocaleDateString(localeOf(lang))
}

interface AvailableAddon {
  id: string
  name: string
  description?: string | null
  price?: number | null
  totalCapacity?: number | null
  bookedCount: number
  available?: number | null
  isBooked: boolean
  myStatus?: string | null
  myWaitlistPosition?: number | null
  // Storno jetzt: Stufe der Storno-Staffel des Tickets und was davon fällig bliebe (0 = kostenfrei)
  cancelPhase?: string | null
  cancelFee?: number | null
  // Storno-Art der Zusatzbuchung; canCancel = false: nicht selbst stornierbar (Warteliste geht immer)
  cancelMode?: string | null
  cancelTerms?: string | null
  canCancel?: boolean
}

// Beispielbuchung für die Vorschau im Admin-Bereich, in der Sprache der Oberfläche
const previewBooking = (t: TFunction): Booking => ({
  id: 'preview',
  firstName: t('public.myBooking.previewData.firstName'),
  lastName: t('public.myBooking.previewData.lastName'),
  email: t('public.myBooking.previewData.email'),
  status: 'Confirmed',
  createdAt: new Date().toISOString(),
  characterName: t('public.myBooking.previewData.characterName'),
  characterGroup: t('public.myBooking.previewData.characterGroup'),
  event: {
    title: t('public.myBooking.previewData.eventTitle'),
    slug: 'sidequest-2025',
    startDate: '2025-08-15T00:00:00Z',
    endDate: '2025-08-18T00:00:00Z',
  },
  category: { name: t('public.myBooking.previewData.category'), price: 120 },
  priceItems: [{ name: t('public.myBooking.previewData.category'), price: 120 }],
  paidAmount: 50,
})

// Online-Zahlung (Stripe): Die Rückkehradresse enthält bewusst weder E-Mail noch Zugangscode (sie geht an Stripe). Damit die
// Buchung nach der Zahlung wieder offen ist, merkt sich dieser Tab beides für die Dauer der Zahlung.
const STRIPE_RETURN_KEY = 'larpart.stripeReturn'
const STRIPE_RETURN_MAX_AGE_MS = 2 * 60 * 60 * 1000

function storedStripeReturn(): { email: string; code: string } | null {
  try {
    const raw = sessionStorage.getItem(STRIPE_RETURN_KEY)
    if (!raw) return null
    const value = JSON.parse(raw) as { email?: unknown; code?: unknown; at?: unknown }
    if (typeof value.email !== 'string' || typeof value.code !== 'string' || typeof value.at !== 'number') return null
    return Date.now() - value.at <= STRIPE_RETURN_MAX_AGE_MS ? { email: value.email, code: value.code } : null
  } catch {
    return null
  }
}

function forgetStripeReturn() {
  try { sessionStorage.removeItem(STRIPE_RETURN_KEY) } catch { /* Speicher gesperrt: nichts zu entfernen */ }
}

type StripeMessage = { kind: 'ok' | 'info' | 'error'; text: string }
const STRIPE_MESSAGE_CLS: Record<StripeMessage['kind'], string> = {
  ok: 'bg-[#f0faf0] border-[#7abf7a] text-[#1a6b1a]',
  info: 'bg-[#fffbe6] border-[#e0d080] text-[#665500]',
  error: 'bg-[#fff0f0] border-[#e0c0c0] text-[#882222]',
}

const inputCls = "w-full px-3 py-[0.6rem] bg-bg border border-border rounded text-content text-sm box-border"

// Zusatzbuchungen: Farben aus dem Design der Instanz gemischt, damit Text in hellem und dunklem Design lesbar bleibt
// (früher feste dunkle Hintergründe, auf denen der Name im hellen Design unsichtbar war)
const ADDON_COLORS = {
  ok: 'color-mix(in srgb, #1f9d3a 70%, var(--color-content))',
  warn: 'color-mix(in srgb, #d9822b 75%, var(--color-content))',
  danger: 'color-mix(in srgb, #d9342b 75%, var(--color-content))',
  bookedBg: 'color-mix(in srgb, #1f9d3a 12%, var(--color-surface))',
  bookedBorder: 'color-mix(in srgb, #1f9d3a 50%, var(--color-border))',
}

export default function MeineBuchungPage() {
  const { t, i18n } = useTranslation()
  const { confirm } = useDialogs()
  // Selbst gepflegte Inhalte (Ticketart, Charaktertyp, Zusatzbuchung, Stufenbezeichnung). Die Preisposten (priceItems)
  // baut der Server schon in der Sprache der Anfrage – die bleiben, wie sie kommen.
  const tc = useContentText()
  const STATUS_LABEL: Record<string, { label: string; color: string }> = {
    Pending: { label: t('public.myBooking.status.Pending'), color: '#a06000' },
    Confirmed: { label: t('public.myBooking.status.Confirmed'), color: '#1a55bb' },
    Waitlisted: { label: t('public.myBooking.status.Waitlisted'), color: '#a06000' },
    Paid: { label: t('public.myBooking.status.Paid'), color: '#1a7a1a' },
    PartialPayment: { label: t('public.myBooking.status.PartialPayment'), color: '#3a7a10' },
    Cancelled: { label: t('public.myBooking.status.Cancelled'), color: '#c00000' },
    Transferred: { label: t('public.myBooking.status.Transferred'), color: '#555555' },
  }

  const [params, setParams] = useSearchParams()
  const isPreview = params.get('preview') === '1'
  const preview = useMemo(() => previewBooking(t), [t])
  // Rückkehr von der Stripe-Bezahlseite (?stripe=success&session_id=… bzw. ?stripe=cancel)
  const stripeReturn = !isPreview && (params.get('stripe') === 'success' || params.get('stripe') === 'cancel') ? params.get('stripe') : null
  const [returning] = useState(() => stripeReturn ? storedStripeReturn() : null)
  const [email, setEmail] = useState(params.get('email') ?? returning?.email ?? '')
  const [code, setCode] = useState(params.get('code') ?? returning?.code ?? '')
  const [booking, setBooking] = useState<Booking | null>(null)
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [actionLoading, setActionLoading] = useState(false)
  const [actionMsg, setActionMsg] = useState<string | null>(null)
  const [newCharType, setNewCharType] = useState('')
  const [charTypeLoading, setCharTypeLoading] = useState(false)
  const [charTypeMsg, setCharTypeMsg] = useState<string | null>(null)

  // "Code vergessen?": Zugangscodes an die eingegebene Adresse schicken lassen
  const [forgotOpen, setForgotOpen] = useState(false)
  const [forgotLoading, setForgotLoading] = useState(false)
  const [forgotMsg, setForgotMsg] = useState<{ ok: boolean; text: string } | null>(null)

  // DSGVO-Auskunft: geht als einmaliger Download-Link an die Adresse der Buchung, nicht direkt in den Browser
  const [dataLoading, setDataLoading] = useState(false)
  const [dataMsg, setDataMsg] = useState<{ ok: boolean; text: string } | null>(null)
  // Ticketübertragung: Formular für Name und E-Mail der Ersatzperson
  const [transferOpen, setTransferOpen] = useState(false)
  const [transferName, setTransferName] = useState('')
  const [transferEmail, setTransferEmail] = useState('')
  const [transferError, setTransferError] = useState<string | null>(null)
  // Zahlungsdaten neu anfordern: die Zahlungsaufforderung geht noch einmal an die Adresse der Buchung
  const [payLoading, setPayLoading] = useState(false)
  const [payMsg, setPayMsg] = useState<{ ok: boolean; text: string } | null>(null)
  // Online-Zahlung: Weiterleitung zur Bezahlseite bzw. Prüfung nach der Rückkehr läuft
  const [stripeLoading, setStripeLoading] = useState(false)
  const [stripeMsg, setStripeMsg] = useState<StripeMessage | null>(null)

  const [addons, setAddons] = useState<AvailableAddon[] | null>(null)
  const [docLoading, setDocLoading] = useState<'invoice' | 'receipt' | null>(null)
  const [docError, setDocError] = useState<string | null>(null)
  const [addonLoading, setAddonLoading] = useState(false)
  const [addonMsg, setAddonMsg] = useState<Record<string, string>>({})

  const autoLoad = (params.get('email') && params.get('code')) || returning

  useState(() => {
    if (autoLoad && !isPreview) loadBooking()
  })

  // Zusatzbuchungen je geladener Buchung einmal holen; das Effekt-Ereignis liest Buchung und Code im aktuellen Stand,
  // ohne dass jede Änderung daran neu lädt
  const loadAddonsOnce = useEffectEvent(() => { if (!isPreview) void loadAddons() })
  const bookingId = booking?.id
  useEffect(() => {
    if (bookingId) loadAddonsOnce()
  }, [bookingId])

  // Zurück-Knopf des Browsers von der Bezahlseite: Die Seite kommt unverändert aus dem Zwischenspeicher, der Knopf wäre noch gesperrt
  useEffect(() => {
    const onShow = (e: PageTransitionEvent) => { if (e.persisted) setStripeLoading(false) }
    window.addEventListener('pageshow', onShow)
    return () => window.removeEventListener('pageshow', onShow)
  }, [])

  async function loadBooking() {
    setLoading(true)
    setError(null)
    setBooking(null)
    setActionMsg(null)
    setAddons(null)
    try {
      const res = await apiClient.get<Booking>('/ticket-portal/my-booking', {
        params: { email: email.trim().toLowerCase(), code: code.trim() },
      })
      setBooking(res.data)
      if (stripeReturn) void finishStripeReturn(res.data.email)
    } catch {
      setError(t('public.myBooking.notFound'))
    } finally {
      setLoading(false)
    }
  }

  // Offenen Betrag online bezahlen: Der Server legt die Bezahlseite bei Stripe an (den Betrag berechnet er selbst), die Seite
  // leitet dorthin weiter. Während der Weiterleitung bleibt der Knopf gesperrt.
  async function handleStripeCheckout() {
    if (!booking || stripeLoading) return
    setStripeLoading(true)
    setStripeMsg(null)
    try {
      const res = await apiClient.post<{ url: string }>('/ticket-portal/my-booking/stripe-checkout',
        { email: booking.email, code: code.trim() })
      if (new URL(res.data.url).protocol !== 'https:') throw new Error('unexpected checkout address')
      try {
        sessionStorage.setItem(STRIPE_RETURN_KEY, JSON.stringify({ email: booking.email, code: code.trim(), at: Date.now() }))
      } catch { /* Speicher gesperrt: Nach der Rückkehr werden E-Mail und Code noch einmal abgefragt */ }
      window.location.assign(res.data.url)
    } catch (e: unknown) {
      setStripeLoading(false)
      if (await handledInactive(e)) return
      const resp = (e as ApiError).response
      setStripeMsg({ kind: 'error', text: resp?.status === 429 ? t('public.myBooking.stripeTooMany') : errorText(e) ?? t('public.myBooking.stripeStartFailed') })
      // Nicht mehr möglich (inzwischen bezahlt oder abgeschaltet): Stand neu laden, der Knopf verschwindet
      if (resp?.status === 409) await refreshBooking()
    }
  }

  // Nach der Rückkehr: Der Server fragt die Zahlung bei Stripe ab und verbucht sie (falls der Webhook das nicht schon getan
  // hat). Bei einer endgültigen Antwort verschwinden die Angaben aus der Adresse; bei einer Störung bleiben sie, damit ein
  // Neuladen der Seite es noch einmal versucht.
  async function finishStripeReturn(bookingEmail: string) {
    const sessionId = params.get('session_id')
    const done = () => {
      forgetStripeReturn()
      setParams(prev => {
        const next = new URLSearchParams(prev)
        next.delete('stripe')
        next.delete('session_id')
        return next
      }, { replace: true })
    }
    if (stripeReturn === 'cancel' || !sessionId) {
      done()
      setStripeMsg({ kind: 'info', text: t('public.myBooking.stripeCancelled') })
      return
    }
    setStripeLoading(true)
    setStripeMsg({ kind: 'info', text: t('public.myBooking.stripeChecking') })
    try {
      const res = await apiClient.post<{ state: 'paid' | 'pending' | 'open' | 'failed' }>('/ticket-portal/my-booking/stripe-confirm',
        { email: bookingEmail, code: code.trim(), sessionId })
      done()
      if (res.data.state === 'paid') {
        setStripeMsg({ kind: 'ok', text: t('public.myBooking.stripePaid') })
        try {
          const fresh = await apiClient.get<Booking>('/ticket-portal/my-booking', { params: { email: bookingEmail, code: code.trim() } })
          setBooking(fresh.data)
        } catch { /* der alte Stand bleibt stehen */ }
      } else if (res.data.state === 'pending') {
        setStripeMsg({ kind: 'info', text: t('public.myBooking.stripePending') })
      } else if (res.data.state === 'open') {
        setStripeMsg({ kind: 'info', text: t('public.myBooking.stripeCancelled') })
      } else {
        setStripeMsg({ kind: 'error', text: t('public.myBooking.stripeFailed') })
      }
    } catch (e: unknown) {
      const status = (e as ApiError).response?.status
      if (status === 400 || status === 404) {
        done()
        setStripeMsg({ kind: 'error', text: t('public.myBooking.stripeUnknown') })
      } else {
        setStripeMsg({ kind: 'error', text: t('public.myBooking.stripeCheckFailed') })
      }
    } finally {
      setStripeLoading(false)
    }
  }

  async function handleResendCode() {
    if (!email.trim()) return
    setForgotLoading(true)
    setForgotMsg(null)
    try {
      await apiClient.post('/ticket-portal/my-booking/resend-code', { email: email.trim().toLowerCase() })
      setForgotMsg({ ok: true, text: t('public.myBooking.codeSent') })
    } catch (e: unknown) {
      const status = (e as ApiError).response?.status
      setForgotMsg({ ok: false, text: status === 429 ? t('public.myBooking.codeTooMany') : t('public.myBooking.codeSendFailed') })
    } finally {
      setForgotLoading(false)
    }
  }

  async function handleRequestPaymentData() {
    if (!booking) return
    setPayLoading(true)
    setPayMsg(null)
    try {
      const res = await apiClient.post<{ maskedEmail: string }>('/ticket-portal/my-booking/payment-request',
        { email: booking.email, code: code.trim() })
      setPayMsg({ ok: true, text: t('public.myBooking.paymentDataSent', { email: res.data.maskedEmail }) })
    } catch (e: unknown) {
      if (await handledInactive(e)) return
      const resp = (e as ApiError).response
      setPayMsg({ ok: false, text: resp?.data?.code === 'mail_failed' ? t('public.mailFailed') : errorText(e) ?? (resp?.status === 429 ? t('public.myBooking.paymentDataTooMany') : t('public.myBooking.dataFailed')) })
    } finally {
      setPayLoading(false)
    }
  }

  async function handleRequestData() {
    if (!booking) return
    setDataLoading(true)
    setDataMsg(null)
    try {
      const res = await apiClient.post<{ maskedEmail: string }>('/ticket-portal/my-booking/data-export',
        { email: booking.email, code: code.trim() })
      setDataMsg({ ok: true, text: t('public.myBooking.dataSent', { email: res.data.maskedEmail }) })
    } catch (e: unknown) {
      const resp = (e as ApiError).response
      setDataMsg({ ok: false, text: resp?.data?.code === 'mail_failed' ? t('public.mailFailed')
        : resp?.status === 429 ? t('public.myBooking.dataTooMany') : t('public.myBooking.dataFailed') })
    } finally {
      setDataLoading(false)
    }
  }

  async function loadAddons() {
    if (!booking) return
    try {
      const res = await apiClient.get<AvailableAddon[]>('/ticket-portal/my-booking/addons', {
        params: { email: booking.email, code: code.trim() },
      })
      setAddons(res.data)
    } catch {
      setAddons([])
    }
  }

  async function refreshBooking() {
    if (!booking) return
    try {
      const res = await apiClient.get<Booking>('/ticket-portal/my-booking', {
        params: { email: booking.email, code: code.trim() },
      })
      setBooking(res.data)
    } catch { /* ignore, stale data is fine */ }
  }

  // Buchung inzwischen storniert oder übertragen (409): Meldung oben zeigen und den aktuellen Stand laden. Neben dem Knopf
  // verschwände sie mit ihm.
  async function handledInactive(err: unknown) {
    const resp = (err as ApiError).response
    if (resp?.status !== 409 || resp.data?.code !== 'booking_inactive') return false
    setActionMsg(t('public.myBooking.bookingInactive'))
    await refreshBooking()
    return true
  }

  async function handleBookAddon(addonId: string) {
    if (!booking) return
    setAddonLoading(true)
    setAddonMsg(m => ({ ...m, [addonId]: '' }))
    try {
      const res = await apiClient.post<{ status: string; waitlistPosition?: number }>(
        '/ticket-portal/my-booking/addons',
        { email: booking.email, code: code.trim(), addonId }
      )
      const msg = res.data.status === 'Waitlisted'
        ? t('public.myBooking.bookAddonWaitlisted', { position: res.data.waitlistPosition })
        : t('public.myBooking.bookAddonSuccess')
      setAddonMsg(m => ({ ...m, [addonId]: msg }))
      await Promise.all([loadAddons(), refreshBooking()])
    } catch (err: unknown) {
      if (await handledInactive(err)) return
      setAddonMsg(m => ({ ...m, [addonId]: t('public.myBooking.bookAddonFailed') }))
    } finally {
      setAddonLoading(false)
    }
  }

  // Storno nach der Storno-Staffel des Tickets: kostenfrei, mit der Gebühr der Stufe oder (ab "nur Übertragung") ohne
  // Erstattung. Fällt etwas an, vorher nachfragen; die angezeigte Stufe geht mit, damit sich nichts unbemerkt ändert.
  async function handleCancelAddon(addon: AvailableAddon) {
    if (!booking) return
    const addonId = addon.id
    const fee = addon.cancelFee ?? 0
    if (fee > 0) {
      const noRefund = addon.cancelPhase !== 'Fee'
      const text = noRefund
        ? t('public.myBooking.cancelAddonConfirmNoRefund', { name: tc(addon.name), amount: money(fee, i18n.language) })
        : t('public.myBooking.cancelAddonConfirmFee', { name: tc(addon.name), amount: money(fee, i18n.language) })
      if (!(await confirm({ message: text, danger: true }))) return
    }
    setAddonLoading(true)
    try {
      const res = await apiClient.delete<{ phase?: string; fee?: number }>(`/ticket-portal/my-booking/addons/${addonId}`, {
        params: { email: booking.email, code: code.trim(), expectedPhase: addon.cancelPhase ?? undefined },
      })
      const charged = res.data?.fee ?? 0
      setAddonMsg(m => ({
        ...m,
        [addonId]: charged <= 0 ? t('public.myBooking.cancelAddonSuccess')
          : res.data?.phase === 'Fee' ? t('public.myBooking.cancelAddonSuccessFee', { amount: money(charged, i18n.language) })
          : t('public.myBooking.cancelAddonSuccessNoRefund', { amount: money(charged, i18n.language) }),
      }))
      await Promise.all([loadAddons(), refreshBooking()])
    } catch (err: unknown) {
      if (await handledInactive(err)) return
      const resp = (err as ApiError).response
      setAddonMsg(m => ({
        ...m,
        [addonId]: resp?.status === 409 && resp.data?.code === 'phase_changed' ? t('public.myBooking.cancelAddonPhaseChanged')
          : resp?.status === 409 && resp.data?.code === 'addon_not_cancellable' ? errorText(err) ?? t('public.registration.addonCancelNever')
          : t('public.myBooking.cancelAddonFailed'),
      }))
      await loadAddons()
    } finally {
      setAddonLoading(false)
    }
  }

  // Rechnung bzw. Quittung: Daten vom Server, das PDF entsteht im Browser
  async function handleDocument(kind: 'invoice' | 'receipt') {
    setDocLoading(kind)
    setDocError(null)
    try {
      const res = await apiClient.post<InvoiceData>(`/ticket-portal/my-booking/${kind}`, { email: booking?.email ?? email.trim().toLowerCase(), code: code.trim() })
      // PDF-Baukasten erst bei Bedarf laden: er ist groß und auf dieser öffentlichen Seite selten gebraucht
      const { downloadInvoicePdf } = await import('../admin/pdf/invoicePdf')
      await downloadInvoicePdf(res.data)
    } catch (err: unknown) {
      setDocError(errorText(err) ?? t('public.myBooking.documentFailed'))
    } finally {
      setDocLoading(null)
    }
  }

  // Storno nach der Staffel: Bestätigung nennt Gebühr und Rückzahlung; expectedPhase verhindert eine Gebühr, wenn die
  // Stufe seit dem Laden gewechselt hat (dann neu laden)
  async function handleCancel() {
    if (!booking) return
    const c = booking.cancellation
    const phase = c?.phase
    const fee = c?.fee
    const confirmText = phase === 'Free' ? t('public.myBooking.cancelConfirmFree')
      : phase === 'Fee' && fee && fee.amount > 0
        ? t('public.myBooking.cancelConfirmFee', { fee: money(fee.amount, i18n.language), refund: money(fee.refund, i18n.language) })
          + (fee.outstanding > 0 ? '\n' + t('public.myBooking.cancelConfirmOutstanding', { amount: money(fee.outstanding, i18n.language) }) : '')
        : t('public.myBooking.cancelConfirm')
    if (!(await confirm({ message: confirmText, danger: true }))) return
    setActionLoading(true)
    try {
      const res = await apiClient.patch<{ cancelledFree?: boolean; cancellationFee?: number | null }>('/ticket-portal/booking/status',
        { email: booking.email, code: code.trim(), status: 'Cancelled', expectedPhase: phase })
      setActionMsg(res.data?.cancelledFree ? t('public.myBooking.cancelledFree')
        : res.data?.cancellationFee ? t('public.myBooking.cancelledWithFee', { fee: money(res.data.cancellationFee, i18n.language) })
        : t('public.myBooking.cancelled'))
      await refreshBooking()
    } catch (err: unknown) {
      if (await handledInactive(err)) return
      const resp = (err as ApiError).response
      setActionMsg(resp?.status === 409
        ? resp.data?.code === 'phase_changed' ? t('public.myBooking.phaseChanged') : errorText(err) ?? t('public.myBooking.selfCancelClosed')
        : t('public.myBooking.cancelFailed'))
      await refreshBooking()
    } finally {
      setActionLoading(false)
    }
  }

  // Angefragte Übertragung zurücknehmen: der Link an die Ersatzperson wird ungültig
  async function handleWithdrawTransfer() {
    if (!booking || !(await confirm({ message: t('public.myBooking.transferWithdrawConfirm'), danger: true }))) return
    setActionLoading(true)
    try {
      await apiClient.post('/ticket-portal/my-booking/transfer-request/withdraw', { email: booking.email, code: code.trim() })
      setActionMsg(t('public.myBooking.transferWithdrawn'))
      await refreshBooking()
    } catch (err: unknown) {
      if (await handledInactive(err)) return
      setActionMsg(t('public.myBooking.transferFailed'))
    } finally {
      setActionLoading(false)
    }
  }

  // Ticket an eine Ersatzperson übertragen (Stufe "nur Übertragung" der Staffel): Sie bekommt einen Link zum Anmeldeformular
  async function handleTransfer(resend?: { name: string; email: string }) {
    if (!booking) return
    const name = resend?.name ?? transferName.trim()
    const mail = resend?.email ?? transferEmail.trim()
    if (!name || !mail) { setTransferError(t('public.myBooking.transferMissing')); return }
    if (!resend && !(await confirm({ message: t('public.myBooking.transferConfirm', { name }), danger: true }))) return
    setActionLoading(true)
    setTransferError(null)
    try {
      await apiClient.patch('/ticket-portal/booking/status', {
        email: booking.email, code: code.trim(), status: 'Transferred',
        transferName: name, transferEmail: mail, expectedPhase: booking.cancellation?.phase,
      })
      setTransferOpen(false)
      setActionMsg(t(resend ? 'public.myBooking.transferResent' : 'public.myBooking.transferDone', { name }))
      await refreshBooking()
    } catch (err: unknown) {
      if (await handledInactive(err)) return
      const resp = (err as ApiError).response
      // Manche Antworten kommen als reiner Text statt { error }
      const plain: unknown = resp?.data
      setTransferError(typeof plain === 'string' ? plain
        : resp?.data?.code === 'phase_changed' ? t('public.myBooking.phaseChanged')
        : resp?.data?.code === 'mail_failed' ? t('public.mailFailed') : errorText(err) ?? t('public.myBooking.transferFailed'))
      if (resp?.status === 409) await refreshBooking()
    } finally {
      setActionLoading(false)
    }
  }

  async function handleCharTypeChange() {
    if (!booking || !newCharType.trim()) return
    setCharTypeLoading(true)
    setCharTypeMsg(null)
    try {
      const res = await apiClient.patch<{ requiresApplication: boolean }>(
        '/ticket-portal/booking/character-type',
        { email: booking.email, code: code.trim(), characterType: newCharType.trim() }
      )
      setBooking(prev => prev ? { ...prev, characterType: newCharType.trim(), application: undefined } : prev)
      if (res.data.requiresApplication) {
        setCharTypeMsg(t('public.myBooking.characterTypeSavedWithApplication'))
      } else {
        setCharTypeMsg(t('public.myBooking.characterTypeSaved'))
      }
    } catch (err: unknown) {
      if (await handledInactive(err)) return
      setCharTypeMsg(t('public.myBooking.characterTypeSaveFailed'))
    } finally {
      setCharTypeLoading(false)
    }
  }

  const activeBooking = isPreview ? preview : booking
  const st = activeBooking ? (STATUS_LABEL[activeBooking.status] ?? { label: activeBooking.status, color: '#aaa' }) : null
  const canAct = activeBooking && !['Cancelled', 'Transferred'].includes(activeBooking.status) && !isPreview
  const appState = activeBooking?.application ? applicationState(activeBooking.application) : null
  const appRejected = appState === 'Rejected'

  return (
    <div className="max-w-[620px] mx-auto mt-16 px-6 pb-16">
      <Link to="/" className="text-muted text-sm">← {t('public.myBooking.backToHome')}</Link>
      <h1 className="font-heading mt-3 mb-1 text-[length:clamp(1.6rem,4vw,2.2rem)]!">
        {t('public.myBooking.title')}
      </h1>
      <p className="text-muted mb-10">
        {t('public.myBooking.subtitle')}
      </p>

      {isPreview && (
        <div className="px-4 py-2 bg-[#1a1400] border border-[#554400] rounded mb-6 text-[0.85rem] text-[#cc9]">
          {t('public.myBooking.previewMode')}
        </div>
      )}

      {/* Login form */}
      {!activeBooking && (
        <div className="flex flex-col gap-4 mb-6">
          {stripeReturn && !loading && (
            <p className={`m-0 px-4 py-3 border rounded text-sm ${STRIPE_MESSAGE_CLS.info}`} data-testid="stripe-return-login">
              {t(stripeReturn === 'success' ? 'public.myBooking.stripeReturnLogin' : 'public.myBooking.stripeReturnLoginCancelled')}
            </p>
          )}
          <div>
            <label className="text-[0.85rem] text-muted block mb-[0.35rem]">
              {t('public.myBooking.email')}
            </label>
            <input
              type="email" value={email} onChange={e => setEmail(e.target.value)}
              placeholder={t('public.myBooking.emailPlaceholder')}
              className={inputCls}
            />
          </div>
          <div>
            <label className="text-[0.85rem] text-muted block mb-[0.35rem]">
              {t('public.myBooking.code')}
            </label>
            <input
              value={code} onChange={e => setCode(e.target.value.toUpperCase())}
              placeholder={t('public.myBooking.codePlaceholder')}
              className={`${inputCls} font-mono tracking-wide`}
              onKeyDown={e => e.key === 'Enter' && loadBooking()}
            />
          </div>
          <button
            onClick={loadBooking} disabled={loading || !email || !code}
            className={`py-3 bg-red text-white border-0 rounded text-base font-bold ${loading ? 'cursor-default opacity-70' : 'cursor-pointer'}`}>
            {loading ? t('public.myBooking.searching') : t('public.myBooking.search')}
          </button>
          {error && <p className="text-[#f66] text-sm">{error}</p>}

          {!forgotOpen ? (
            <button type="button" onClick={() => { setForgotOpen(true); setForgotMsg(null) }}
              className="self-start bg-transparent border-0 p-0 text-muted text-[0.85rem] underline cursor-pointer">
              {t('public.myBooking.forgotCode')}
            </button>
          ) : (
            <div className="p-4 rounded-lg border border-border bg-surface flex flex-col gap-3">
              <p className="text-sm text-muted m-0">{t('public.myBooking.forgotCodeHint')}</p>
              <div className="flex gap-3 items-center flex-wrap">
                <button type="button" onClick={handleResendCode} disabled={forgotLoading || !email.trim()}
                  className="px-4 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-60">
                  {forgotLoading ? t('public.myBooking.codeSending') : t('public.myBooking.sendCode')}
                </button>
                <button type="button" onClick={() => setForgotOpen(false)}
                  className="bg-transparent border-0 p-0 text-muted text-[0.85rem] cursor-pointer">
                  {t('public.myBooking.forgotCodeClose')}
                </button>
              </div>
              {!email.trim() && <p className="text-[0.8rem] text-muted m-0">{t('public.myBooking.forgotCodeNeedEmail')}</p>}
              {forgotMsg && (
                <p className={`text-sm m-0 ${forgotMsg.ok ? 'text-[#1a7a1a]' : 'text-[#f66]'}`}>{forgotMsg.text}</p>
              )}
            </div>
          )}
        </div>
      )}

      {/* Booking details */}
      {activeBooking && (
        <div>
          {stripeMsg && (
            <p className={`mt-0 mb-4 px-4 py-3 border rounded ${STRIPE_MESSAGE_CLS[stripeMsg.kind]}`} role="status" data-testid="stripe-message">
              {stripeMsg.text}
            </p>
          )}
          <div className="bg-surface rounded-[10px] p-6 border border-border">
            <div className="flex justify-between items-start mb-5">
              <div>
                <h2 className="font-heading text-[1.2rem] mb-1">
                  {localize(i18n.language, activeBooking.event.title, activeBooking.event.titleEn)}
                </h2>
                <p className="text-muted text-[0.85rem]">
                  {eventDate(activeBooking.event.startDate).toLocaleDateString(uiLocale())}
                  {' – '}
                  {eventDate(activeBooking.event.endDate).toLocaleDateString(uiLocale())}
                </p>
              </div>
              <span className="px-3 py-[0.3rem] rounded-[20px] text-[0.85rem] font-semibold whitespace-nowrap"
                style={{
                  background: `${st!.color}22`,
                  color: st!.color,
                  border: `1px solid ${st!.color}44`,
                }}>
                {st!.label}
              </span>
            </div>

            <table className="w-full border-collapse text-sm">
              {[
                activeBooking.ticketNumber != null ? [t('public.myBooking.ticketNumber'), `#${activeBooking.ticketNumber}`] : null,
                [t('public.myBooking.name'), `${activeBooking.firstName} ${activeBooking.lastName}`],
                [t('public.myBooking.email2'), activeBooking.email],
                [t('public.myBooking.category'), tc(activeBooking.category?.name) ?? '—'],
                activeBooking.characterName ? [t('public.myBooking.character'), activeBooking.characterName] : null,
                activeBooking.characterType ? [t('public.registration.fields.characterType'), tc(activeBooking.characterType)] : null,
                activeBooking.characterGroup ? [t('public.myBooking.group'), activeBooking.characterGroup] : null,
                [t('public.myBooking.receivedAt'), new Date(activeBooking.createdAt).toLocaleString(uiLocale())],
                activeBooking.transferNote ? [t('public.myBooking.transferredTo'), activeBooking.transferNote] : null,
              ].filter((r): r is string[] => r !== null).map(([label, value]) => (
                <tr key={label as string}>
                  <td className="py-[0.4rem] text-muted w-[130px] align-top">{label}</td>
                  <td className="py-[0.4rem] font-medium wrap-anywhere">{value}</td>
                </tr>
              ))}
            </table>

            {activeBooking.characterEdit && canAct && (
              <div className="mt-3">
                <Link to={`/charakter-anpassen?email=${encodeURIComponent(activeBooking.email)}&code=${encodeURIComponent(code.trim())}`}
                  data-testid="edit-character"
                  className="inline-block px-4 py-2 bg-red rounded text-white text-sm font-semibold no-underline">
                  {t('public.editCharacter.title')}
                </Link>
                {activeBooking.characterEdit.lastDay && (
                  <p className="text-[0.8rem] text-muted mt-1 mb-0">
                    {t('public.editCharacter.until', { date: new Date(`${activeBooking.characterEdit.lastDay}T12:00:00`).toLocaleDateString(uiLocale()) })}
                  </p>
                )}
              </div>
            )}

            {activeBooking.ticketCode && (
              <TicketCodeCard code={activeBooking.ticketCode} ticketNumber={activeBooking.ticketNumber}
                eventTitle={localize(i18n.language, activeBooking.event.title, activeBooking.event.titleEn) ?? activeBooking.event.title}
                eventDate={`${eventDate(activeBooking.event.startDate).toLocaleDateString(uiLocale())} – ${eventDate(activeBooking.event.endDate).toLocaleDateString(uiLocale())}`}
                name={`${activeBooking.firstName} ${activeBooking.lastName}`}
                category={tc(activeBooking.category?.name)} characterName={activeBooking.characterName} />
            )}

            {canAct && <MyPlaceSection email={activeBooking.email} code={code.trim()} />}

            {(() => {
              const items = activeBooking.priceItems && activeBooking.priceItems.length > 0
                ? activeBooking.priceItems
                : activeBooking.category?.price != null
                  ? [{ name: tc(activeBooking.category.name), price: activeBooking.category.price }]
                  : []
              if (items.length === 0) return null
              const total = items.reduce((s, i) => s + i.price, 0)
              const paid = activeBooking.paidAmount ?? 0
              const remaining = Math.max(0, total - paid)
              return (
                <table className="w-full border-collapse text-sm mt-4 pt-4 border-t border-border">
                  <tbody>
                    {items.map(item => (
                      <tr key={item.name}>
                        <td className="py-[0.3rem] text-muted">{item.name}</td>
                        <td className="py-[0.3rem] text-right">{euro(item.price)}</td>
                      </tr>
                    ))}
                    <tr>
                      <td className="py-[0.4rem] font-semibold border-t border-border">{t('public.myBooking.totalPrice')}</td>
                      <td className="py-[0.4rem] font-semibold text-right border-t border-border">{euro(total)}</td>
                    </tr>
                    {activeBooking.event.vatPercent != null && activeBooking.event.vatPercent > 0 && (
                      <tr>
                        <td colSpan={2} className="pb-[0.3rem] text-muted text-right text-[length:0.8em]">
                          {t('public.event.vatIncluded', { percent: activeBooking.event.vatPercent })}
                        </td>
                      </tr>
                    )}
                    {paid > 0 && (
                      <tr>
                        <td className="py-[0.3rem] text-muted">{t('public.myBooking.alreadyPaid')}</td>
                        <td className="py-[0.3rem] text-muted text-right">−{euro(paid)}</td>
                      </tr>
                    )}
                    <tr>
                      <td className="py-[0.4rem] font-bold">{t('public.myBooking.remainingAmount')}</td>
                      <td className="py-[0.4rem] font-bold text-right"
                        style={{ color: remaining > 0 ? '#c00000' : '#1a7a1a' }}>
                        {euro(remaining)}
                      </td>
                    </tr>
                  </tbody>
                </table>
              )
            })()}

            {/* Preisstufen: gesicherter Preis oder bis wann der heutige Preis gilt */}
            {activeBooking.priceStage && canAct && (() => {
              const s = activeBooking.priceStage
              const day = (iso?: string | null) => {
                if (!iso) return ''
                const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
                return new Date(y, m - 1, d).toLocaleDateString(uiLocale())
              }
              if (s.locked) return (
                <p className="mt-3 mb-0 text-[0.88rem] rounded px-3 py-2 border" data-price-stage-locked
                  style={{ borderColor: ADDON_COLORS.bookedBorder, background: ADDON_COLORS.bookedBg, color: ADDON_COLORS.ok }}>
                  ✓ {t('public.myBooking.priceStageLocked', { label: tc(s.lockedLabel) ?? '' })}
                </p>
              )
              if (!s.endsOn || (activeBooking.status !== 'Confirmed' && activeBooking.status !== 'PartialPayment' && activeBooking.status !== 'Pending')) return null
              return (
                <div className="mt-3 text-[0.88rem] rounded px-3 py-2 border border-border bg-surface2" data-price-stage-open>
                  <p className="m-0">
                    {t('public.myBooking.priceStageUntil', { date: day(s.endsOn), price: amount(s.price ?? 0), label: s.customLabel ? ` (${tc(s.customLabel)})` : '' })}
                    {s.nextPrice != null && s.nextPrice > (s.price ?? 0) && <> {t('public.myBooking.priceStageThen', { price: amount(s.nextPrice) })}</>}
                  </p>
                  <p className="m-0 mt-1 text-muted text-[0.8rem]">{t('public.myBooking.priceStageRule')}</p>
                </div>
              )
            })()}

            {activeBooking.payPal && canAct && (
              <div className="mt-4 pt-4 border-t border-border">
                <a href={activeBooking.payPal.url} target="_blank" rel="noopener noreferrer"
                  className="inline-block px-5 py-[0.6rem] rounded text-white text-sm font-bold no-underline bg-[#0070ba]"
>
                  {t('public.myBooking.payPalButton', { amount: amount(activeBooking.payPal.amount) })}
                </a>
                <p className="text-[0.82rem] text-muted mt-2 mb-0">
                  {t('public.myBooking.payPalReference')} <code className="font-mono">{activeBooking.payPal.reference}</code>
                </p>
                <p className="text-[0.78rem] text-muted mt-1 mb-0">{t('public.myBooking.payPalManual')}</p>
              </div>
            )}

            {activeBooking.stripe && canAct && (
              <div className="mt-4 pt-4 border-t border-border">
                <button type="button" onClick={handleStripeCheckout} disabled={stripeLoading} data-testid="stripe-pay"
                  className="px-5 py-[0.6rem] bg-red text-white border-0 rounded text-sm font-bold cursor-pointer disabled:opacity-60 disabled:cursor-default">
                  {stripeLoading ? t('public.myBooking.stripeRedirecting') : t('public.myBooking.stripeButton', { amount: amount(activeBooking.stripe.amount) })}
                </button>
                <p className="text-[0.78rem] text-muted mt-2 mb-0">{t('public.myBooking.stripeHint')}</p>
              </div>
            )}

            {activeBooking.cancellation && (
              <CancellationInfo info={activeBooking.cancellation} active={!!canAct} />
            )}
            {!isPreview && (activeBooking.documents?.invoice || activeBooking.documents?.receipt) && (
              <div className="flex flex-wrap items-center gap-2 mt-4 pt-4 border-t border-border">
                {activeBooking.documents.invoice && (
                  <button onClick={() => handleDocument('invoice')} disabled={docLoading !== null}
                    className="px-3 py-[0.4rem] bg-transparent border border-border rounded text-content text-[0.82rem] font-semibold cursor-pointer disabled:opacity-60">
                    {docLoading === 'invoice' ? t('public.myBooking.documentGenerating') : t('public.myBooking.invoicePdf')}
                  </button>
                )}
                {activeBooking.documents.receipt && (
                  <button onClick={() => handleDocument('receipt')} disabled={docLoading !== null}
                    className="px-3 py-[0.4rem] bg-transparent border border-border rounded text-content text-[0.82rem] font-semibold cursor-pointer disabled:opacity-60">
                    {docLoading === 'receipt' ? t('public.myBooking.documentGenerating') : t('public.myBooking.receiptPdf')}
                  </button>
                )}
                {docError && <span className="text-[#f66] text-sm">{docError}</span>}
              </div>
            )}
          </div>

          {actionMsg && (
            <p className="mt-4 px-4 py-3 bg-[#f0faf0] border border-[#7abf7a] rounded text-[#1a6b1a]">
              {actionMsg}
            </p>
          )}

          {/* Bewerbungen: Gesamtstand oben, bei mehreren jede mit Status; ansehen und bearbeiten auf der Bewerbungsseite */}
          {activeBooking?.application && (
            <div className="mt-4 p-4 rounded-lg border"
              style={{
                background: appState === 'Admitted' ? '#f0fff0' : appState === 'AdmissionOpen' ? '#eef4ff'
                  : activeBooking.application.status === 'Rejected' ? '#fff0f0' : '#fffbe6',
                borderColor: appState === 'Admitted' ? '#c0e0c0' : appState === 'AdmissionOpen' ? '#b8cdf0'
                  : activeBooking.application.status === 'Rejected' ? '#e0c0c0' : '#e0d080',
                // Heller Kasten: feste dunkle Schrift, sonst erbt er im dunklen Design die helle Seitenschrift
                color: appState === 'Admitted' ? '#225522' : appState === 'AdmissionOpen' ? '#224488'
                  : activeBooking.application.status === 'Rejected' ? '#882222' : '#665500',
              }}>
              <p className="font-semibold text-sm mb-1">
                {appState === 'Admitted' && `✓ ${t('public.myBooking.applicationAdmitted')}`}
                {appState === 'AdmissionOpen' && `✓ ${t('public.myBooking.applicationAdmissionOpen')}`}
                {activeBooking.application.status === 'Rejected' && `✗ ${t('public.myBooking.applicationRejected')}`}
                {activeBooking.application.status === 'Pending' && `⏳ ${t('public.myBooking.applicationPending')}`}
              </p>
              {appState === 'AdmissionOpen' && (
                <p className="text-sm opacity-80 mb-1">{t('public.application.admissionOpenHint')}</p>
              )}
              {activeBooking.application.reviewNote && (
                <p className="text-sm opacity-80">{activeBooking.application.reviewNote}</p>
              )}
              {(activeBooking.applications?.length ?? 0) > 1 && (
                <ul className="mt-2 flex flex-col gap-1 text-sm list-none p-0">
                  {activeBooking.applications!.map((a, i) => (
                    <li key={a.id} className="flex flex-wrap justify-between gap-x-3">
                      <span className="wrap-anywhere">
                        {t('public.application.numbered', { number: i + 1 })}{a.title ? ` · ${a.title}` : ''}
                        <span className="opacity-75">
                          {' · '}{new Date(a.createdAt).toLocaleDateString(uiLocale())}{a.characterType ? ` · ${tc(a.characterType)}` : ''}
                        </span>
                      </span>
                      <span className="font-semibold">{t(`public.application.status.${applicationState(a)}`, { defaultValue: a.status })}</span>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          )}
          {canAct && (activeBooking?.requiresApplication || activeBooking?.application) && (
            <Link to={`/bewerbung?email=${encodeURIComponent(email)}&code=${encodeURIComponent(code)}`}
              className="block w-full text-center mt-3 px-5 py-3 bg-[#f2c230] rounded text-[#1a1400] text-sm font-semibold">
              {activeBooking?.application ? t('public.myBooking.applicationsManage') : t('public.myBooking.applicationSubmit')}
            </Link>
          )}

          {/* Charaktertyp-Wahl nach Ablehnung; mit freigeschalteten Charakterdaten geht das dort */}
          {appRejected && canAct && !activeBooking?.characterEdit && (
            <div className="mt-4 p-4 rounded-lg border border-[#e0c080] bg-[#fffbe6] text-[#5a4000]">
              <p className="font-semibold text-sm mb-1">{t('public.myBooking.changeCharacterType')}</p>
              <p className="text-sm opacity-80 mb-3">
                {t('public.myBooking.changeCharacterTypeHint')}
              </p>
              {activeBooking?.characterTypes && activeBooking.characterTypes.length > 0 ? (
                <select value={newCharType} onChange={e => setNewCharType(e.target.value)}
                  className={`${inputCls} mb-3`}>
                  <option value="">{t('public.myBooking.chooseTypePlaceholder')}</option>
                  {activeBooking.characterTypes.map(ct => <option key={ct} value={ct}>{tc(ct)}</option>)}
                </select>
              ) : (
                <input value={newCharType} onChange={e => setNewCharType(e.target.value)}
                  placeholder={t('public.myBooking.newCharacterTypePlaceholder')} className={`${inputCls} mb-3`} />
              )}
              <button onClick={handleCharTypeChange} disabled={charTypeLoading || !newCharType.trim()}
                className="px-4 py-2 bg-[#a06000] border-0 rounded text-white text-sm font-semibold cursor-pointer disabled:opacity-60">
                {charTypeLoading ? t('public.account.saving') : t('public.account.save')}
              </button>
              {charTypeMsg && <p className="text-sm mt-2 text-[#555]">{charTypeMsg}</p>}
            </div>
          )}

          {/* Zusatzbuchungen */}
          {canAct && addons !== null && addons.length > 0 && (
            <div className="mt-5 rounded-lg border border-border p-5 bg-surface">
              <h3 className="font-heading text-[1rem] mb-3">{t('public.myBooking.additionalBookingsTitle')}</h3>
              <div className="flex flex-col gap-3">
                {addons.map(addon => {
                  const isSoldOut = addon.totalCapacity != null && (addon.available ?? Infinity) <= 0
                  const msg = addonMsg[addon.id]
                  return (
                    <div key={addon.id}
                      className="flex items-start gap-3 p-3 rounded border"
                      style={addon.isBooked
                        ? { borderColor: ADDON_COLORS.bookedBorder, background: ADDON_COLORS.bookedBg }
                        : { borderColor: 'var(--color-border)', background: 'var(--color-surface2)' }}>
                      <div className="flex-1 min-w-0">
                        <div className="flex items-baseline gap-2 flex-wrap">
                          <span className="font-semibold text-[0.95rem]">{tc(addon.name)}</span>
                          {addon.price != null && (
                            <span className="text-muted text-[0.82rem]">{euro(addon.price)}</span>
                          )}
                          {addon.totalCapacity != null && (
                            <span className="text-[0.75rem] text-muted">
                              {isSoldOut
                                ? <span style={{ color: ADDON_COLORS.danger }}>{t('public.registration.soldOut')}</span>
                                : <span>{t('public.registration.remaining', { count: addon.available })}</span>}
                            </span>
                          )}
                        </div>
                        {addon.description && (
                          <p className="text-muted text-[0.82rem] mt-0.5">{tc(addon.description)}</p>
                        )}
                        <p className="text-muted text-[0.75rem] mt-0.5 whitespace-pre-line" data-addon-cancel-info>
                          {addonCancellationText(t, addon.cancelMode, addon.cancelTerms)}
                        </p>
                        {msg && <p className="text-[0.8rem] mt-1" style={{ color: ADDON_COLORS.ok }}>{msg}</p>}
                      </div>
                      <div className="shrink-0 text-right">
                        {addon.isBooked ? (
                          <div className="flex flex-col items-end gap-1">
                            {addon.myStatus === 'Waitlisted' ? (
                              <span className="text-[0.8rem]" style={{ color: ADDON_COLORS.warn }}>
                                {t('public.myBooking.waitlistPosition', { position: addon.myWaitlistPosition })}
                              </span>
                            ) : (
                              <span className="text-[0.8rem] font-semibold" style={{ color: ADDON_COLORS.ok }}>✓ {t('public.myBooking.booked')}</span>
                            )}
                            {/* Nicht selbst stornierbar: "nicht stornierbar" steht schon links im Hinweis, bei besonderen
                                Konditionen hier der Weg über die Orga */}
                            {addon.canCancel === false ? (
                              addon.cancelMode === 'Special' && (
                                <span className="text-[0.75rem] text-muted" data-addon-no-cancel>{t('public.myBooking.cancelAddonOnlyOrga')}</span>
                              )
                            ) : (
                              <button
                                onClick={() => handleCancelAddon(addon)}
                                data-addon-cancel
                                disabled={addonLoading}
                                className="text-[0.75rem] text-muted bg-transparent border-0 cursor-pointer p-0 underline">
                                {t('public.myBooking.cancelBooking')}
                              </button>
                            )}
                          </div>
                        ) : (
                          <button
                            onClick={() => handleBookAddon(addon.id)}
                            disabled={addonLoading}
                            className="px-3 py-[0.4rem] rounded border text-[0.82rem] font-semibold cursor-pointer"
                            style={isSoldOut
                              ? { background: 'var(--color-surface)', borderColor: 'var(--color-border)', color: ADDON_COLORS.warn }
                              : { background: ADDON_COLORS.bookedBg, borderColor: ADDON_COLORS.bookedBorder, color: ADDON_COLORS.ok }}>
                            {isSoldOut ? t('public.event.waitlist') : t('public.myBooking.book')}
                          </button>
                        )}
                      </div>
                    </div>
                  )
                })}
              </div>
            </div>
          )}

          {/* Customer actions: Storno bzw. Übertragung nach der Storno-Staffel */}
          {canAct && (
            <div className="mt-6 flex flex-col gap-3" data-booking-actions>
              <div className="flex gap-3 flex-wrap items-center">
                {activeBooking.cancellation?.canSelfCancel === false ? (
                  <p className="text-sm text-muted m-0">
                    {activeBooking.cancellation.canTransfer ? t('public.myBooking.selfCancelClosedTransfer') : t('public.myBooking.selfCancelClosed')}
                  </p>
                ) : (
                  <button onClick={handleCancel} disabled={actionLoading}
                    className="w-full px-5 py-3 bg-[#2a0000] border border-[#5a1010] rounded text-[#f88] text-sm font-semibold cursor-pointer">
                    {actionLoading ? t('public.myBooking.cancelling')
                      : activeBooking.cancellation?.phase === 'Free' ? t('public.myBooking.cancelFreeAction')
                      : activeBooking.cancellation?.phase === 'Fee' && (activeBooking.cancellation.fee?.amount ?? 0) > 0
                        ? t('public.myBooking.cancelFeeAction', { fee: money(activeBooking.cancellation.fee!.amount, i18n.language) })
                      : t('public.myBooking.cancelBookingAction')}
                  </button>
                )}
                {activeBooking.cancellation?.canTransfer && !transferOpen && !activeBooking.transferRequest && !activeBooking.transferPendingApproval && (
                  <button onClick={() => { setTransferOpen(true); setTransferError(null) }} disabled={actionLoading}
                    className="px-5 py-[0.6rem] bg-transparent border border-border rounded text-content text-sm font-semibold cursor-pointer">
                    {t('public.myBooking.transferAction')}
                  </button>
                )}
              </div>
              {activeBooking.transferPendingApproval && (
                <p className="text-sm m-0 p-3 rounded border border-border bg-surface max-w-[520px]" data-transfer-pending>
                  {t('public.myBooking.transferPendingApproval', { name: activeBooking.transferPendingApproval.name })}
                </p>
              )}
              {activeBooking.transferRequest && !activeBooking.transferPendingApproval && (
                <div className="p-4 rounded border border-border bg-surface flex flex-col gap-2 max-w-[520px]" data-transfer-request>
                  <p className="text-sm m-0">
                    {t('public.myBooking.transferRequested', {
                      name: activeBooking.transferRequest.name, email: activeBooking.transferRequest.email,
                      date: new Date(activeBooking.transferRequest.requestedAt).toLocaleDateString(uiLocale()),
                    })}
                  </p>
                  {transferError && <p className="text-sm text-[#f66] m-0">{transferError}</p>}
                  <div className="flex gap-2 flex-wrap">
                    <button onClick={() => handleTransfer({ name: activeBooking.transferRequest!.name, email: activeBooking.transferRequest!.email })}
                      disabled={actionLoading} className="px-4 py-2 bg-transparent border border-border rounded text-content text-sm cursor-pointer">
                      {t('public.myBooking.transferResend')}
                    </button>
                    <button onClick={handleWithdrawTransfer} disabled={actionLoading}
                      className="px-4 py-2 bg-transparent border border-border rounded text-content text-sm cursor-pointer">
                      {t('public.myBooking.transferWithdraw')}
                    </button>
                  </div>
                </div>
              )}
              {transferOpen && (
                <div className="p-4 rounded border border-border bg-surface flex flex-col gap-2 max-w-[460px]" data-transfer-form>
                  <p className="text-sm text-muted m-0">{t('public.myBooking.transferHint')}</p>
                  <input value={transferName} onChange={e => setTransferName(e.target.value)} maxLength={200}
                    placeholder={t('public.myBooking.transferName')} aria-label={t('public.myBooking.transferName')}
                    className="px-3 py-2 border border-border rounded bg-bg text-content text-sm" />
                  <input type="email" value={transferEmail} onChange={e => setTransferEmail(e.target.value)} maxLength={254}
                    placeholder={t('public.myBooking.transferEmail')} aria-label={t('public.myBooking.transferEmail')}
                    className="px-3 py-2 border border-border rounded bg-bg text-content text-sm" />
                  {transferError && <p className="text-sm text-[#f66] m-0">{transferError}</p>}
                  <div className="flex gap-2 flex-wrap">
                    <button onClick={() => handleTransfer()} disabled={actionLoading}
                      className="px-4 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer">
                      {t('public.myBooking.transferSubmit')}
                    </button>
                    <button onClick={() => setTransferOpen(false)} disabled={actionLoading}
                      className="px-4 py-2 bg-transparent border border-border rounded text-content text-sm cursor-pointer">
                      {t('public.myBooking.transferCancel')}
                    </button>
                  </div>
                </div>
              )}
            </div>
          )}

          {/* Aktuelle Zahlungsaufforderung im Browser und Zahlungsdaten per Mail — nur solange eine Zahlung offen ist */}
          {!isPreview && activeBooking.canRequestPaymentData && (
            <div className="mt-6 pt-4 border-t border-border" data-request-payment>
              <CurrentPaymentRequest key={activeBooking.id} email={activeBooking.email} code={code.trim()}
                onReloaded={() => void refreshBooking()} onInactive={handledInactive} />
              <p className="text-sm text-muted mt-5 mb-2">{t('public.myBooking.requestPaymentDataHint')}</p>
              <button onClick={handleRequestPaymentData} disabled={payLoading || payMsg?.ok === true}
                className="px-4 py-2 bg-transparent border border-border rounded text-content text-sm cursor-pointer disabled:opacity-60">
                {payLoading ? t('public.myBooking.requestingData') : t('public.myBooking.requestPaymentData')}
              </button>
              {payMsg && (
                <p className={`text-sm mt-2 ${payMsg.ok ? 'text-[#1a7a1a]' : 'text-[#f66]'}`}>{payMsg.text}</p>
              )}
            </div>
          )}

          {/* DSGVO-Auskunft — auch für stornierte Buchungen */}
          {!isPreview && (
            <div className="mt-6 pt-4 border-t border-border">
              <p className="text-sm text-muted mb-2">{t('public.myBooking.requestDataHint')}</p>
              <button onClick={handleRequestData} disabled={dataLoading || dataMsg?.ok === true}
                className="px-4 py-2 bg-transparent border border-border rounded text-content text-sm cursor-pointer disabled:opacity-60">
                {dataLoading ? t('public.myBooking.requestingData') : t('public.myBooking.requestData')}
              </button>
              {dataMsg && (
                <p className={`text-sm mt-2 ${dataMsg.ok ? 'text-[#1a7a1a]' : 'text-[#f66]'}`}>{dataMsg.text}</p>
              )}
            </div>
          )}

          {!isPreview && (
            <button onClick={() => { setBooking(null); setActionMsg(null); setDataMsg(null); setPayMsg(null) }}
              className="mt-6 bg-transparent border-0 text-muted cursor-pointer text-[0.85rem] p-0">
              ← {t('public.myBooking.searchOther')}
            </button>
          )}
        </div>
      )}
    </div>
  )
}

// Storno-Staffel des Tickets: Stufen mit Ende (laufende hervorgehoben), Gebühr und Rückzahlung beim Storno jetzt;
// nach einem Storno, wie er ausgegangen ist
function CancellationInfo({ info, active }: { info: CancellationInfoData; active: boolean }) {
  const { t, i18n } = useTranslation()
  const tm = (key: string, opts?: Record<string, unknown>) => t(`public.myBooking.${key}`, opts)
  if (!active) {
    if (info.cancelledFree) return <p className="mt-4 pt-4 border-t border-border text-sm m-0">{tm('cancelledFree')}</p>
    if (info.cancellationFee) return <p className="mt-4 pt-4 border-t border-border text-sm m-0">{tm('cancelledWithFee', { fee: money(info.cancellationFee, i18n.language) })}</p>
    return null
  }
  if (!info.configured) return null
  const until = (s: CancellationStageInfo) => formatDay(s.lastDay, i18n.language) + (s.time ? `, ${s.time}` : '')
  // Beginn nach einer Stufe: endet sie mit dem Tag (ohne Uhrzeit), ist das der Folgetag
  const from = (s: CancellationStageInfo) => {
    if (s.time) return until(s)
    const [y, m, d] = s.lastDay.split('-').map(Number)
    return new Date(y, m - 1, d + 1).toLocaleDateString(uiLocale())
  }
  const feeLabel = info.fee && info.fee.amount > 0
    ? tm('stageFeeWith', { fee: feeText(info.fee, i18n.language), amount: money(info.fee.amount, i18n.language) })
    : tm('stageFeeNone')
  const label = (s: CancellationStageInfo) => s.phase === 'Free' ? tm('stageFree') : s.phase === 'Fee' ? feeLabel : tm('stageTransfer')
  const last = info.stages[info.stages.length - 1]
  return (
    <div className="mt-4 pt-4 border-t border-border text-sm" data-cancellation-info>
      <p className="font-semibold m-0 mb-2">{tm('cancellationTitle')}</p>
      {info.unconfirmedFree && <p className="m-0 mb-2">{tm('unconfirmedFree')}</p>}
      <ul className="list-none p-0 m-0 flex flex-col gap-1">
        {info.stages.map(s => (
          <li key={s.phase} className="flex items-start gap-2" style={{ opacity: s.past ? 0.55 : 1, fontWeight: s.current ? 600 : 400 }}>
            <span className="inline-block w-2.5 h-2.5 rounded-full shrink-0 mt-[5px]" style={{ background: PHASE_COLORS[s.phase] }} />
            <span>{label(s)}: {s.past ? tm('stageEnded', { date: until(s) }) : tm('stageUntil', { date: until(s) })}{s.current ? ` (${tm('stageNow')})` : ''}</span>
          </li>
        ))}
        <li className="flex items-start gap-2" style={{ fontWeight: info.phase === 'Closed' ? 600 : 400 }}>
          <span className="inline-block w-2.5 h-2.5 rounded-full shrink-0 mt-[5px]" style={{ background: PHASE_COLORS.Closed }} />
          <span>{last ? tm('stageClosedAfter', { date: from(last) }) : tm('stageClosedAlways')}</span>
        </li>
      </ul>
      {info.phase === 'Fee' && info.fee && info.fee.amount > 0 && (
        <p className="m-0 mt-2 text-muted">
          {tm('feeNow', { fee: money(info.fee.amount, i18n.language), paid: money(info.fee.paid, i18n.language), refund: money(info.fee.refund, i18n.language) })}
          {info.fee.outstanding > 0 && ` ${tm('feeOutstanding', { amount: money(info.fee.outstanding, i18n.language) })}`}
        </p>
      )}
    </div>
  )
}
