import { useState, useRef, useEffect } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { Trans, useTranslation } from 'react-i18next'
import { imageUploadHint, uploadErrorText, uploadProblem } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import { parseRequiredFields } from '../../utils/registrationFormRules'
import type { DiscountOptionPublic, Event, RegistrationField } from '../../types'
import GroupCombobox from '../../components/GroupCombobox'
import EventPreviewBanner from '../../components/EventPreviewBanner'
import { useEmbedPrefix } from '../../utils/embed'
import { localize } from '../../utils/localize'
import { useContentText } from '../../i18n/content'
import { useAuth } from '../../context/AuthContext'
import { useMaintenanceMode } from '../../hooks/useMaintenanceMode'
import { eventDate, eventEnded } from '../../utils/eventDate'
import { openOwnPdfInNewTab } from '../../utils/openPdf'
import { addonCancellationText } from '../../utils/addonCancellation'
import { euro } from '../../utils/money'
import { uiLocale } from '../../utils/format'

interface SectionConfigItem { key: string; label: string; visible: boolean; sortOrder: number; locked?: boolean }

const DEFAULT_FORM_SECTIONS: SectionConfigItem[] = [
  { key: 'personalData', label: 'Name & Kontakt', visible: true, sortOrder: 0, locked: true },
  { key: 'address', label: 'Wohnort', visible: true, sortOrder: 1 },
  { key: 'ticket', label: 'Ticket', visible: true, sortOrder: 2 },
  { key: 'additionalBookings', label: 'Zusatzbuchungen', visible: true, sortOrder: 3 },
  { key: 'importantInfo', label: 'Wichtige Informationen', visible: true, sortOrder: 4 },
  { key: 'character', label: 'Charakter', visible: true, sortOrder: 5 },
  { key: 'customFields', label: 'Weitere Angaben', visible: true, sortOrder: 6 },
  { key: 'agb', label: 'Einverständnis (AGB)', visible: true, sortOrder: 7, locked: true },
]

// Ergänzt Abschnitte, die dem Standard-Set hinzugefügt wurden, nachdem ein Event seine
// Konfiguration bereits gespeichert hatte — sonst verschwinden neue Standardabschnitte
// (z.B. Name & Kontakt) komplett aus dem Formular, statt mit ihrem Default zu erscheinen.
function reconcileSections(stored: SectionConfigItem[], defaults: SectionConfigItem[]): SectionConfigItem[] {
  const known = new Set(stored.map(s => s.key))
  const maxOrder = stored.reduce((m, s) => Math.max(m, s.sortOrder), -1)
  const missing = defaults
    .filter(d => !known.has(d.key))
    .map((d, i) => d.locked ? { ...d, sortOrder: -1 } : { ...d, sortOrder: maxOrder + 1 + i })
  return [...stored, ...missing]
}

function parseSections(json: string | null | undefined): SectionConfigItem[] {
  let sections: SectionConfigItem[]
  try {
    const stored = json ? (JSON.parse(json) as SectionConfigItem[]) : []
    sections = stored.length === 0 ? DEFAULT_FORM_SECTIONS : reconcileSections(stored, DEFAULT_FORM_SECTIONS)
  }
  catch { sections = DEFAULT_FORM_SECTIONS }
  // AGB (gesperrt) immer zeigen — der Server verlangt die Zustimmung, auch wenn der Abschnitt früher ausgeblendet war
  return sections.map(s => s.key === 'agb' ? { ...s, visible: true } : s)
}

interface CharTypeOption {
  id: string
  name: string
  showInTickets: boolean
  requiresApplication: boolean
  sortOrder: number
}

interface FormState {
  firstName: string
  lastName: string
  email: string
  address: string
  birthDate: string
  participantCategoryId: string
  agbAccepted: boolean
  importantInfo: string
  categoryInfo: string
  additionalBookingIds: string[]
  // Angekreuzte Rabattoptionen und Begründungen je Option ("für Rabatt bewerben")
  discountIds: string[]
  discountReasons: Record<string, string>
  characterName: string
  characterGroup: string
  characterDescription: string
  characterType: string
  characterImage: File | null
  customFields: Record<string, string | string[]>
}

const empty: FormState = {
  firstName: '', lastName: '', email: '', address: '', birthDate: '',
  participantCategoryId: '', agbAccepted: false,
  importantInfo: '', categoryInfo: '', additionalBookingIds: [], discountIds: [], discountReasons: {},
  characterName: '', characterGroup: '', characterDescription: '',
  characterType: '', characterImage: null,
  customFields: {},
}

// Vollendete Lebensjahre am Stichtag (beide als JJJJ-MM-TT)
function ageOn(birth: string, day: string): number {
  const [by, bm, bd] = birth.split('-').map(Number)
  const [dy, dm, dd] = day.split('-').map(Number)
  return dy - by - (dm < bm || (dm === bm && dd < bd) ? 1 : 0)
}

// Vorbelegung der Ticketübernahme (TicketPortalController.GetTransferInfo)
interface TransferInfo {
  slug: string
  eventTitle: string
  firstName: string
  lastName: string
  email: string
  categoryId: string
  categoryName?: string | null
  fromName: string
  needsApproval: boolean
}

// transfer: Formular der Ersatzperson zur Ticketübernahme (Link aus "Meine Buchung", Token im Fragment der URL).
// E-Mail und Ticketart stehen fest, der Name ist vorausgefüllt; Rabatte und Zusatzbuchungen gibt es hier nicht, Zahlung und
// Zusatzbuchungen des bisherigen Tickets gehen mit.
// Knopf-Optik wie "Rabattcode anwenden", als Link (Download bzw. neues Fenster)
const AGB_BUTTON: React.CSSProperties = {
  display: 'inline-flex', alignItems: 'center', padding: '0.45rem 1rem', background: 'var(--color-surface2)',
  border: '1px solid var(--color-border)', borderRadius: 5, color: 'var(--color-content)', fontSize: '0.875rem',
  whiteSpace: 'nowrap', textDecoration: 'none', cursor: 'pointer',
}

