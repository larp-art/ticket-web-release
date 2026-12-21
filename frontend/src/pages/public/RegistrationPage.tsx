import { useState, useRef, useEffect } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { Trans, useTranslation } from 'react-i18next'
import { imageUploadHint, uploadErrorText, uploadProblem } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import { effectiveRequiredFields } from '../../utils/registrationFormRules'
import type { DiscountOptionPublic, Event, RegistrationField } from '../../types'
import type { CharacterTypeOption, SectionConfigItem } from '../../types/event'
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
import { parseSections } from '../../utils/eventSections'
import type { ApiError } from '../../types'
import { errorText } from '../../utils/errorText'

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

interface FormState {
  firstName: string
  lastName: string
  email: string
  address: string
  birthDate: string
  participantCategoryId: string
  agbAccepted: boolean
  importantInfo: string
  /** Einwilligung zu den Gesundheitsangaben in importantInfo (nur wenn der Betreiber sie verlangt) */
  healthConsent: boolean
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
  importantInfo: '', healthConsent: false, categoryInfo: '', additionalBookingIds: [], discountIds: [], discountReasons: {},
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
  // Fehlertext des Servers; ohne ihn gilt der allgemeine Hinweis, übersetzt erst beim Anzeigen (folgt dem Sprachwechsel,
  // ohne dass der Effekt mit t die Vorbelegung neu laden müsste)
  const [transferError, setTransferError] = useState<{ server?: string } | null>(null)
  const [submittedNeedsApproval, setSubmittedNeedsApproval] = useState(false)