export default function RegistrationPage({ transfer = false }: { transfer?: boolean } = {}) {
  const { t, i18n } = useTranslation()
  // Selbst gepflegte Inhalte (Ticketarten, Zusatzbuchungen, Feldnamen …) in der Sprache der Oberfläche. Nur die Anzeige:
  // abgeschickt werden immer die Ausgangswerte (IDs, Charaktertyp, gewählte Auswahlmöglichkeit).
  const tc = useContentText()
  const embedPrefix = useEmbedPrefix()
  const { user } = useAuth()
  const maintenanceMode = useMaintenanceMode()
  const canRegisterDuringMaintenance = user?.roles.some(r => ['Admin', 'EventManager'].includes(r)) ?? false
  const { slug } = useParams<{ slug: string }>()
  const [form, setForm] = useState<FormState>(empty)
  const [errors, setErrors] = useState<Partial<Record<keyof FormState, string>>>({})
  const [submitting, setSubmitting] = useState(false)
  const [submitted, setSubmitted] = useState(false)
  // Antwort des Servers: Anmeldung in eine ausgebuchte Kategorie landet auf der Warteliste
  const [submittedWaitlisted, setSubmittedWaitlisted] = useState(false)
  // Zusatzbuchungen, die beim Absenden schon voll waren — stehen auf ihrer Warteliste
  const [waitlistedAddons, setWaitlistedAddons] = useState<string[]>([])
  const [serverError, setServerError] = useState<string | null>(null)
  // Rabattcode: Eingabe, die damit freigeschaltete Option (kommt nicht mit den Event-Daten) und der Code, der sie freigeschaltet hat
  const [codeInput, setCodeInput] = useState('')
  const [unlocked, setUnlocked] = useState<{ option: DiscountOptionPublic; code: string } | null>(null)
  const [codeError, setCodeError] = useState<string | null>(null)
  const [codeChecking, setCodeChecking] = useState(false)
  const imageRef = useRef<HTMLInputElement>(null)
  const [imageError, setImageError] = useState<string | null>(null)
  const formRef = useRef<HTMLDivElement>(null)
  // Ticketübernahme: Token aus dem Link, Vorbelegung und Fehler (Link ungültig, Frist vorbei)
  const [transferToken] = useState(() => transfer ? decodeURIComponent(window.location.hash.replace(/^#/, '')) : '')
  const [transferInfo, setTransferInfo] = useState<TransferInfo | null>(null)
  const [transferError, setTransferError] = useState<string | null>(null)
  const [submittedNeedsApproval, setSubmittedNeedsApproval] = useState(false)

  useEffect(() => {
    if (!transfer) return
    if (!transferToken) { setTransferError(t('public.registration.transfer.invalid')); return }
    apiClient.post<TransferInfo>('/ticket-portal/transfer/info', { token: transferToken })
      .then(r => {
        setTransferInfo(r.data)
        setForm(f => ({ ...f, firstName: r.data.firstName, lastName: r.data.lastName, email: r.data.email, participantCategoryId: r.data.categoryId }))
      })
      .catch((err: unknown) => {
        const data = (err as { response?: { data?: { error?: string } } })?.response?.data
        setTransferError(data?.error ?? t('public.registration.transfer.invalid'))
      })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [transfer, transferToken])

  useEffect(() => {
    formRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }, [])

  // Mit Konto (user.id im Schlüssel): Rabattoptionen hängen davon ab, wer eingeloggt ist
  const { data: event, isLoading } = useQuery({
    queryKey: ['event', slug, user?.id ?? null],
    queryFn: () => apiClient.get<Event>(`/events/${slug}`).then(r => r.data),
    enabled: !!slug,
  })
  const eventTitle = event ? localize(i18n.language, event.title, event.titleEn) : undefined
  const isPreview = event?.isPublished === false

  const { data: allCharTypes = [] } = useQuery<CharTypeOption[]>({
    queryKey: ['character-type-options'],
    queryFn: () => apiClient.get<CharTypeOption[]>('/character-type-options').then(r => r.data),
  })

  const { data: knownGroups = [] } = useQuery<string[]>({
    queryKey: ['groups'],
    queryFn: () => apiClient.get<string[]>('/groups').then(r => r.data),
  })

  // Ohne den Bereich "Charaktertypen" (Konfiguration der Veranstaltung) gibt es keine Auswahl; leere Liste heißt sonst "alle"
  const charTypes = (() => {
    if (event?.characterTypesEnabled === false) return []
    if (!event?.characterTypesJson) return allCharTypes
    try {
      const allowed = JSON.parse(event.characterTypesJson) as string[]
      if (allowed.length === 0) return allCharTypes
      return allCharTypes.filter(ct => allowed.includes(ct.name))
    } catch { return allCharTypes }
  })()

  function set<K extends keyof FormState>(key: K, value: FormState[K]) {
    setForm(f => ({ ...f, [key]: value }))
    setErrors(e => ({ ...e, [key]: undefined }))
  }

  const [emailInvited, setEmailInvited] = useState<boolean | null>(null)

  useEffect(() => {
    if (!event?.isInvitationOnly || transfer) { setEmailInvited(null); return }
    const trimmed = form.email.trim()
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(trimmed)) { setEmailInvited(null); return }

    const timer = setTimeout(() => {
      apiClient.get<{ invited: boolean }>(`/events/${slug}/invitation-check`, { params: { email: trimmed } })
        .then(r => setEmailInvited(r.data.invited))
        .catch(() => setEmailInvited(null))
    }, 500)
    return () => clearTimeout(timer)
  }, [form.email, event?.isInvitationOnly, slug])

  const [customFieldErrors, setCustomFieldErrors] = useState<Record<string, string>>({})

  // Wenn der Ticket-Abschnitt ausgeblendet ist, gibt es keine Auswahl-UI mehr —
  // bei genau einer Kategorie wählen wir sie automatisch, sonst bliebe die Anmeldung unmöglich.
  useEffect(() => {
    const cats = event?.participantCategories ?? []
    const sections = parseSections(event?.formSectionsJson)
    const ticketHidden = sections.find(s => s.key === 'ticket')?.visible === false
    if (ticketHidden && cats.length === 1 && !form.participantCategoryId) {
      set('participantCategoryId', cats[0].id)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [event, form.participantCategoryId])

  if (transfer && transferError) {
    return (
      <div style={{ maxWidth: 620, margin: '4rem auto', padding: '0 1.5rem', textAlign: 'center' }} data-transfer-error>
        <h1 style={{ fontFamily: 'var(--font-heading)', marginBottom: '0.75rem' }}>{t('public.registration.transfer.title')}</h1>
        <p style={{ color: 'var(--muted)', lineHeight: 1.7 }}>{transferError}</p>
      </div>
    )
  }
  if (isLoading || (transfer && !transferInfo)) return <div style={{ padding: '4rem 2rem', color: 'var(--muted)', textAlign: 'center' }}>{t('public.loading')}</div>
  if (!event) return <div style={{ padding: '4rem 2rem', color: 'var(--muted)', textAlign: 'center' }}>{t('public.registration.notFound')}</div>
  // Bewerbungsveranstaltung: Die Anmeldung ist die Bewerbung um einen Platz (nicht bei der Übernahme eines Tickets)
  const appliesForPlace = !!event.isApplicationEvent && !transfer

  if (!transfer && eventEnded(event)) {
    return (
      <div style={{ maxWidth: 560, margin: '0 auto', padding: '4rem 1.5rem', textAlign: 'center' }} data-event-ended>
        <h1 style={{ fontFamily: 'var(--font-heading)', fontSize: 'clamp(1.4rem, 3vw, 2rem)', marginBottom: '0.5rem' }}>{eventTitle}</h1>
        <p style={{ color: 'var(--muted)', marginBottom: '1.5rem' }}>{t('public.event.ended')}</p>
        <Link to={`${embedPrefix}/events/${slug}`} style={{ color: 'var(--red)', textDecoration: 'underline' }}>← {t('public.registration.backToEvent')}</Link>
      </div>
    )
  }

  if ((maintenanceMode === 'medium' || maintenanceMode === 'on') && !canRegisterDuringMaintenance) {
    return (
      <div style={{ maxWidth: 560, margin: '0 auto', padding: '4rem 1.5rem', textAlign: 'center' }}>
        <h1 style={{ fontFamily: 'var(--font-heading)', fontSize: 'clamp(1.4rem, 3vw, 2rem)', marginBottom: '0.5rem' }}>
          {eventTitle}
        </h1>
        <p style={{ color: 'var(--muted)', marginBottom: '2rem' }}>
          {eventDate(event.startDate).toLocaleDateString(uiLocale())} – {eventDate(event.endDate).toLocaleDateString(uiLocale())}
        </p>
        <div style={{ background: '#3a2800', color: '#ffcc66', border: '1px solid #5a4000', borderRadius: 8, padding: '1.5rem' }}>
          {t('public.registration.maintenanceHint')}
        </div>
      </div>
    )
  }

  const formSections = parseSections(event.formSectionsJson)
  const sortedSections = [...formSections].sort((a, b) => a.sortOrder - b.sortOrder)
  const isVisible = (key: string) => formSections.find(s => s.key === key)?.visible ?? true

  const addressVisible = isVisible('address')
  const agbVisible = isVisible('agb')
  const ticketVisible = isVisible('ticket')
  const customFieldsVisible = isVisible('customFields')
  const characterVisible = isVisible('character')
  const requiredFields = parseRequiredFields(event.requiredFormFieldsJson)
  const isRequired = (key: string, section: string = key) => requiredFields.includes(key) && isVisible(section)
  const star = (label: string, required = true) => required ? `${label} *` : label
  // Für die Ticketart angebotene Rabattoptionen mit Betrag (für alle oder je Ticketart), dazu die per Code freigeschaltete
  const offeredDiscounts = (categoryId: string) => [...(event.discountOptions ?? []), ...(unlocked ? [unlocked.option] : [])]
    .map(option => ({ option, amount: option.perCategory ? option.categoryAmounts?.[categoryId] : option.amount }))
    .filter((d): d is { option: DiscountOptionPublic; amount: number } => d.amount != null && d.amount > 0)

  // Code prüfen: Der Server liefert nur die freigeschaltete Option; sie wird gleich angekreuzt. Ein neuer Code ersetzt den alten.
  async function checkCode() {
    const code = codeInput.trim()
    if (!code || codeChecking) return
    setCodeChecking(true)
    setCodeError(null)
    try {
      const res = await apiClient.post<DiscountOptionPublic>(`/events/${slug}/discount-code/check`, { code })
      const option = res.data
      setForm(f => ({
        ...f,
        discountIds: [...f.discountIds.filter(id => id !== unlocked?.option.id && id !== option.id), ...(option.restriction === 'login' ? [] : [option.id])],
      }))
      setUnlocked({ option, code })
      setCodeInput('')
    } catch (err: unknown) {
      const resp = (err as { response?: { status?: number; data?: { error?: string } } })?.response
      setCodeError(resp?.status === 429 ? t('public.registration.discountCodeTooMany') : resp?.data?.error ?? t('public.registration.discountCodeFailed'))
    } finally {
      setCodeChecking(false)
    }
  }

  function validate(): boolean {
    const e: Partial<Record<keyof FormState, string>> = {}
    if (!form.firstName.trim()) e.firstName = t('public.registration.requiredField')
    if (!form.lastName.trim()) e.lastName = t('public.registration.requiredField')
    if (!form.email.trim() || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(form.email))
      e.email = t('public.registration.validEmailRequired')
    if (addressVisible && requiredFields.includes('address') && !form.address.trim()) e.address = t('public.registration.requiredField')
    const chosenCategory = event?.participantCategories?.find(c => c.id === form.participantCategoryId)
    if (chosenCategory?.infoPrompt && isRequired('categoryInfo', 'ticket') && !form.categoryInfo.trim()) e.categoryInfo = t('public.registration.requiredField')
    if (isRequired('importantInfo') && !form.importantInfo.trim()) e.importantInfo = t('public.registration.requiredField')
    if (characterVisible) {
      if (requiredFields.includes('characterName') && !form.characterName.trim()) e.characterName = t('public.registration.requiredField')
      if (requiredFields.includes('characterGroup') && !form.characterGroup.trim()) e.characterGroup = t('public.registration.requiredField')
      if (requiredFields.includes('characterType') && charTypes.length > 0 && !form.characterType) e.characterType = t('public.registration.requiredField')
      if (requiredFields.includes('characterDescription') && !form.characterDescription.trim()) e.characterDescription = t('public.registration.requiredField')
      if (requiredFields.includes('characterImage') && !form.characterImage) e.characterImage = t('public.registration.requiredField')
    }
    if (!form.birthDate || !form.birthDate.match(/^\d{4}-\d{2}-\d{2}$/))
      e.birthDate = t('public.registration.birthDateRequired')
    else {
      // Mindestalter am ersten Veranstaltungstag — der Server prüft dasselbe
      const today = new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Berlin' })
      const minAge = event?.minAge ?? 0
      if (form.birthDate > today || ageOn(form.birthDate, today) > 120) e.birthDate = t('public.registration.birthDateInvalid')
      else if (event && minAge > 0) {
        const age = ageOn(form.birthDate, event.startDate.slice(0, 10)) // StartDate ist deutsche Ortszeit (nur als UTC markiert)
        if (age < minAge) e.birthDate = t('public.registration.minAgeNotReached', { minAge, age })
      }
    }
    if (ticketVisible && !form.participantCategoryId) e.participantCategoryId = t('public.registration.categoryRequired')
    if (agbVisible && !form.agbAccepted) e.agbAccepted = t('public.registration.agbRequired')
    if (offeredDiscounts(form.participantCategoryId).some(d => d.option.requiresReason && d.option.restriction !== 'login'
        && form.discountIds.includes(d.option.id) && !(form.discountReasons[d.option.id] ?? '').trim()))
      e.discountReasons = t('public.registration.discountReasonRequired')

    const cfErrors: Record<string, string> = {}
    if (customFieldsVisible) {
      for (const field of event?.registrationFields ?? []) {
        if (field.isRequired) {
          const val = form.customFields[field.id]
          const isEmpty = !val || (Array.isArray(val) ? val.length === 0 : val.trim() === '')
          if (isEmpty) cfErrors[field.id] = t('public.registration.requiredField')
        }
      }
    }
    setCustomFieldErrors(cfErrors)

    setErrors(e)
    return Object.keys(e).length === 0 && Object.keys(cfErrors).length === 0
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (!validate()) return
    setSubmitting(true)
    setServerError(null)

    const data = new FormData()
    data.append('firstName', form.firstName.trim())
    data.append('lastName', form.lastName.trim())
    data.append('email', form.email.trim())
    data.append('address', form.address.trim())
    data.append('birthDate', new Date(form.birthDate).toISOString())
    data.append('participantCategoryId', form.participantCategoryId)
    data.append('agbAccepted', String(form.agbAccepted))
    if (form.importantInfo) data.append('importantInfo', form.importantInfo)
    if (form.categoryInfo) data.append('categoryInfo', form.categoryInfo)
    form.additionalBookingIds.forEach(id => data.append('additionalBookingIds', id))
    const chosenDiscounts = offeredDiscounts(form.participantCategoryId).filter(d => form.discountIds.includes(d.option.id))
    chosenDiscounts.forEach(d => data.append('discountOptionIds', d.option.id))
    if (unlocked && chosenDiscounts.some(d => d.option.id === unlocked.option.id)) data.append('discountCode', unlocked.code)
    const reasons = Object.fromEntries(chosenDiscounts.filter(d => d.option.requiresReason).map(d => [d.option.id, (form.discountReasons[d.option.id] ?? '').trim()]))
    if (Object.keys(reasons).length > 0) data.append('discountReasonsJson', JSON.stringify(reasons))
    if (form.characterName) data.append('characterName', form.characterName)
    if (form.characterGroup) data.append('characterGroup', form.characterGroup)
    if (form.characterDescription) data.append('characterDescription', form.characterDescription)
    if (form.characterType) data.append('characterType', form.characterType)
    if (form.characterImage) data.append('characterImage', form.characterImage)
    if (Object.keys(form.customFields).length > 0)
      data.append('customFieldAnswersJson', JSON.stringify(form.customFields))
    if (transfer) data.append('transferToken', transferToken)

    try {
      const res = await apiClient.post<{ id: string; status?: string; waitlistedAddons?: string[]; transfer?: { needsApproval: boolean } }>(`/events/${slug}/registrations`, data, {
        headers: { 'Content-Type': 'multipart/form-data' },
      })
      setSubmittedNeedsApproval(!!res.data?.transfer?.needsApproval)
      setSubmittedWaitlisted(res.data?.status === 'Waitlisted')
      setWaitlistedAddons(res.data?.waitlistedAddons ?? [])
      setSubmitted(true)
      window.scrollTo(0, 0)
    } catch (err: unknown) {
      const resp = (err as { response?: { status?: number; data?: { error?: string } } })?.response
      if (resp?.status === 409) {
        setServerError(resp.data?.error ?? t('public.registration.alreadyRegistered'))
      } else if (resp?.status === 403) {
        setServerError(resp.data?.error ?? t('public.registration.invitationOnly'))
      } else if (resp?.status === 400 && resp.data?.error) {
        setServerError(resp.data.error)
      } else if (resp?.status === 413) {
        setServerError(uploadErrorText(err, t, t('public.registration.submitFailed')))
      } else {
        setServerError(t('public.registration.submitFailed'))
      }
    } finally {
      setSubmitting(false)
    }
  }

  if (submitted && transfer) {
    return (
      <div style={{ maxWidth: 620, margin: '4rem auto', padding: '0 1.5rem', textAlign: 'center' }} data-transfer-done>
        <div style={{ fontSize: '3rem', marginBottom: '1rem' }}>✓</div>
        <h1 style={{ fontFamily: 'var(--font-heading)', marginBottom: '0.75rem' }}>
          {t(submittedNeedsApproval ? 'public.registration.transfer.doneApprovalTitle' : 'public.registration.transfer.doneTitle')}
        </h1>
        <p style={{ color: 'var(--muted)', lineHeight: 1.7, marginBottom: '2rem' }}>
          {t(submittedNeedsApproval ? 'public.registration.transfer.doneApprovalBody' : 'public.registration.transfer.doneBody',
            { eventTitle, email: form.email })}
        </p>
        <Link to={`${embedPrefix}/events/${slug}`} style={{ color: 'var(--red)', textDecoration: 'underline' }}>← {t('public.registration.backToEvent')}</Link>
      </div>
    )
  }

  if (submitted) {
    return (
      <div style={{ maxWidth: 620, margin: '4rem auto', padding: '0 1.5rem', textAlign: 'center' }}>
        <div style={{ fontSize: '3rem', marginBottom: '1rem' }}>✓</div>
        <h1 style={{ fontFamily: 'var(--font-heading)', marginBottom: '0.75rem' }}>
          {t(submittedWaitlisted ? 'public.registration.waitlistSuccessTitle' : appliesForPlace ? 'public.registration.applicationEventSuccessTitle' : 'public.registration.successTitle')}
        </h1>
        <p style={{ color: 'var(--muted)', lineHeight: 1.7, marginBottom: '2rem' }}>
          <Trans i18nKey={submittedWaitlisted ? 'public.registration.waitlistSuccessBody' : appliesForPlace ? 'public.registration.applicationEventSuccessBody' : 'public.registration.successBody'}
            values={{ eventTitle, email: form.email }}
            components={{ 1: <strong style={{ color: 'var(--text)' }} />, 3: <strong style={{ color: 'var(--text)' }} /> }} />
        </p>
        {waitlistedAddons.length > 0 && (
          <p style={{ color: '#b06a00', lineHeight: 1.6, marginBottom: '2rem' }}>
            {t('public.registration.addonWaitlistNotice', { names: waitlistedAddons.join(', ') })}
          </p>
        )}
        <Link to={`${embedPrefix}/events/${slug}`} style={{ color: 'var(--red)', textDecoration: 'underline' }}>← {t('public.registration.backToEvent')}</Link>
      </div>
    )
  }

  const categories = event.participantCategories ?? []
  const bookings = event.additionalBookings ?? []

  const renderDynamicSection = (key: string) => {
    switch (key) {
      case 'personalData':
        return (
          <Section key="personalData" title={t('public.registration.sections.personalData')}>
            <Row>
              <Field label={star(t('public.registration.fields.firstName'))} error={errors.firstName}>
                <input style={inp(!!errors.firstName)} value={form.firstName}
                  onChange={e => set('firstName', e.target.value)} placeholder={t('public.registration.placeholders.firstName')} />
              </Field>
              <Field label={star(t('public.registration.fields.lastName'))} error={errors.lastName}>
                <input style={inp(!!errors.lastName)} value={form.lastName}
                  onChange={e => set('lastName', e.target.value)} placeholder={t('public.registration.placeholders.lastName')} />
              </Field>
            </Row>
            <Field label={star(t('public.registration.fields.email'))} error={errors.email}>
              <input type="email" style={{ ...inp(!!errors.email), ...(transfer ? { opacity: 0.7, cursor: 'not-allowed' } : {}) }} value={form.email}
                readOnly={transfer} aria-readonly={transfer}
                onChange={e => set('email', e.target.value)} placeholder={t('public.registration.placeholders.email')} />
              {transfer && <p style={{ color: 'var(--muted)', fontSize: '0.8rem', marginTop: '0.35rem' }}>{t('public.registration.transfer.emailFixed')}</p>}
              {emailInvited === false && (
                <p style={{ color: '#c07a10', fontSize: '0.8rem', marginTop: '0.35rem' }}>
                  {t('public.registration.invitationWarning')}
                </p>
              )}
            </Field>
            <Field label={star(t('public.registration.fields.birthDate'))} error={errors.birthDate}>
              {(() => {
                const [bYear = '', bMonth = '', bDay = ''] = form.birthDate ? form.birthDate.split('-') : []
                const updateBirth = (part: 0 | 1 | 2, val: string) => {
                  const parts: string[] = form.birthDate ? form.birthDate.split('-') : ['', '', '']
                  while (parts.length < 3) parts.push('')
                  parts[part] = val
                  set('birthDate', parts.join('-'))
                }
                const selBase: React.CSSProperties = { ...inp(!!errors.birthDate), minWidth: 0 }
                const months = t('public.registration.months', { returnObjects: true }) as string[]
                return (
                  <div style={{ display: 'flex', gap: '0.5rem' }}>
                    <select value={bDay} onChange={e => updateBirth(2, e.target.value)}
                      style={{ ...selBase, width: 78 }}>
                      <option value="">{t('public.registration.day')}</option>
                      {Array.from({ length: 31 }, (_, i) => {
                        const d = String(i + 1).padStart(2, '0')
                        return <option key={d} value={d}>{i + 1}</option>
                      })}
                    </select>
                    <select value={bMonth} onChange={e => updateBirth(1, e.target.value)}
                      style={{ ...selBase, flex: 1 }}>
                      <option value="">{t('public.registration.month')}</option>
                      {months.map((name, i) => {
                        const m = String(i + 1).padStart(2, '0')
                        return <option key={m} value={m}>{name}</option>
                      })}
                    </select>
                    <select value={bYear} onChange={e => updateBirth(0, e.target.value)}
                      style={{ ...selBase, width: 88 }}>
                      <option value="">{t('public.registration.year')}</option>
                      {Array.from({ length: THIS_YEAR - 1919 }, (_, i) => {
                        const y = String(THIS_YEAR - i)
                        return <option key={y} value={y}>{y}</option>
                      })}
                    </select>
                  </div>
                )
              })()}
            </Field>
          </Section>
        )

      case 'address':
        return (
          <Section key="address" title={t('public.registration.sections.address')}>
            <Field label={star(t('public.registration.fields.address'), requiredFields.includes('address'))} error={errors.address}>
              <textarea style={{ ...inp(!!errors.address), minHeight: 80, resize: 'vertical', lineHeight: 1.5 }}
                value={form.address} onChange={e => set('address', e.target.value)}
                placeholder={t('public.registration.placeholders.address')} />
            </Field>
          </Section>
        )

      case 'ticket': {
        const selectedCategory = categories.find(c => c.id === form.participantCategoryId)
        if (transfer) {
          return (
            <Section key="ticket" title={t('public.registration.sections.ticket')}>
              <Field label={t('public.registration.fields.ticketCategory')}>
                <div style={{ ...radioLabel(true), cursor: 'default' }} data-transfer-category>
                  <span style={{ flex: 1 }}>{tc(transferInfo?.categoryName ?? selectedCategory?.name)}</span>
                </div>
              </Field>
              <p style={{ color: 'var(--muted)', fontSize: '0.85rem', lineHeight: 1.6, margin: 0 }}>{t('public.registration.transfer.takeoverNote')}</p>
              {selectedCategory?.infoPrompt && (
                <Field label={star(tc(selectedCategory.infoPrompt), requiredFields.includes('categoryInfo'))} error={errors.categoryInfo}>
                  <input style={inp(!!errors.categoryInfo)} value={form.categoryInfo}
                    onChange={e => set('categoryInfo', e.target.value)} placeholder={tc(selectedCategory.infoPrompt)} />
                </Field>
              )}
            </Section>
          )
        }
        // Rabatte für alle oder je Ticketart (dann erst sichtbar, wenn eine Ticketart mit Rabatt gewählt ist)
        const discounts = offeredDiscounts(form.participantCategoryId)
        // Angezeigter Rabatt höchstens so hoch wie Ticket + gewählte Zusatzbuchungen (wie RegistrationPricing.EffectiveDiscount)
        // Preisstufen: heute gültiger Preis je Ticketart; Staffel als Zeile unter dem Namen (vergangene Stufen nicht)
        const stagesOn = event.paymentPolicy === 'Stages' && (event.priceStages?.length ?? 0) > 0
        const priceOf = (c: typeof categories[number]) => stagesOn ? (c.currentPrice ?? c.price) : c.price
        const day = (iso: string) => {
          const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
          return new Date(y, m - 1, d).toLocaleDateString(uiLocale(), { day: '2-digit', month: '2-digit' })
        }
        const stageLine = (c: typeof categories[number]) => !stagesOn ? null : (
          <span style={{ display: 'block', color: 'var(--muted)', fontSize: '0.8rem', marginTop: 2 }} data-stage-line>
            {(event.priceStages ?? []).filter(s => !s.past).map((s, i) => {
              const p = c.stagePrices?.find(x => x.id === s.id)?.price ?? c.price
              return (
                <span key={s.id} style={s.current ? { fontWeight: 700, color: 'var(--text)' } : undefined}>
                  {i > 0 && ' · '}{t('public.registration.stageUntil', { date: day(s.endsOn) })}: {p != null ? euro(p) : '–'}
                </span>
              )
            })}
            {c.price != null && <span> · {t('public.registration.stageAfter')}: {euro(c.price)}</span>}
          </span>
        )
        const subtotal = (selectedCategory ? priceOf(selectedCategory) ?? 0 : 0) + (event.additionalBookings ?? [])
          .filter(b => form.additionalBookingIds.includes(b.id)).reduce((sum, b) => sum + (b.price ?? 0), 0)
        const unlockedElsewhere = unlocked && form.participantCategoryId && !discounts.some(d => d.option.id === unlocked.option.id)
        return (
          <Section key="ticket" title={t('public.registration.sections.ticket')}>
            <Field label={star(t('public.registration.fields.ticketCategory'))} error={errors.participantCategoryId}>
              {categories.length === 0
                ? <p style={{ color: 'var(--muted)', fontSize: '0.9rem' }}>{t('public.registration.noCategoriesDefined')}</p>
                : <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                    {categories.map(c => {
                      // Ausgebucht: ohne Warteliste nicht wählbar, mit Warteliste wählbar ("Anmeldung auf Warteliste")
                      // Bewerbungsveranstaltung: Bewerben geht auch, wenn alle Plätze vergeben sind (die Grenze greift bei der Zulassung)
                      const isFull = !event.isApplicationEvent && c.freeSlots != null && c.freeSlots <= 0
                      const blocked = isFull && !event.waitlistWhenFull
                      return (
                        <label key={c.id} style={{ ...radioLabel(form.participantCategoryId === c.id), ...(blocked ? { opacity: 0.55, cursor: 'not-allowed' } : {}) }}>
                          <input type="radio" name="category" value={c.id} disabled={blocked}
                            checked={form.participantCategoryId === c.id}
                            onChange={() => set('participantCategoryId', c.id)} />
                          <span style={{ flex: 1 }}>{tc(c.name)}{stageLine(c)}</span>
                          {isFull
                            ? <span style={{ color: blocked ? '#c05050' : '#ffaa44', fontSize: '0.85rem', fontWeight: 600 }}>
                                {t(blocked ? 'public.registration.categorySoldOut' : 'public.registration.waitlistBadge')}
                              </span>
                            : event.showFreeSlots && c.freeSlots != null
                              ? <span style={{ color: 'var(--muted)', fontSize: '0.85rem' }}>{t('public.registration.freeSlots', { count: c.freeSlots })}</span>
                            : c.count != null && !event.hideCapacity
                              ? <span style={{ color: 'var(--muted)', fontSize: '0.85rem' }}>{t('public.registration.slotsAvailable', { count: c.count })}</span>
                              : null}
                          {priceOf(c) != null && <span style={{ fontWeight: 600, minWidth: 70, textAlign: 'right' }}>{euro(priceOf(c)!)}</span>}
                        </label>
                      )
                    })}
                  </div>
              }
              {stagesOn && (
                <p style={{ color: 'var(--muted)', fontSize: '0.82rem', marginTop: '0.5rem' }} data-stage-hint>
                  {t('public.registration.stageHint')}
                </p>
              )}
              {event.isApplicationEvent && !transfer && (
                <p data-testid="application-event-notice" style={{ marginTop: '0.6rem', padding: '0.6rem 0.8rem', borderRadius: 6, border: '1px solid #ffaa4466', background: '#ffaa4414', color: 'var(--text)', fontSize: '0.88rem' }}>
                  {t('public.registration.applicationEventNotice')}
                </p>
              )}
              {!event.isApplicationEvent && selectedCategory && selectedCategory.freeSlots != null && selectedCategory.freeSlots <= 0 && event.waitlistWhenFull && (
                <p style={{ marginTop: '0.6rem', padding: '0.6rem 0.8rem', borderRadius: 6, border: '1px solid #ffaa4466', background: '#ffaa4414', color: 'var(--text)', fontSize: '0.88rem' }}>
                  ⏳ {t('public.registration.waitlistNotice')}
                </p>
              )}
              {event.vatPercent != null && event.vatPercent > 0 && (
                <p style={{ color: 'var(--muted)', fontSize: '0.8rem', marginTop: '0.5rem' }}>
                  {t('public.registration.vatIncluded', { percent: event.vatPercent })}
                </p>
              )}
            </Field>
            {discounts.length > 0 && (
              <div data-testid="registration-discounts" style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem', marginTop: '0.25rem' }}>
                {discounts.map(({ option, amount }) => {
                  const locked = option.restriction === 'login'
                  const checked = form.discountIds.includes(option.id) && !locked
                  const label = tc(option.label) || t('public.registration.discountDefaultLabel')
                  const reason = form.discountReasons[option.id] ?? ''
                  return (
                    <div key={option.id} data-discount={option.id}>
                      <label style={{ ...radioLabel(checked), ...(locked ? { opacity: 0.65, cursor: 'not-allowed' } : {}) }}>
                        <input type="checkbox" checked={checked} disabled={locked}
                          onChange={e => set('discountIds', e.target.checked
                            ? [...form.discountIds, option.id] : form.discountIds.filter(id => id !== option.id))} />
                        <span style={{ flex: 1 }}>
                          {label}
                          {locked && (
                            <span style={{ display: 'block', fontSize: '0.8rem', color: 'var(--muted)' }}>
                              {t('public.registration.discountLoginOnly')} ·{' '}
                              <Link to={`/login?next=${encodeURIComponent(window.location.pathname)}`} style={{ color: 'var(--red)', textDecoration: 'underline' }}>
                                {t('public.registration.discountLoginLink')}
                              </Link>
                            </span>
                          )}
                        </span>
                        <span style={{ fontWeight: 600, minWidth: 70, textAlign: 'right' }}>−{euro(subtotal > 0 ? Math.min(amount, subtotal) : amount)}</span>
                      </label>
                      {checked && option.requiresReason && (
                        <div style={{ marginTop: '0.5rem' }}>
                          <Field label={star(t('public.registration.discountReasonLabel', { label }), true)}
                            error={!reason.trim() ? errors.discountReasons : undefined}>
                            <textarea style={{ ...inp(!!errors.discountReasons && !reason.trim()), minHeight: 70, resize: 'vertical' }} maxLength={1000}
                              value={reason} placeholder={t('public.registration.discountReasonPlaceholder')}
                              aria-label={t('public.registration.discountReasonLabel', { label })}
                              onChange={e => set('discountReasons', { ...form.discountReasons, [option.id]: e.target.value })} />
                          </Field>
                        </div>
                      )}
                    </div>
                  )
                })}
              </div>
            )}
            {event.hasDiscountCodes && (
              <div data-testid="registration-discount-code">
                <Field label={t('public.registration.discountCodeLabel')} error={codeError ?? undefined}>
                  <div style={{ display: 'flex', gap: '0.5rem' }}>
                    <input style={{ ...inp(!!codeError), textTransform: 'uppercase' }} value={codeInput} maxLength={64} autoComplete="off"
                      aria-label={t('public.registration.discountCodeLabel')} placeholder={t('public.registration.discountCodePlaceholder')}
                      onChange={e => { setCodeInput(e.target.value); setCodeError(null) }}
                      onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); void checkCode() } }} />
                    <button type="button" onClick={() => void checkCode()} disabled={!codeInput.trim() || codeChecking}
                      style={{ padding: '0.45rem 1rem', background: 'var(--color-surface2)', border: '1px solid var(--color-border)', borderRadius: 5, color: 'var(--color-content)', cursor: 'pointer', fontSize: '0.875rem', whiteSpace: 'nowrap' }}>
                      {t('public.registration.discountCodeApply')}
                    </button>
                  </div>
                </Field>
                {unlocked && (
                  <p style={{ color: 'var(--muted)', fontSize: '0.8rem', marginTop: '0.35rem' }} data-discount-code-applied>
                    {unlockedElsewhere
                      ? t('public.registration.discountCodeNotForCategory', { label: tc(unlocked.option.label) || t('public.registration.discountDefaultLabel') })
                      : t('public.registration.discountCodeApplied', { code: unlocked.code.toUpperCase(), label: tc(unlocked.option.label) || t('public.registration.discountDefaultLabel') })}
                  </p>
                )}
              </div>
            )}
            {selectedCategory?.infoPrompt && (
              <Field label={star(tc(selectedCategory.infoPrompt), requiredFields.includes('categoryInfo'))} error={errors.categoryInfo}>
                <input style={inp(!!errors.categoryInfo)} value={form.categoryInfo}
                  onChange={e => set('categoryInfo', e.target.value)}
                  placeholder={tc(selectedCategory.infoPrompt)} />
              </Field>
            )}
          </Section>
        )
      }

      case 'additionalBookings':
        return bookings.length > 0 && !transfer ? (
          <Section key="additionalBookings" title={t('public.registration.sections.additionalBookings')}>
            <Field label={t('public.registration.fields.additionalBookings')}>
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                {bookings.map(b => {
                  const checked = form.additionalBookingIds.includes(b.id)
                  // Voll: bleibt wählbar, kommt dann auf die Warteliste der Zusatzbuchung (siehe RegistrationsController.Register)
                  const full = b.available === 0
                  return (
                    <label key={b.id} style={radioLabel(checked)}>
                      <input type="checkbox" checked={checked}
                        onChange={e => {
                          const ids = e.target.checked
                            ? [...form.additionalBookingIds, b.id]
                            : form.additionalBookingIds.filter(id => id !== b.id)
                          set('additionalBookingIds', ids)
                        }} />
                      <span style={{ flex: 1 }}>
                        {tc(b.name)}
                        {full
                          ? <span style={{ marginLeft: 6, color: '#b06a00', fontSize: '0.8rem', fontWeight: 600 }}>{t('public.registration.addonWaitlistBadge')}</span>
                          : b.available != null && <span style={{ marginLeft: 6, color: 'var(--muted)', fontSize: '0.8rem' }}>{t('public.registration.remaining', { count: b.available })}</span>}
                        {b.description && <span style={{ display: 'block', color: 'var(--muted)', fontSize: '0.82rem' }}>{tc(b.description)}</span>}
                        <span style={{ display: 'block', color: 'var(--muted)', fontSize: '0.78rem', whiteSpace: 'pre-line' }} data-addon-cancel-info>
                          {addonCancellationText(t, b.cancellationMode, b.cancellationTerms)}
                        </span>
                      </span>
                      {b.price != null && <span style={{ fontWeight: 600, minWidth: 70, textAlign: 'right' }}>{euro(b.price)}</span>}
                    </label>
                  )
                })}
              </div>
            </Field>
          </Section>
        ) : null

      case 'importantInfo':
        return (
          <Section key="importantInfo" title={t('public.registration.sections.importantInfo')}>
            <p style={{ fontSize: '0.88rem', color: 'var(--muted)', marginBottom: '0.75rem', lineHeight: 1.6 }}>
              {t('public.registration.importantInfoHint')}
            </p>
            <Field label={star(t('public.registration.fields.yourNotes'), requiredFields.includes('importantInfo'))} error={errors.importantInfo}>
              <textarea style={{ ...inp(!!errors.importantInfo), minHeight: 100, resize: 'vertical', lineHeight: 1.6 }}
                value={form.importantInfo}
                onChange={e => set('importantInfo', e.target.value)}
                placeholder={t('public.registration.placeholders.importantInfo')} />
            </Field>
          </Section>
        )

      case 'character':
        return (
          <Section key="character" title={t('public.registration.sections.character')}>
            <Row>
              <Field label={star(t('public.registration.fields.characterName'), requiredFields.includes('characterName'))} error={errors.characterName}>
                <input style={inp(!!errors.characterName)} value={form.characterName}
                  onChange={e => set('characterName', e.target.value)} placeholder={t('public.registration.placeholders.characterName')} />
              </Field>
              <Field label={star(t('public.registration.fields.characterGroup'), requiredFields.includes('characterGroup'))} error={errors.characterGroup}>
                <GroupCombobox
                  style={inp(!!errors.characterGroup)}
                  invalid={!!errors.characterGroup}
                  value={form.characterGroup}
                  onChange={v => set('characterGroup', v)}
                  groups={knownGroups}
                  maxLength={120}
                  ariaLabel={t('public.registration.fields.characterGroup')}
                  placeholder={t('public.registration.placeholders.characterGroup')}
                />
              </Field>
            </Row>

            {charTypes.length > 0 && (
              <Field label={star(t('public.registration.fields.characterType'), requiredFields.includes('characterType'))} error={errors.characterType}>
                <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
                  {charTypes.map(ct => (
                    <label key={ct.id} style={radioLabel(form.characterType === ct.name)}>
                      <input type="radio" name="characterType" value={ct.name}
                        checked={form.characterType === ct.name}
                        onChange={() => set('characterType', ct.name)} />
                      <span style={{ flex: 1 }}>{tc(ct.name)}</span>
                      {ct.requiresApplication && <ApplicationBadge />}
                    </label>
                  ))}
                  {form.characterType && (
                    <button type="button" onClick={() => set('characterType', '')}
                      style={{ alignSelf: 'flex-start', background: 'none', border: 'none', color: 'var(--muted)', cursor: 'pointer', fontSize: '0.8rem', padding: 0 }}>
                      ✕ {t('public.registration.removeSelection')}
                    </button>
                  )}
                </div>
              </Field>
            )}

            <Field label={star(t('public.registration.fields.characterDescription'), requiredFields.includes('characterDescription'))} error={errors.characterDescription}>
              <textarea
                style={{ ...inp(!!errors.characterDescription), minHeight: 130, resize: 'vertical', border: '1px solid var(--color-border)', background: 'var(--color-surface2)', lineHeight: 1.65 }}
                value={form.characterDescription}
                onChange={e => set('characterDescription', e.target.value)}
                placeholder={t('public.registration.placeholders.characterDescription')} />
            </Field>

            <Field label={star(t('public.registration.fields.characterImage'), requiredFields.includes('characterImage'))} error={errors.characterImage}>
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                <div style={{ display: 'flex', gap: '0.75rem', alignItems: 'center' }}>
                  <button type="button"
                    onClick={() => imageRef.current?.click()}
                    style={{ padding: '0.45rem 1rem', background: 'var(--color-surface2)', border: '1px solid var(--color-border)', borderRadius: 5, color: 'var(--color-content)', cursor: 'pointer', fontSize: '0.875rem' }}>
                    📷 {t('public.registration.choosePhoto')}
                  </button>
                  {form.characterImage && (
                    <span style={{ fontSize: '0.85rem', color: 'var(--muted)' }}>{form.characterImage.name}</span>
                  )}
                  {form.characterImage && (
                    <button type="button" onClick={() => { set('characterImage', null); setImageError(null); if (imageRef.current) imageRef.current.value = '' }}
                      style={{ background: 'none', border: 'none', color: 'var(--muted)', cursor: 'pointer', fontSize: '0.85rem' }}>✕</button>
                  )}
                </div>
                {form.characterImage && (
                  <img src={URL.createObjectURL(form.characterImage)} alt={t('public.registration.preview')}
                    style={{ maxHeight: 160, maxWidth: 200, borderRadius: 6, objectFit: 'cover', border: '1px solid var(--border)' }} />
                )}
                <input ref={imageRef} type="file" accept="image/*" style={{ display: 'none' }}
                  onChange={async e => {
                    const input = e.target, file = input.files?.[0]
                    // Auswahl abgebrochen: das bisherige Bild bleibt
                    if (!file) return
                    const problem = await uploadProblem(file, t)
                    setImageError(problem)
                    if (!problem) set('characterImage', file)
                    input.value = ''
                  }} />
                <span style={{ fontSize: '0.8rem', color: 'var(--muted)' }}>{imageUploadHint(t)}</span>
                {imageError && <span role="alert" data-testid="character-image-error" style={{ fontSize: '0.85rem', color: '#c00', overflowWrap: 'anywhere' }}>{imageError}</span>}
              </div>
            </Field>
          </Section>
        )

      case 'customFields':
        return (event.registrationFields ?? []).length > 0 ? (
          <Section key="customFields" title={t('public.registration.sections.customFields')}>
            {(event.registrationFields ?? []).map(field => (
              <Field key={field.id} label={`${tc(field.label)}${field.isRequired ? ' *' : ''}`} error={customFieldErrors[field.id]}>
                <CustomField
                  field={field}
                  value={form.customFields[field.id] ?? (field.fieldType === 'checkbox' ? [] : '')}
                  onChange={val => set('customFields', { ...form.customFields, [field.id]: val })}
                  hasError={!!customFieldErrors[field.id]}
                />
              </Field>
            ))}
          </Section>
        ) : null

      case 'agb':
        return (
          <Section key="agb" title={t('public.registration.sections.agb')}>
            {event.agbUrl && (
              // Zwei Knöpfe nebeneinander: Datei speichern oder in einem neuen Fenster/Tab ansehen
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.5rem', marginBottom: '0.75rem' }} data-agb-actions>
                <a href={event.agbUrl} download={event.agbFileName ?? t('public.registration.agbFileName')} style={AGB_BUTTON} data-agb-download>
                  {t('public.registration.agbDownload')}
                </a>
                <a href={event.agbUrl} target="_blank" rel="noopener noreferrer" style={AGB_BUTTON} data-agb-open
                  onClick={e => { if (openOwnPdfInNewTab(event.agbUrl!)) e.preventDefault() }}>
                  {t('public.registration.agbOpen')}
                </a>
              </div>
            )}
            <label style={{ display: 'flex', gap: '0.75rem', alignItems: 'flex-start', cursor: 'pointer' }}>
              <input type="checkbox" checked={form.agbAccepted}
                onChange={e => set('agbAccepted', e.target.checked)}
                style={{ marginTop: 3, flexShrink: 0 }} />
              <span style={{ fontSize: '0.9rem', color: errors.agbAccepted ? '#f66' : 'var(--text)', lineHeight: 1.6 }}>
                {t('public.registration.agbIntro')}{event.agbUrl
                  ? <> <a href={event.agbUrl} download={event.agbFileName ?? t('public.registration.agbFileName')} style={{ color: 'var(--red)', textDecoration: 'underline' }}>{t('public.registration.agbLabel')}</a></>
                  : <> <strong>{t('public.registration.agbLabel')}</strong></>
                } {t('public.registration.agbOutro')}
              </span>
            </label>
            {errors.agbAccepted && <p style={{ color: '#f66', fontSize: '0.8rem', marginTop: '0.25rem' }}>{errors.agbAccepted}</p>}
          </Section>
        )

      default:
        return null
    }
  }

  return (
    <div ref={formRef} style={{ maxWidth: 720, margin: '0 auto', padding: '2rem 1.5rem 4rem' }}>
      {isPreview && <EventPreviewBanner />}
      <Link to={`${embedPrefix}/events/${slug}`} style={{ color: 'var(--muted)', fontSize: '0.9rem' }}>← {eventTitle}</Link>
      <h1 style={{ fontFamily: 'var(--font-heading)', fontSize: 'clamp(1.6rem, 4vw, 2.4rem)', margin: '0.75rem 0 0.25rem' }}>
        {t(transfer ? 'public.registration.transfer.title' : 'public.registration.title')}
      </h1>
      <p style={{ color: 'var(--muted)', marginBottom: transfer ? '0.75rem' : '2.5rem' }}>{eventTitle}</p>
      {transfer && transferInfo && (
        <p style={{ marginBottom: '2.5rem', padding: '0.75rem 1rem', borderRadius: 6, border: '1px solid var(--color-border)', background: 'var(--color-surface)', lineHeight: 1.6 }} data-transfer-intro>
          {t('public.registration.transfer.intro', { from: transferInfo.fromName })}
          {transferInfo.needsApproval && <> {t('public.registration.transfer.approvalNote')}</>}
        </p>
      )}

      <form onSubmit={handleSubmit} noValidate style={{ display: 'flex', flexDirection: 'column', gap: '2rem' }}>

        {/* ── Konfigurierbare Abschnitte ── */}
        {sortedSections
          .filter(s => s.visible)
          .map(s => renderDynamicSection(s.key))}

        {serverError && (
          <p style={{ color: '#f66', padding: '0.75rem 1rem', background: 'rgba(255,80,80,0.08)', borderRadius: 6, border: '1px solid #5a1010' }}>
            {serverError}
          </p>
        )}

        <div style={{ display: 'flex', gap: '1rem', alignItems: 'center' }}>
          <button type="submit" disabled={submitting || isPreview} style={{
            padding: '0.85rem 2.5rem', background: 'var(--color-red)', color: '#fff',
            border: 'none', borderRadius: 6, fontSize: '1rem', fontWeight: 700,
            fontFamily: 'var(--font-heading)', cursor: submitting || isPreview ? 'default' : 'pointer',
            opacity: submitting || isPreview ? 0.7 : 1,
          }}>
            {submitting ? t('public.registration.submitting') : t(transfer ? 'public.registration.transfer.submit' : appliesForPlace ? 'public.registration.applicationEventSubmit' : 'public.registration.submit')}
          </button>
          <Link to={`${embedPrefix}/events/${slug}`} style={{ color: 'var(--muted)', fontSize: '0.9rem' }}>{t('public.registration.cancel')}</Link>
        </div>
      </form>
    </div>
  )
}

function CustomField({
  field, value, onChange, hasError,
}: {
  field: RegistrationField
  value: string | string[]
  onChange: (val: string | string[]) => void
  hasError: boolean
}) {
  const { t } = useTranslation()
  const tc = useContentText()   // nur die Beschriftung; der gespeicherte Wert bleibt die Auswahlmöglichkeit im Original
  const opts: string[] = (() => {
    try { return field.optionsJson ? (JSON.parse(field.optionsJson) as string[]) : [] }
    catch { return [] }
  })()

  if (field.fieldType === 'textarea') {
    return (
      <textarea style={{ ...inp(hasError), minHeight: 90, resize: 'vertical', lineHeight: 1.6 }}
        value={value as string} placeholder={tc(field.placeholder) ?? undefined}
        onChange={e => onChange(e.target.value)} />
    )
  }
  if (field.fieldType === 'dropdown') {
    return (
      <select style={inp(hasError)} value={value as string} onChange={e => onChange(e.target.value)}>
        <option value="">{t('public.registration.selectPlaceholder')}</option>
        {opts.map(o => <option key={o} value={o}>{tc(o)}</option>)}
      </select>
    )
  }
  if (field.fieldType === 'radio') {
    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
        {opts.map(o => (
          <label key={o} style={radioLabel(value === o)}>
            <input type="radio" checked={value === o} onChange={() => onChange(o)} />
            <span>{tc(o)}</span>
          </label>
        ))}
      </div>
    )
  }
  if (field.fieldType === 'checkbox') {
    const checked = Array.isArray(value) ? value : []
    return (
      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
        {opts.map(o => (
          <label key={o} style={radioLabel(checked.includes(o))}>
            <input type="checkbox" checked={checked.includes(o)}
              onChange={e => {
                const next = e.target.checked ? [...checked, o] : checked.filter(v => v !== o)
                onChange(next)
              }} />
            <span>{tc(o)}</span>
          </label>
        ))}
      </div>
    )
  }
  return (
    <input style={inp(hasError)} value={value as string} placeholder={tc(field.placeholder) ?? undefined}
      onChange={e => onChange(e.target.value)} />
  )
}