  useEffect(() => {
    if (!transfer) return
    if (!transferToken) { setTransferError({}); return }
    apiClient.post<TransferInfo>('/ticket-portal/transfer/info', { token: transferToken })
      .then(r => {
        setTransferInfo(r.data)
        setForm(f => ({ ...f, firstName: r.data.firstName, lastName: r.data.lastName, email: r.data.email, participantCategoryId: r.data.categoryId }))
      })
      .catch((err: unknown) => {
        setTransferError({ server: errorText(err) })
      })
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

  const { data: allCharTypes = [] } = useQuery<CharacterTypeOption[]>({
    queryKey: ['character-type-options'],
    queryFn: () => apiClient.get<CharacterTypeOption[]>('/character-type-options').then(r => r.data),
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
  }, [form.email, event?.isInvitationOnly, slug, transfer])

  const [customFieldErrors, setCustomFieldErrors] = useState<Record<string, string>>({})

  // Wenn der Ticket-Abschnitt ausgeblendet ist, gibt es keine Auswahl-UI mehr —
  // bei genau einer Kategorie wählen wir sie automatisch, sonst bliebe die Anmeldung unmöglich.
  useEffect(() => {
    const cats = event?.participantCategories ?? []
    const sections = parseSections(event?.formSectionsJson, DEFAULT_FORM_SECTIONS)
    const ticketHidden = sections.find(s => s.key === 'ticket')?.visible === false
    if (ticketHidden && cats.length === 1 && !form.participantCategoryId) {
      set('participantCategoryId', cats[0].id)
    }
  }, [event, form.participantCategoryId])

  if (transfer && transferError) {
    return (
      <div className="max-w-[620px] my-16 mx-auto py-0 px-6 text-center" data-transfer-error>
        <h1 className="font-heading mb-3">{t('public.registration.transfer.title')}</h1>
        <p className="text-[color:var(--muted)] leading-[1.7]">{transferError.server ?? t('public.registration.transfer.invalid')}</p>
      </div>
    )
  }
  if (isLoading || (transfer && !transferInfo)) return <div className="py-16 px-8 text-[color:var(--muted)] text-center">{t('public.loading')}</div>
  if (!event) return <div className="py-16 px-8 text-[color:var(--muted)] text-center">{t('public.registration.notFound')}</div>
  // Bewerbungsveranstaltung: Die Anmeldung ist die Bewerbung um einen Platz (nicht bei der Übernahme eines Tickets)
  const appliesForPlace = !!event.isApplicationEvent && !transfer

  if (!transfer && eventEnded(event)) {
    return (
      <div className="max-w-[560px] my-0 mx-auto py-16 px-6 text-center" data-event-ended>
        <h1 className="font-heading text-[length:clamp(1.4rem,3vw,2rem)]! mb-2">{eventTitle}</h1>
        <p className="text-[color:var(--muted)] mb-6">{t('public.event.ended')}</p>
        <Link to={`${embedPrefix}/events/${slug}`} className="text-[color:var(--color-red)] underline">← {t('public.registration.backToEvent')}</Link>
      </div>
    )
  }

  if ((maintenanceMode === 'medium' || maintenanceMode === 'on') && !canRegisterDuringMaintenance) {
    return (
      <div className="max-w-[560px] my-0 mx-auto py-16 px-6 text-center">
        <h1 className="font-heading text-[length:clamp(1.4rem,3vw,2rem)]! mb-2">
          {eventTitle}
        </h1>
        <p className="text-[color:var(--muted)] mb-8">
          {eventDate(event.startDate).toLocaleDateString(uiLocale())} – {eventDate(event.endDate).toLocaleDateString(uiLocale())}
        </p>
        <div className="bg-[#3a2800] text-[#ffcc66] border border-[#5a4000] rounded-[8px] p-6">
          {t('public.registration.maintenanceHint')}
        </div>
      </div>
    )
  }

  const formSections = parseSections(event.formSectionsJson, DEFAULT_FORM_SECTIONS)
  const sortedSections = [...formSections].sort((a, b) => a.sortOrder - b.sortOrder)
  const isVisible = (key: string) => formSections.find(s => s.key === key)?.visible ?? true

  const addressVisible = isVisible('address')
  const agbVisible = isVisible('agb')
  const ticketVisible = isVisible('ticket')
  const customFieldsVisible = isVisible('customFields')
  const characterVisible = isVisible('character')
  const requiredFields = effectiveRequiredFields(event.requiredFormFieldsJson, !!event.healthConsentText)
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
      setCodeError((err as ApiError).response?.status === 429 ? t('public.registration.discountCodeTooMany') : errorText(err) ?? t('public.registration.discountCodeFailed'))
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
    // Gesundheitsangaben nur mit Einwilligung; ohne Angaben braucht es keine (der Server prüft dasselbe)
    if (event?.healthConsentText && isVisible('importantInfo') && form.importantInfo.trim() && !form.healthConsent)
      e.healthConsent = t('public.registration.healthConsentRequired')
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
    if (form.importantInfo.trim() && form.healthConsent) data.append('healthConsent', 'true')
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
      const resp = (err as ApiError).response
      const serverText = errorText(err)
      if (resp?.status === 409) {
        setServerError(serverText ?? t('public.registration.alreadyRegistered'))
      } else if (resp?.status === 403) {
        setServerError(serverText ?? t('public.registration.invitationOnly'))
      } else if (resp?.status === 400 && serverText) {
        setServerError(serverText)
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
      <div className="max-w-[620px] my-16 mx-auto py-0 px-6 text-center" data-transfer-done>
        <div className="text-[length:3rem] mb-4">✓</div>
        <h1 className="font-heading mb-3">
          {t(submittedNeedsApproval ? 'public.registration.transfer.doneApprovalTitle' : 'public.registration.transfer.doneTitle')}
        </h1>
        <p className="text-[color:var(--muted)] leading-[1.7] mb-8">
          {t(submittedNeedsApproval ? 'public.registration.transfer.doneApprovalBody' : 'public.registration.transfer.doneBody',
            { eventTitle, email: form.email })}
        </p>
        <Link to={`${embedPrefix}/events/${slug}`} className="text-[color:var(--color-red)] underline">← {t('public.registration.backToEvent')}</Link>
      </div>
    )
  }

  if (submitted) {
    return (
      <div className="max-w-[620px] my-16 mx-auto py-0 px-6 text-center">
        <div className="text-[length:3rem] mb-4">✓</div>
        <h1 className="font-heading mb-3">
          {t(submittedWaitlisted ? 'public.registration.waitlistSuccessTitle' : appliesForPlace ? 'public.registration.applicationEventSuccessTitle' : 'public.registration.successTitle')}
        </h1>
        <p className="text-[color:var(--muted)] leading-[1.7] mb-8">
          <Trans i18nKey={submittedWaitlisted ? 'public.registration.waitlistSuccessBody' : appliesForPlace ? 'public.registration.applicationEventSuccessBody' : 'public.registration.successBody'}
            values={{ eventTitle, email: form.email }}
            components={{ 1: <strong className="text-[color:var(--text)]" />, 3: <strong className="text-[color:var(--text)]" /> }} />
        </p>
        {waitlistedAddons.length > 0 && (
          <p className="text-[#b06a00] leading-[1.6] mb-8">
            {t('public.registration.addonWaitlistNotice', { names: waitlistedAddons.join(', ') })}
          </p>
        )}
        <Link to={`${embedPrefix}/events/${slug}`} className="text-[color:var(--color-red)] underline">← {t('public.registration.backToEvent')}</Link>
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
              {transfer && <p className="text-[color:var(--muted)] text-[length:0.8rem] mt-[0.35rem]">{t('public.registration.transfer.emailFixed')}</p>}
              {emailInvited === false && (
                <p className="text-[#c07a10] text-[length:0.8rem] mt-[0.35rem]">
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
                  <div className="flex gap-2">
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
                  <span className="flex-1">{tc(transferInfo?.categoryName ?? selectedCategory?.name)}</span>
                </div>
              </Field>
              <p className="text-[color:var(--muted)] text-[length:0.85rem] leading-[1.6] m-0">{t('public.registration.transfer.takeoverNote')}</p>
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
        // Ende einer Stufe: Tag und Monat, das Jahr klein darunter (Staffeln reichen oft über den Jahreswechsel).
        // Grundlinie der Zeile bleibt die von Tag und Monat (inline-flex richtet sich nach der ersten Zeile).
        const day = (iso: string) => {
          const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
          return (
            <span className="inline-flex flex-col items-center leading-[1.15]" data-stage-date>
              <span>{new Date(y, m - 1, d).toLocaleDateString(uiLocale(), { day: '2-digit', month: '2-digit' })}</span>
              <span className="text-[length:0.75em] font-normal">{y}</span>
            </span>
          )
        }
        // "bis {{date}}" mit dem Datum als Element: Text der Übersetzung um die Stelle des Datums herum
        const until = (iso: string) => {
          const [before, after = ''] = t('public.registration.stageUntil', { date: '\u0001' }).split('\u0001')
          return <>{before}{day(iso)}{after}</>
        }
        const stageLine = (c: typeof categories[number]) => !stagesOn ? null : (
          <span className="block text-[color:var(--muted)] text-[length:0.8rem] mt-[2px]" data-stage-line>
            {(event.priceStages ?? []).filter(s => !s.past).map((s, i) => {
              const p = c.stagePrices?.find(x => x.id === s.id)?.price ?? c.price
              return (
                <span key={s.id} style={s.current ? { fontWeight: 700, color: 'var(--text)' } : undefined}>
                  {i > 0 && ' · '}{until(s.endsOn)}: {p != null ? euro(p) : '–'}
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
                ? <p className="text-[color:var(--muted)] text-[length:0.9rem]">{t('public.registration.noCategoriesDefined')}</p>
                : <div className="flex flex-col gap-2">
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
                          <span className="flex-1">{tc(c.name)}{stageLine(c)}</span>
                          {isFull
                            ? <span className="text-[length:0.85rem] font-semibold" style={{ color: blocked ? '#c05050' : '#ffaa44' }}>
                                {t(blocked ? 'public.registration.categorySoldOut' : 'public.registration.waitlistBadge')}
                              </span>
                            : event.showFreeSlots && c.freeSlots != null
                              ? <span className="text-[color:var(--muted)] text-[length:0.85rem]">{t('public.registration.freeSlots', { count: c.freeSlots })}</span>
                            : c.count != null && !event.hideCapacity
                              ? <span className="text-[color:var(--muted)] text-[length:0.85rem]">{t('public.registration.slotsAvailable', { count: c.count })}</span>
                              : null}
                          {priceOf(c) != null && <span className="font-semibold min-w-[70px] text-right">{euro(priceOf(c)!)}</span>}
                        </label>
                      )
                    })}
                  </div>
              }
              {stagesOn && (
                <p className="text-[color:var(--muted)] text-[length:0.82rem] mt-2" data-stage-hint>
                  {t('public.registration.stageHint')}
                </p>
              )}
              {event.isApplicationEvent && !transfer && (
                <p data-testid="application-event-notice" className="mt-[0.6rem] py-[0.6rem] px-[0.8rem] rounded-[6px] border border-[#ffaa4466] bg-[#ffaa4414] text-[color:var(--text)] text-[length:0.88rem]">
                  {t('public.registration.applicationEventNotice')}
                </p>
              )}
              {!event.isApplicationEvent && selectedCategory && selectedCategory.freeSlots != null && selectedCategory.freeSlots <= 0 && event.waitlistWhenFull && (
                <p className="mt-[0.6rem] py-[0.6rem] px-[0.8rem] rounded-[6px] border border-[#ffaa4466] bg-[#ffaa4414] text-[color:var(--text)] text-[length:0.88rem]">
                  ⏳ {t('public.registration.waitlistNotice')}
                </p>
              )}
              {event.vatPercent != null && event.vatPercent > 0 && (
                <p className="text-[color:var(--muted)] text-[length:0.8rem] mt-2">
                  {t('public.registration.vatIncluded', { percent: event.vatPercent })}
                </p>
              )}
            </Field>
            {discounts.length > 0 && (
              <div data-testid="registration-discounts" className="flex flex-col gap-2 mt-1">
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
                        <span className="flex-1">
                          {label}
                          {locked && (
                            <span className="block text-[length:0.8rem] text-[color:var(--muted)]">
                              {t('public.registration.discountLoginOnly')} ·{' '}
                              <Link to={`/login?next=${encodeURIComponent(window.location.pathname)}`} className="text-[color:var(--color-red)] underline">
                                {t('public.registration.discountLoginLink')}
                              </Link>
                            </span>
                          )}
                        </span>
                        <span className="font-semibold min-w-[70px] text-right">−{euro(subtotal > 0 ? Math.min(amount, subtotal) : amount)}</span>
                      </label>
                      {checked && option.requiresReason && (
                        <div className="mt-2">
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
                  <div className="flex gap-2">
                    <input style={{ ...inp(!!codeError), textTransform: 'uppercase' }} value={codeInput} maxLength={64} autoComplete="off"
                      aria-label={t('public.registration.discountCodeLabel')} placeholder={t('public.registration.discountCodePlaceholder')}
                      onChange={e => { setCodeInput(e.target.value); setCodeError(null) }}
                      onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); void checkCode() } }} />
                    <button type="button" onClick={() => void checkCode()} disabled={!codeInput.trim() || codeChecking}
                      className="py-[0.45rem] px-4 bg-[color:var(--color-surface2)] border border-[color:var(--color-border)] rounded-[5px] text-[color:var(--color-content)] cursor-pointer text-[length:0.875rem] whitespace-nowrap">
                      {t('public.registration.discountCodeApply')}
                    </button>
                  </div>
                </Field>
                {unlocked && (
                  <p className="text-[color:var(--muted)] text-[length:0.8rem] mt-[0.35rem]" data-discount-code-applied>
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
              <div className="flex flex-col gap-2">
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
                      <span className="flex-1">
                        {tc(b.name)}
                        {full
                          ? <span className="ml-[6px] text-[#b06a00] text-[length:0.8rem] font-semibold">{t('public.registration.addonWaitlistBadge')}</span>
                          : b.available != null && <span className="ml-[6px] text-[color:var(--muted)] text-[length:0.8rem]">{t('public.registration.remaining', { count: b.available })}</span>}
                        {b.description && <span className="block text-[color:var(--muted)] text-[length:0.82rem]">{tc(b.description)}</span>}
                        <span className="block text-[color:var(--muted)] text-[length:0.78rem] whitespace-pre-line" data-addon-cancel-info>
                          {addonCancellationText(t, b.cancellationMode, b.cancellationTerms)}
                        </span>
                      </span>
                      {b.price != null && <span className="font-semibold min-w-[70px] text-right">{euro(b.price)}</span>}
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
            <p className="text-[length:0.88rem] text-[color:var(--muted)] mb-3 leading-[1.6]">
              {t('public.registration.importantInfoHint')}
            </p>
            <Field label={star(t('public.registration.fields.yourNotes'), requiredFields.includes('importantInfo'))} error={errors.importantInfo}>
              <textarea style={{ ...inp(!!errors.importantInfo), minHeight: 100, resize: 'vertical', lineHeight: 1.6 }}
                value={form.importantInfo}
                onChange={e => set('importantInfo', e.target.value)}
                placeholder={t('public.registration.placeholders.importantInfo')} />
            </Field>
            {event.healthConsentText && (
              <div className="mt-3" data-health-consent>
                <label className="flex gap-3 items-start cursor-pointer">
                  <input type="checkbox" checked={form.healthConsent}
                    onChange={e => set('healthConsent', e.target.checked)}
                    className="mt-[3px] shrink-0" />
                  <span className="text-[length:0.9rem] leading-[1.6]" style={{ color: errors.healthConsent ? '#f66' : 'var(--text)' }}>
                    {event.healthConsentText}
                  </span>
                </label>
                <p className="text-[length:0.8rem] text-[color:var(--muted)] mt-1 ml-[1.75rem]">{t('public.registration.healthConsentHint')}</p>
                {errors.healthConsent && <p className="text-[#f66] text-[length:0.8rem] mt-1">{errors.healthConsent}</p>}
              </div>
            )}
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
                <div className="flex flex-col gap-[0.45rem]">
                  {charTypes.map(ct => (
                    <label key={ct.id} style={radioLabel(form.characterType === ct.name)}>
                      <input type="radio" name="characterType" value={ct.name}
                        checked={form.characterType === ct.name}
                        onChange={() => set('characterType', ct.name)} />
                      <span className="flex-1">{tc(ct.name)}</span>
                      {ct.requiresApplication && <ApplicationBadge />}
                    </label>
                  ))}
                  {form.characterType && (
                    <button type="button" onClick={() => set('characterType', '')}
                      className="self-start [background:none] border-none text-[color:var(--muted)] cursor-pointer text-[length:0.8rem] p-0">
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
              <div className="flex flex-col gap-2">
                <div className="flex gap-3 items-center">
                  <button type="button"
                    onClick={() => imageRef.current?.click()}
                    className="py-[0.45rem] px-4 bg-[color:var(--color-surface2)] border border-[color:var(--color-border)] rounded-[5px] text-[color:var(--color-content)] cursor-pointer text-[length:0.875rem]">
                    📷 {t('public.registration.choosePhoto')}
                  </button>
                  {form.characterImage && (
                    <span className="text-[length:0.85rem] text-[color:var(--muted)]">{form.characterImage.name}</span>
                  )}
                  {form.characterImage && (
                    <button type="button" onClick={() => { set('characterImage', null); setImageError(null); if (imageRef.current) imageRef.current.value = '' }}
                      className="[background:none] border-none text-[color:var(--muted)] cursor-pointer text-[length:0.85rem]">✕</button>
                  )}
                </div>
                {form.characterImage && (
                  <img src={URL.createObjectURL(form.characterImage)} alt={t('public.registration.preview')}
                    className="max-h-[160px] max-w-[200px] rounded-[6px] object-cover border border-[color:var(--border)]" />
                )}
                <input ref={imageRef} type="file" accept="image/*" className="hidden"
                  onChange={async e => {
                    const input = e.target, file = input.files?.[0]
                    // Auswahl abgebrochen: das bisherige Bild bleibt
                    if (!file) return
                    const problem = await uploadProblem(file, t)
                    setImageError(problem)
                    if (!problem) set('characterImage', file)
                    input.value = ''
                  }} />
                <span className="text-[length:0.8rem] text-[color:var(--muted)]">{imageUploadHint(t)}</span>
                {imageError && <span role="alert" data-testid="character-image-error" className="text-[length:0.85rem] text-[#c00] wrap-anywhere">{imageError}</span>}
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
              <div className="flex flex-wrap gap-2 mb-3" data-agb-actions>
                <a href={event.agbUrl} download={event.agbFileName ?? t('public.registration.agbFileName')} style={AGB_BUTTON} data-agb-download>
                  {t('public.registration.agbDownload')}
                </a>
                <a href={event.agbUrl} target="_blank" rel="noopener noreferrer" style={AGB_BUTTON} data-agb-open
                  onClick={e => { if (openOwnPdfInNewTab(event.agbUrl!)) e.preventDefault() }}>
                  {t('public.registration.agbOpen')}
                </a>
              </div>
            )}
            <label className="flex gap-3 items-start cursor-pointer">
              <input type="checkbox" checked={form.agbAccepted}
                onChange={e => set('agbAccepted', e.target.checked)}
                className="mt-[3px] shrink-0" />
              <span className="text-[length:0.9rem] leading-[1.6]" style={{ color: errors.agbAccepted ? '#f66' : 'var(--text)' }}>
                {t('public.registration.agbIntro')}{event.agbUrl
                  ? <> <a href={event.agbUrl} download={event.agbFileName ?? t('public.registration.agbFileName')} className="text-[color:var(--color-red)] underline">{t('public.registration.agbLabel')}</a></>
                  : <> <strong>{t('public.registration.agbLabel')}</strong></>
                } {t('public.registration.agbOutro')}
              </span>
            </label>
            {errors.agbAccepted && <p className="text-[#f66] text-[length:0.8rem] mt-1">{errors.agbAccepted}</p>}
          </Section>
        )

      default:
        return null
    }
  }

  return (
    <div ref={formRef} className="max-w-[720px] my-0 mx-auto pt-8 px-6 pb-16">
      {isPreview && <EventPreviewBanner />}
      <Link to={`${embedPrefix}/events/${slug}`} className="text-[color:var(--muted)] text-[length:0.9rem]">← {eventTitle}</Link>
      <h1 className="font-heading text-[length:clamp(1.6rem,4vw,2.4rem)]! mt-3 mx-0 mb-1">
        {t(transfer ? 'public.registration.transfer.title' : 'public.registration.title')}
      </h1>
      <p className="text-[color:var(--muted)]" style={{ marginBottom: transfer ? '0.75rem' : '2.5rem' }}>{eventTitle}</p>
      {transfer && transferInfo && (
        <p className="mb-10 py-3 px-4 rounded-[6px] border border-[color:var(--color-border)] bg-[color:var(--color-surface)] leading-[1.6]" data-transfer-intro>
          {t('public.registration.transfer.intro', { from: transferInfo.fromName })}
          {transferInfo.needsApproval && <> {t('public.registration.transfer.approvalNote')}</>}
        </p>
      )}

      <form onSubmit={handleSubmit} noValidate className="flex flex-col gap-8">

        {/* ── Konfigurierbare Abschnitte ── */}
        {sortedSections
          .filter(s => s.visible)
          .map(s => renderDynamicSection(s.key))}

        {serverError && (
          <p className="text-[#f66] py-3 px-4 bg-[color:rgba(255,80,80,0.08)] rounded-[6px] border border-[#5a1010]">
            {serverError}
          </p>
        )}

        <div className="flex gap-4 items-center">
          <button type="submit" disabled={submitting || isPreview} className="py-[0.85rem] px-10 bg-[color:var(--color-red)] text-white border-none rounded-[6px] text-[length:1rem] font-bold font-heading" style={{ cursor: submitting || isPreview ? 'default' : 'pointer', opacity: submitting || isPreview ? 0.7 : 1 }}>
            {submitting ? t('public.registration.submitting') : t(transfer ? 'public.registration.transfer.submit' : appliesForPlace ? 'public.registration.applicationEventSubmit' : 'public.registration.submit')}
          </button>
          <Link to={`${embedPrefix}/events/${slug}`} className="text-[color:var(--muted)] text-[length:0.9rem]">{t('public.registration.cancel')}</Link>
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
      <div className="flex flex-col gap-[0.4rem]">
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
      <div className="flex flex-col gap-[0.4rem]">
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
    <span className="relative inline-flex items-center"
      onMouseEnter={() => setShow(true)} onMouseLeave={() => setShow(false)}>
      <span className="text-[length:0.72rem] bg-[#c8860a] text-white py-[0.1rem] px-[0.4rem] rounded-[3px] font-semibold cursor-default whitespace-nowrap">
        {t('public.registration.applicationBadge')}
      </span>
      {show && (
        <span className="absolute bottom-[130%] left-[50%] [transform:translateX(-50%)] bg-[#222] text-[#eee] text-[length:0.78rem] py-[0.4rem] px-[0.6rem] rounded-[4px] whitespace-nowrap z-10 pointer-events-none shadow-[0_2px_8px_rgba(0,0,0,0.4)]">
          {t('public.registration.applicationTooltip')}
        </span>
      )}
    </span>
  )
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <fieldset className="border border-[color:var(--border)] rounded-[8px] py-5 px-6">
      <legend className="font-heading text-[length:1.05rem] py-0 px-2 text-[color:var(--text)]">
        {title}
      </legend>
      <div className="flex flex-col gap-4">{children}</div>
    </fieldset>
  )
}

function Row({ children }: { children: React.ReactNode }) {
  return <div className="grid grid-cols-[1fr_1fr] gap-4">{children}</div>
}

function Field({ label, error, children }: { label: string; error?: string; children: React.ReactNode }) {
  return (
    <div>
      <label className="text-[length:0.85rem] block mb-[0.35rem]" style={{ color: error ? '#f66' : 'var(--muted)' }}>
        {label}
      </label>
      {children}
      {error && <p className="text-[#f66] text-[length:0.78rem] mt-1">{error}</p>}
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
  border: `1px solid ${active ? 'var(--color-red)' : 'var(--border)'}`,
  background: active ? 'rgba(180,30,30,0.08)' : 'transparent',
  transition: 'border-color 0.15s, background 0.15s',
})