function ApplicationBadge() {
  const { t } = useTranslation()
  const [show, setShow] = useState(false)
  return (
    <span style={{ position: 'relative', display: 'inline-flex', alignItems: 'center' }}
      onMouseEnter={() => setShow(true)} onMouseLeave={() => setShow(false)}>
      <span style={{ fontSize: '0.72rem', background: '#c8860a', color: '#fff', padding: '0.1rem 0.4rem', borderRadius: 3, fontWeight: 600, cursor: 'default', whiteSpace: 'nowrap' }}>
        {t('public.registration.applicationBadge')}
      </span>
      {show && (
        <span style={{ position: 'absolute', bottom: '130%', left: '50%', transform: 'translateX(-50%)', background: '#222', color: '#eee', fontSize: '0.78rem', padding: '0.4rem 0.6rem', borderRadius: 4, whiteSpace: 'nowrap', zIndex: 10, pointerEvents: 'none', boxShadow: '0 2px 8px rgba(0,0,0,0.4)' }}>
          {t('public.registration.applicationTooltip')}
        </span>
      )}
    </span>
  )
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <fieldset style={{ border: '1px solid var(--border)', borderRadius: 8, padding: '1.25rem 1.5rem' }}>
      <legend style={{ fontFamily: 'var(--font-heading)', fontSize: '1.05rem', padding: '0 0.5rem', color: 'var(--text)' }}>
        {title}
      </legend>
      <div style={{ display: 'flex', flexDirection: 'column', gap: '1rem' }}>{children}</div>
    </fieldset>
  )
}

function Row({ children }: { children: React.ReactNode }) {
  return <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '1rem' }}>{children}</div>
}

function Field({ label, error, children }: { label: string; error?: string; children: React.ReactNode }) {
  return (
    <div>
      <label style={{ fontSize: '0.85rem', color: error ? '#f66' : 'var(--muted)', display: 'block', marginBottom: '0.35rem' }}>
        {label}
      </label>
      {children}
      {error && <p style={{ color: '#f66', fontSize: '0.78rem', marginTop: '0.25rem' }}>{error}</p>}
    </div>
  )
}

const THIS_YEAR = new Date().getFullYear()

const inp = (hasError: boolean): React.CSSProperties => ({
  width: '100%', padding: '0.55rem 0.75rem', background: 'var(--color-surface2)',
  border: `1px solid ${hasError ? 'var(--color-red)' : 'var(--color-border)'}`,
  borderRadius: 5, color: 'var(--color-content)', fontSize: '0.9rem',
  boxSizing: 'border-box', outline: 'none', fontFamily: 'inherit',
})

const radioLabel = (active: boolean): React.CSSProperties => ({
  display: 'flex', alignItems: 'center', gap: '0.65rem',
  padding: '0.55rem 0.75rem', borderRadius: 6, cursor: 'pointer',
  border: `1px solid ${active ? 'var(--red)' : 'var(--border)'}`,
  background: active ? 'rgba(180,30,30,0.08)' : 'transparent',
  transition: 'border-color 0.15s, background 0.15s',
})
