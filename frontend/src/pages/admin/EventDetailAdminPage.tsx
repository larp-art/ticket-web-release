import { useState, useEffect, useCallback, useRef, useMemo } from 'react'
import { useParams, Link, useNavigate } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import { EventRight, useEventAccess, useGlobalRoles } from '../../hooks/useEventAccess'
import EventAccessSection from './EventAccessSection'
import type { Event, Location, RegistrationField, EventInvitation } from '../../types'
import MediaPickerModal from '../../components/MediaPickerModal'
import TicketPermissionsModal from './TicketPermissionsModal'
import { CheckInSection, type SurchargeScope } from './CheckInSection'
import { PaymentsSection } from './PaymentsSection'
import { blockMinus, nonNegative } from '../../utils/nonNegative'
import { toDiscountPayload, toDiscountRows, type DiscountOptionEntity } from './DiscountOptionsEditor'
import { toStagePayload, toStageRows } from './PriceStagesEditor'
import RichTextEditor from '../../components/RichTextEditor'
import { contentIdOf, withContents } from '../../utils/eventSections'
import { useFeatureFlag } from '../../hooks/useFeatureFlags'
import { useIsMobile } from '../../hooks/useIsMobile'
import LocalizedField, { Translatable } from '../../components/admin/LocalizedField'
import HeroImageField from '../../components/admin/HeroImageField'
import { EventCancellationSection } from './EventCancellationSection'
import ToggleSwitch from '../../components/admin/ToggleSwitch'
import { DEFAULT_REQUIRED_FIELDS, parseRequiredFields } from '../../utils/registrationFormRules'
import { describeChange, newKey, withIds, type EventDraft } from './eventDraft'
import { ALL_EVENT_MODULE_KEYS, EventModuleSwitches, moduleDefault } from './EventModuleSwitches'
import { openOwnPdfInNewTab } from '../../utils/openPdf'
import { ADDON_CANCELLATION_MODES } from '../../utils/addonCancellation'
import { uiLocale } from '../../utils/format'

type CategoryRow = { id?: string; _key?: string; name: string; count?: number; price?: number; hasOnSitePaymentSurcharge?: boolean; onSitePaymentSurchargeAmount?: number; depositAmount?: number; infoPrompt?: string; paymentRecipientId?: string | null; payPalRecipientId?: string | null; noBankTransfer?: boolean; noPayPal?: boolean; lateFeeAmount?: number }
type BookingRow = { id?: string; _key?: string; name: string; price?: number; description?: string; totalCapacity?: number; isAvailableForSelfService?: boolean; cancellationMode?: string; cancellationTerms?: string }
interface CharTypeOption { id: string; name: string; requiresApplication: boolean; sortOrder: number }
interface ContentBlock { id: string; title: string; titleEn?: string | null; body: string; bodyEn?: string | null; isPublished: boolean; sortOrder: number }
type FieldType = 'text' | 'textarea' | 'dropdown' | 'radio' | 'checkbox'
interface FieldDraft { id?: string; label: string; fieldType: FieldType; optionsJson: string | null; placeholder: string | null; isRequired: boolean; sortOrder: number }
interface SectionConfigItem { key: string; label: string; visible: boolean; sortOrder: number; locked?: boolean }

const DEFAULT_PAGE_SECTIONS: SectionConfigItem[] = [
  { key: 'description', label: 'Beschreibung', visible: true, sortOrder: 0 },
  { key: 'map', label: 'Karte (Google Maps)', visible: true, sortOrder: 1 },
  { key: 'dimensions', label: 'Dimensionen', visible: true, sortOrder: 2 },
  { key: 'accommodation', label: 'Unterkunft', visible: true, sortOrder: 3 },
  { key: 'prices', label: 'Preise', visible: true, sortOrder: 4 },
  { key: 'catering', label: 'Verpflegung', visible: true, sortOrder: 5 },
  { key: 'social', label: 'Folgt uns', visible: true, sortOrder: 6 },
  { key: 'note', label: 'Hinweis', visible: true, sortOrder: 7 },
  { key: 'registrationInfo', label: 'Anmeldeprozedere', visible: true, sortOrder: 8 },
]

const DEFAULT_FORM_SECTIONS: SectionConfigItem[] = [
  { key: 'personalData', label: 'Name & Kontakt', visible: true, sortOrder: 0, locked: true },
  { key: 'address', label: 'Wohnort', visible: true, sortOrder: 1 },
  { key: 'ticket', label: 'Ticket', visible: true, sortOrder: 2 },
  { key: 'additionalBookings', label: 'Zusatzbuchungen', visible: true, sortOrder: 3 },
  { key: 'importantInfo', label: 'Wichtige Informationen', visible: true, sortOrder: 4 },
  { key: 'character', label: 'Charakter', visible: true, sortOrder: 5 },
  { key: 'customFields', label: 'Weitere Angaben (eigene Felder)', visible: true, sortOrder: 6 },
  { key: 'agb', label: 'Einverständnis (AGB)', visible: true, sortOrder: 7, locked: true },
]

// section: Abschnitt, in dem das Feld steht. locked: immer Pflicht, die Anmeldung braucht das Feld.
const REQUIRED_FIELD_ROWS: { key: string; section: string; locked?: boolean }[] = [
  { key: 'firstName', section: 'personalData', locked: true },
  { key: 'lastName', section: 'personalData', locked: true },
  { key: 'email', section: 'personalData', locked: true },
  { key: 'birthDate', section: 'personalData', locked: true },
  { key: 'address', section: 'address' },
  { key: 'participantCategory', section: 'ticket', locked: true },
  { key: 'categoryInfo', section: 'ticket' },
  { key: 'importantInfo', section: 'importantInfo' },
  { key: 'characterName', section: 'character' },
  { key: 'characterGroup', section: 'character' },
  { key: 'characterType', section: 'character' },
  { key: 'characterDescription', section: 'character' },
  { key: 'characterImage', section: 'character' },
  { key: 'agb', section: 'agb', locked: true },
]

// Ergänzt Abschnitte, die dem Standard-Set hinzugefügt wurden, nachdem ein Event seine
// Konfiguration bereits gespeichert hatte — sonst verschwinden neue Standardabschnitte
// (z.B. Name & Kontakt) komplett aus der Konfigurationsliste, statt mit ihrem Default zu erscheinen.
function reconcileSections(stored: SectionConfigItem[], defaults: SectionConfigItem[]): SectionConfigItem[] {
  const known = new Set(stored.map(s => s.key))
  const maxOrder = stored.reduce((m, s) => Math.max(m, s.sortOrder), -1)
  const missing = defaults
    .filter(d => !known.has(d.key))
    .map((d, i) => d.locked ? { ...d, sortOrder: -1 } : { ...d, sortOrder: maxOrder + 1 + i })
  return [...stored, ...missing]
}

function parseStoredSections(json: string | null | undefined, defaults: SectionConfigItem[]): SectionConfigItem[] {
  let sections: SectionConfigItem[]
  try {
    const stored = json ? (JSON.parse(json) as SectionConfigItem[]) : []
    sections = stored.length === 0 ? defaults : reconcileSections(stored, defaults)
  }
  catch { sections = defaults }
  // Gesperrte Abschnitte (z.B. AGB) sind immer sichtbar, auch wenn sie früher ausgeblendet gespeichert wurden
  const locked = new Set(defaults.filter(d => d.locked).map(d => d.key))
  return sections.map(s => locked.has(s.key) ? { ...s, visible: true, locked: true } : s)
}

// Abschaltbare Bereiche der Veranstaltung (siehe EventModuleSwitches, Server EventModules). Fehlende Schlüssel nach
// Standard; "lateFees" steht nicht hier, sein Schalter ist form.lateFeeEnabled.
function parseModuleConfig(json: string | null | undefined): Record<string, boolean> {
  const defaults = Object.fromEntries(ALL_EVENT_MODULE_KEYS.filter(k => k !== 'lateFees').map(k => [k, moduleDefault(k)]))
  if (!json) return defaults
  try {
    const stored = JSON.parse(json) as Record<string, boolean>
    return { ...defaults, ...stored }
  } catch { return defaults }
}

type Draft = EventDraft<Partial<Event>, CategoryRow, BookingRow, SectionConfigItem>

// Bearbeitungsstand aus der geladenen Veranstaltung. _key = ID (neue Zeilen bekommen eine eigene, siehe eventDraft.ts).
function toDraft(event: Event): Draft {
  const categories: CategoryRow[] = event.participantCategories?.map(c => ({ id: c.id, _key: c.id, name: c.name, count: c.count, price: c.price, hasOnSitePaymentSurcharge: c.hasOnSitePaymentSurcharge ?? false, onSitePaymentSurchargeAmount: c.onSitePaymentSurchargeAmount, depositAmount: c.depositAmount, infoPrompt: c.infoPrompt, paymentRecipientId: c.paymentRecipientId, payPalRecipientId: c.payPalRecipientId, noBankTransfer: c.noBankTransfer ?? false, noPayPal: c.noPayPal ?? false, lateFeeAmount: c.lateFeeAmount ?? undefined })) ?? []
  // Es gibt kein eigenes Event-Feld für den Zuschlag-Geltungsbereich — die Daten leben
  // ausschließlich pro Kategorie. Beim Laden wird daher rekonstruiert, welche Dropdown-Auswahl
  // zuletzt aktiv war: kein Zuschlag irgendwo, derselbe Zuschlag auf allen Kategorien
  // ("für alle Ticketarten"), oder unterschiedliche/teilweise Zuschläge ("pro Ticketart").
  const anySurcharge = categories.some(c => c.hasOnSitePaymentSurcharge)
  const allSameSurcharge = categories.length > 0 && categories.every(c =>
    c.hasOnSitePaymentSurcharge && c.onSitePaymentSurchargeAmount === categories[0].onSitePaymentSurchargeAmount)
  let selectedCharTypes: string[] = []
  try {
    selectedCharTypes = event.characterTypesJson ? JSON.parse(event.characterTypesJson) as string[] : []
  } catch { selectedCharTypes = [] }
  return {
    form: { ...event, discountRows: toDiscountRows(event.discountOptions as unknown as DiscountOptionEntity[]), priceStageRows: toStageRows(event.priceStagesJson) },
    categories,
    surchargeScope: !anySurcharge ? 'none' : allSameSurcharge ? 'perEvent' : 'perCategory',
    eventSurchargeAmount: allSameSurcharge ? categories[0].onSitePaymentSurchargeAmount : undefined,
    bookings: event.additionalBookings?.map(b => ({ id: b.id, _key: b.id, name: b.name, price: b.price, description: b.description, totalCapacity: b.totalCapacity, isAvailableForSelfService: b.isAvailableForSelfService ?? false, cancellationMode: b.cancellationMode ?? 'AsTicket', cancellationTerms: b.cancellationTerms ?? '' })) ?? [],
    selectedCharTypes,
    pageSections: parseStoredSections(event.pageSectionsJson, DEFAULT_PAGE_SECTIONS),
    formSections: parseStoredSections(event.formSectionsJson, DEFAULT_FORM_SECTIONS),
    requiredFields: parseRequiredFields(event.requiredFormFieldsJson),
    moduleConfig: parseModuleConfig(event.moduleConfigJson),
  }
}

// Daten für PUT /admin/events/{id}
function toPayload(d: Draft) {
  const form = d.form
  const { categories, bookings, surchargeScope, eventSurchargeAmount } = d
  const { discountRows, discountOptions: _loaded, priceStageRows, priceStagesJson: _stagesLoaded, ...formFields } = form
  void _loaded
  void _stagesLoaded
  return {
    ...formFields,
    discountOptions: toDiscountPayload(discountRows ?? [], categories),
    // Preisstufen nur mit der Preisstaffel senden (sonst bleiben sie gespeichert, wie sie sind)
    paymentPolicy: form.paymentPolicy ?? 'Deadline',
    priceStages: form.paymentPolicy === 'Stages' ? toStagePayload(priceStageRows ?? [], categories) : null,
    stageReminderMode: form.stageReminderMode ?? 'Off',
    stageReminderDays: form.stageReminderDays ?? 7,
    startDate: form.startDate,
    endDate: form.endDate,
    hasTime: form.hasTime ?? false,
    isPublished: form.isPublished ?? false,
    minAge: form.minAge ?? 18,
    maxApplicationsPerRegistration: form.maxApplicationsPerRegistration ?? 5,
    characterEditEnabled: form.characterEditEnabled ?? false,
    characterEditUntil: form.characterEditUntil || null,
    vatPercent: form.vatPercent ?? null,
    isSecret: form.isSecret ?? false,
    isInvitationOnly: form.isInvitationOnly ?? false,
    isApplicationEvent: form.isApplicationEvent ?? false,
    hideCapacity: form.hideCapacity ?? false,
    paymentDeadlineMode: form.paymentDeadlineMode ?? 'Days',
    paymentDeadlineDays: form.paymentDeadlineDays ?? null,
    paymentDeadlineDate: form.paymentDeadlineDate ? form.paymentDeadlineDate.slice(0, 10) : null,
    paymentDeadlineAlwaysShowDate: form.paymentDeadlineAlwaysShowDate ?? false,
    lateFeeEnabled: form.lateFeeEnabled ?? false,
    lateFeeTrigger: form.lateFeeTrigger ?? 'AfterDue',
    lateFeePerCategory: form.lateFeePerCategory ?? false,
    lateFeeAmount: form.lateFeeAmount ?? null,
    pageSectionsJson: JSON.stringify(d.pageSections),
    formSectionsJson: JSON.stringify(d.formSections),
    requiredFormFieldsJson: JSON.stringify(d.requiredFields),
    moduleConfigJson: JSON.stringify(d.moduleConfig),
    characterTypesJson: d.selectedCharTypes.length > 0 ? JSON.stringify(d.selectedCharTypes) : null,
    hasDeposit: form.hasDeposit ?? false,
    uniformDepositAmount: form.uniformDepositAmount ?? null,
    checkInCanCreateTickets: form.checkInCanCreateTickets ?? true,
    checkInCanEditTickets: form.checkInCanEditTickets ?? true,
    ticketCodeFormat: form.ticketCodeFormat ?? 'Number',
    ticketCodeInEmail: form.ticketCodeInEmail ?? false,
    // "Kein Barzahlerzuschlag"/"Für alle Ticketarten" sind keine eigene Datenmodell-Ebene
    // — beim Speichern wird der Zuschlag auf jede Kategorie einzeln angehängt bzw. entfernt
    // (siehe CategoryRow-Typ), damit Backend/Check-In unverändert weiterhin nur pro
    // Kategorie rechnen. Bei "Pro Ticketart" stehen die Werte bereits einzeln in `categories`.
    participantCategories:
      surchargeScope === 'none'
        ? categories.map(c => ({ ...c, hasOnSitePaymentSurcharge: false, onSitePaymentSurchargeAmount: undefined }))
      : surchargeScope === 'perEvent'
        ? categories.map(c => ({ ...c, hasOnSitePaymentSurcharge: (eventSurchargeAmount ?? 0) > 0, onSitePaymentSurchargeAmount: eventSurchargeAmount }))
      : categories,
    additionalBookings: bookings,
  }
}

const AUTOSAVE_DELAY_MS = 800

const inputCls = "block w-full px-[0.6rem] py-[0.5rem] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm box-border"
const btnCls = "px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-[0.95rem] font-semibold cursor-pointer"
const deleteBtnCls = "p-[0.4rem] bg-[color:var(--ac-442222,#442222)] text-[color:var(--acf-ff8888,#ff8888)] border border-[color:var(--ac-663333,#663333)] rounded cursor-pointer text-[0.85rem]"
// Fußleiste am Handy: Knöpfe teilen sich die Zeile
const footerBtnMobile = "max-md:flex-1 max-md:px-2 max-md:text-[0.85rem] max-md:whitespace-nowrap"

export default function EventDetailAdminPage() {
  const { t } = useTranslation()
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const roles = useGlobalRoles()
  const access = useEventAccess()
  const perms = useMyPermissions().data
  const isMobile = useIsMobile()
  const canEdit = roles.some(r => ['Admin', 'Editor'].includes(r)) || access.has(id, EventRight.Edit)
  // Zielkonten ändert nur, wer Zahlungsempfänger verwalten darf. Alle anderen sehen, welche gelten; der Server lässt sie stehen.
  const canSetAccounts = !!perms?.isAdmin || !!perms?.canEditPaymentRecipients
  const canShare = roles.includes('Admin') || access.has(id, EventRight.Admin)
  const permissionMatrixEnabled = useFeatureFlag('TicketTypePermissionMatrix')
  const categoryInfoEnabled = useFeatureFlag('ParticipantCategorySpecificInfo')

  const { data: event, isLoading } = useQuery({
    queryKey: ['admin-event', id],
    queryFn: () => apiClient.get<Event>(`/admin/events/${id}`).then(r => r.data),
  })

  const { data: locations } = useQuery({
    queryKey: ['event-location-choices'],
    queryFn: () => apiClient.get<Pick<Location, 'id' | 'name' | 'inactive'>[]>('/admin/events/locations').then(r => r.data),
  })

  const { data: allCharTypes = [] } = useQuery<CharTypeOption[]>({
    queryKey: ['character-type-options-admin'],
    queryFn: () => apiClient.get<CharTypeOption[]>('/character-type-options/admin').then(r => r.data),
  })

  const [form, setForm] = useState<Partial<Event>>({})
  const [categories, setCategories] = useState<CategoryRow[]>([])
  const [surchargeScope, setSurchargeScope] = useState<SurchargeScope>('none')
  const [eventSurchargeAmount, setEventSurchargeAmount] = useState<number | undefined>(undefined)
  const [bookings, setBookings] = useState<BookingRow[]>([])
  const [selectedCharTypes, setSelectedCharTypes] = useState<string[]>([])
  const [agbPickerOpen, setAgbPickerOpen] = useState(false)
  const [permModalCatId, setPermModalCatId] = useState<string | null>(null)
  const [permModalCatName, setPermModalCatName] = useState('')

  // Content blocks state
  const [contents, setContents] = useState<ContentBlock[]>([])
  const [expandedContentId, setExpandedContentId] = useState<string | null>(null)
  const [editingContent, setEditingContent] = useState<Record<string, { title: string; titleEn: string; body: string; bodyEn: string; isPublished: boolean }>>({})
  const [contentSaved, setContentSaved] = useState<string | null>(null)

  // Invitation state
  const [invitations, setInvitations] = useState<EventInvitation[]>([])
  const [invEmailInput, setInvEmailInput] = useState('')
  const [invCustomMessage, setInvCustomMessage] = useState('')
  const [invSendResult, setInvSendResult] = useState<string | null>(null)
  const [invSendError, setInvSendError] = useState<string | null>(null)
  const invEmailRef = useRef<HTMLTextAreaElement>(null)

  // Registration fields state
  const [regFields, setRegFields] = useState<RegistrationField[]>([])
  const [editingField, setEditingField] = useState<FieldDraft | null>(null)
  const [fieldSaved, setFieldSaved] = useState(false)

  // Section config state
  const [pageSections, setPageSections] = useState<SectionConfigItem[]>(DEFAULT_PAGE_SECTIONS)
  const [formSections, setFormSections] = useState<SectionConfigItem[]>(DEFAULT_FORM_SECTIONS)
  const [requiredFields, setRequiredFields] = useState<string[]>(DEFAULT_REQUIRED_FIELDS)
  const [moduleConfig, setModuleConfig] = useState<Record<string, boolean>>(() => parseModuleConfig(null))

  const { data: paymentRecipientsData } = useQuery({
    queryKey: ['payment-recipients'],
    queryFn: () => apiClient.get<{ recipients: { id: string; name: string }[] }>('/payment-recipients').then(r => r.data),
    enabled: canSetAccounts,
  })
  const paymentRecipientOptions = paymentRecipientsData?.recipients ?? []
  const { data: payPalRecipientOptions = [] } = useQuery({
    queryKey: ['paypal-recipients'],
    queryFn: () => apiClient.get<{ id: string; name: string; payPalMeName: string }[]>('/paypal-recipients').then(r => r.data),
    enabled: canSetAccounts,
  })

  // ── Automatisch speichern ─────────────────────────────────────────────────
  // Stand beim Öffnen (für "Zurücksetzen"), zuletzt gespeicherter Stand und die gespeicherten Stände davor (für "Rückgängig machen")
  const openedRef = useRef<Draft | null>(null)
  const savedRef = useRef<Draft | null>(null)
  const [history, setHistory] = useState<Draft[]>([])
  const [saveStatus, setSaveStatus] = useState<{ kind: 'idle' | 'saved' | 'error'; at?: Date; error?: string }>({ kind: 'idle' })
  const [saving, setSaving] = useState(false)
  const savingRef = useRef(false)
  // Kam die Änderung von "Rückgängig machen"/"Zurücksetzen", wandert der alte Stand nicht in den Verlauf
  const skipHistoryRef = useRef(false)
  // Stand, dessen Speichern scheiterte: nicht endlos wiederholen, erst nach der nächsten Änderung
  const failedJsonRef = useRef<string | null>(null)
  const lastSavedAtRef = useRef<Date | undefined>(undefined)
  const [retry, setRetry] = useState(0)

  const draft: Draft = useMemo(() => ({ form, categories, surchargeScope, eventSurchargeAmount, bookings, selectedCharTypes, pageSections, formSections, requiredFields, moduleConfig }),
    [form, categories, surchargeScope, eventSurchargeAmount, bookings, selectedCharTypes, pageSections, formSections, requiredFields, moduleConfig])
  const draftJson = useMemo(() => JSON.stringify(draft), [draft])
  const draftRef = useRef(draft)
  draftRef.current = draft

  const applyDraft = (d: Draft) => {
    setForm(d.form)
    setCategories(d.categories)
    setSurchargeScope(d.surchargeScope as SurchargeScope)
    setEventSurchargeAmount(d.eventSurchargeAmount)
    setBookings(d.bookings)
    setSelectedCharTypes(d.selectedCharTypes)
    setPageSections(d.pageSections)
    setFormSections(d.formSections)
    setRequiredFields(d.requiredFields)
    setModuleConfig(d.moduleConfig)
  }

  // Inhaltsblöcke, Einladungen und eigene Felder speichern sich selbst und dürfen bei jedem Neuladen übernommen werden.
  // Der Bearbeitungsstand nur beim ersten Laden je Veranstaltung — sonst überschriebe ein Neuladen, was inzwischen getippt wurde.
  const openedIdRef = useRef<string | null>(null)
  useEffect(() => {
    if (!event) return
    const loaded = (event.contents ?? []) as ContentBlock[]
    setContents([...loaded].sort((a, b) => a.sortOrder - b.sortOrder))
    setInvitations((event as Event & { invitations?: EventInvitation[] }).invitations ?? [])
    setRegFields((event.registrationFields ?? []).slice().sort((a, b) => a.sortOrder - b.sortOrder))
    if (openedIdRef.current === event.id) return
    openedIdRef.current = event.id
    const d = toDraft(event)
    openedRef.current = d
    savedRef.current = d
    setHistory([])
    setSaveStatus({ kind: 'idle' })
    applyDraft(d)
  }, [event])

  const saveNow = async () => {
    const sent = draftRef.current
    const before = savedRef.current
    if (savingRef.current || !before || JSON.stringify(sent) === JSON.stringify(before)) return
    savingRef.current = true
    setSaving(true)
    const fromHistory = skipHistoryRef.current
    skipHistoryRef.current = false
    try {
      const res = await apiClient.put<{ categoryIds?: string[]; bookingIds?: string[]; discountOptionIds?: string[] }>(`/admin/events/${id}`, toPayload(sent))
      // Neue Ticketarten/Zusatzbuchungen bekommen ihre ID, damit das nächste Speichern sie nicht noch einmal anlegt
      const catIds = new Map<string, string>()
      sent.categories.forEach((c, i) => { const v = res.data?.categoryIds?.[i]; if (c._key && v) catIds.set(c._key, v) })
      const bookingIds = new Map<string, string>()
      sent.bookings.forEach((b, i) => { const v = res.data?.bookingIds?.[i]; if (b._key && v) bookingIds.set(b._key, v) })
      const discountIds = new Map<string, string>()
      sent.form.discountRows?.forEach((r, i) => { const v = res.data?.discountOptionIds?.[i]; if (v) discountIds.set(r._key, v) })
      const patchForm = (f: Partial<Event>): Partial<Event> => f.discountRows
        ? { ...f, discountRows: f.discountRows.map(r => { const v = discountIds.get(r._key); return v && v !== r.id ? { ...r, id: v } : r }) }
        : f
      const patch = (d: Draft): Draft => ({ ...d, form: patchForm(d.form), categories: withIds(d.categories, catIds), bookings: withIds(d.bookings, bookingIds) })
      savedRef.current = patch(sent)
      if (openedRef.current) openedRef.current = patch(openedRef.current)
      setHistory(h => fromHistory ? h.map(patch) : [...h.map(patch), patch(before)])
      setCategories(c => withIds(c, catIds))
      setBookings(b => withIds(b, bookingIds))
      if (discountIds.size > 0) setForm(patchForm)
      failedJsonRef.current = null
      lastSavedAtRef.current = new Date()
      setSaveStatus({ kind: 'saved', at: lastSavedAtRef.current })
      qc.invalidateQueries({ queryKey: ['admin-events'] })
      // Die eigenen Rechte hängen an Ticketarten und Adresse der Veranstaltung
      if (sent.categories.some(c => !c.id) || sent.form.slug !== before.form.slug) qc.invalidateQueries({ queryKey: ['my-permissions'] })
    } catch (err) {
      failedJsonRef.current = JSON.stringify(sent)
      if (fromHistory) skipHistoryRef.current = true
      setSaveStatus({ kind: 'error', error: (err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.eventDetail.saveFailed') })
    } finally {
      savingRef.current = false
      setSaving(false)
      // Was während des Speicherns geändert wurde, gleich hinterher speichern
      setRetry(n => n + 1)
    }
  }

  const savedJson = savedRef.current ? JSON.stringify(savedRef.current) : draftJson
  const dirty = draftJson !== savedJson
  useEffect(() => {
    if (!canEdit || !dirty || savingRef.current || draftJson === failedJsonRef.current) return
    const timer = setTimeout(() => { void saveNow() }, AUTOSAVE_DELAY_MS)
    return () => clearTimeout(timer)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [draftJson, retry, canEdit, dirty])

  // Nicht gespeicherte Änderungen: beim Verlassen der Seite warnen
  useEffect(() => {
    if (!dirty && !saving) return
    const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = '' }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [dirty, saving])

  // Erst eine noch nicht gespeicherte Änderung zurücknehmen (z.B. eine, die der Server ablehnte), danach den Verlauf
  const undo = () => {
    if (dirty && savedRef.current) {
      failedJsonRef.current = null
      setSaveStatus(lastSavedAtRef.current ? { kind: 'saved', at: lastSavedAtRef.current } : { kind: 'idle' })
      applyDraft(savedRef.current)
      return
    }
    const prev = history[history.length - 1]
    if (!prev) return
    skipHistoryRef.current = true
    setHistory(h => h.slice(0, -1))
    applyDraft(prev)
  }
  const canUndo = (dirty && !!savedRef.current) || history.length > 0
  const resetToOpened = () => {
    if (!openedRef.current || !confirm(t('admin.eventDetail.autosave.resetConfirm'))) return
    skipHistoryRef.current = true
    setHistory([])
    applyDraft(openedRef.current)
  }
  const undoTarget = dirty && savedRef.current ? savedRef.current : history[history.length - 1]
  const lastChange = useMemo(() => undoTarget ? describeChange(undoTarget, draft, t) : [],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [history, draftJson, savedJson, t])
  const atOpened = openedRef.current ? draftJson === JSON.stringify(openedRef.current) : true
  const statusText = saveStatus.kind === 'error' && draftJson === failedJsonRef.current
    ? t('admin.eventDetail.autosave.failed', { error: saveStatus.error })
    : saving || dirty ? t('admin.eventDetail.autosave.saving')
    : saveStatus.kind === 'saved' && saveStatus.at
      ? t('admin.eventDetail.autosave.savedAt', { time: saveStatus.at.toLocaleTimeString(uiLocale(), { hour: '2-digit', minute: '2-digit' }) })
    : t('admin.eventDetail.autosave.hint')

  const addContentMutation = useMutation({
    mutationFn: () => apiClient.post<ContentBlock>(`/admin/events/${id}/contents`, { title: t('admin.eventDetail.newContentTitle'), body: '', isPublished: true }).then(r => r.data),
    onSuccess: (block) => {
      setContents(prev => [...prev, block])
      setExpandedContentId(block.id)
      setEditingContent(prev => ({ ...prev, [block.id]: { title: block.title, titleEn: block.titleEn ?? '', body: block.body, bodyEn: block.bodyEn ?? '', isPublished: block.isPublished } }))
    },
  })

  const saveContentMutation = useMutation({
    mutationFn: ({ contentId, data }: { contentId: string; data: { title: string; titleEn: string; body: string; bodyEn: string; isPublished: boolean } }) =>
      apiClient.put(`/admin/events/${id}/contents/${contentId}`, data),
    onSuccess: (_, { contentId, data }) => {
      setContents(prev => prev.map(c => c.id === contentId ? { ...c, ...data } : c))
      setContentSaved(contentId)
      setTimeout(() => setContentSaved(null), 2000)
    },
  })

  // Anzeige der Inhaltsbereiche umschalten (● in ihrer Liste und der Schalter bei den Abschnitten)
  const toggleContent = (contentId: string) => {
    const block = contents.find(c => c.id === contentId)
    if (!block) return
    const next = {
      ...(editingContent[contentId] ?? { title: block.title, titleEn: block.titleEn ?? '', body: block.body, bodyEn: block.bodyEn ?? '' }),
      isPublished: !block.isPublished,
    }
    setEditingContent(prev => ({ ...prev, [contentId]: next }))
    saveContentMutation.mutate({ contentId, data: next })
  }
  // Abschnitte samt Inhaltsbereichen, beide Listen in der Reihenfolge der Veranstaltungsseite
  const orderedPageSections = withContents(pageSections, contents)
  const orderedContents = orderedPageSections.flatMap(s => contents.filter(c => c.id === contentIdOf(s.key)))

  const deleteContentMutation = useMutation({
    mutationFn: (contentId: string) => apiClient.delete(`/admin/events/${id}/contents/${contentId}`),
    onSuccess: (_, contentId) => {
      setContents(prev => prev.filter(c => c.id !== contentId))
      setExpandedContentId(prev => prev === contentId ? null : prev)
    },
  })

  // Invitation mutations
  const addInvitationsMutation = useMutation({
    mutationFn: (emails: string[]) => apiClient.post(`/admin/events/${id}/invitations`, { emails }).then(r => r.data as { added: number; skipped: number }),
    onSuccess: (result) => {
      setInvEmailInput('')
      apiClient.get<EventInvitation[]>(`/admin/events/${id}/invitations`).then(r => setInvitations(r.data))
      setInvSendResult(
        t('admin.eventDetail.addedResult', { count: result.added }) +
        (result.skipped ? t('admin.eventDetail.alreadyExistsSuffix', { count: result.skipped }) : '')
      )
      setTimeout(() => setInvSendResult(null), 4000)
    },
  })

  const deleteInvitationMutation = useMutation({
    mutationFn: (invId: string) => apiClient.delete(`/admin/events/${id}/invitations/${invId}`),
    onSuccess: (_, invId) => setInvitations(prev => prev.filter(i => i.id !== invId)),
  })

  const sendInvitationsMutation = useMutation({
    mutationFn: ({ onlyUnsent, ids }: { onlyUnsent: boolean; ids?: string[] }) =>
      apiClient.post(`/admin/events/${id}/invitations/send`, {
        onlyUnsent,
        customMessage: invCustomMessage || null,
        invitationIds: ids ?? null,
      }).then(r => r.data as { sent: number; failed: number; error: string | null }),
    onMutate: () => setInvSendError(null),
    onSuccess: (result) => {
      if (result.failed > 0) setInvSendError(t('admin.eventDetail.invitationsFailed', { count: result.failed, error: result.error }))
      if (result.failed > 0 && result.sent === 0) return
      setInvSendResult(t('admin.eventDetail.sentCount', { count: result.sent }))
      setTimeout(() => setInvSendResult(null), 4000)
    },
    onError: () => setInvSendError(t('admin.eventDetail.invitationsSendError')),
    // Auch nach einem Abbruch: Was raus ist, steht in der Liste
    onSettled: () => apiClient.get<EventInvitation[]>(`/admin/events/${id}/invitations`).then(r => setInvitations(r.data)).catch(() => {}),
  })

  // Registration field mutations
  const addFieldMutation = useMutation({
    mutationFn: (draft: Omit<FieldDraft, 'id'>) => apiClient.post<RegistrationField>(`/admin/events/${id}/fields`, draft).then(r => r.data),
    onSuccess: (field) => {
      setRegFields(prev => [...prev, field])
      setEditingField(null)
    },
  })

  const saveFieldMutation = useMutation({
    mutationFn: ({ fieldId, draft }: { fieldId: string; draft: Omit<FieldDraft, 'id'> }) =>
      apiClient.put(`/admin/events/${id}/fields/${fieldId}`, draft),
    onSuccess: (_, { fieldId, draft }) => {
      setRegFields(prev => prev.map(f => f.id === fieldId ? { ...f, ...draft } : f))
      setEditingField(null)
      setFieldSaved(true)
      setTimeout(() => setFieldSaved(false), 2000)
    },
  })

  const deleteFieldMutation = useMutation({
    mutationFn: (fieldId: string) => apiClient.delete(`/admin/events/${id}/fields/${fieldId}`),
    onSuccess: (_, fieldId) => setRegFields(prev => prev.filter(f => f.id !== fieldId)),
  })

  const reorderFieldsMutation = useMutation({
    mutationFn: (orderedIds: string[]) => apiClient.patch(`/admin/events/${id}/fields/reorder`, orderedIds),
  })

  const moveField = useCallback((index: number, dir: -1 | 1) => {
    setRegFields(prev => {
      const next = [...prev]
      const target = index + dir
      if (target < 0 || target >= next.length) return prev;
      [next[index], next[target]] = [next[target], next[index]]
      reorderFieldsMutation.mutate(next.map(f => f.id))
      return next
    })
  }, [reorderFieldsMutation])

  if (isLoading) return <div className="p-8">{t('admin.common.loading')}</div>
  if (!event) return <div className="p-8">{t('admin.eventDetail.notFound')}</div>

  const set = (field: keyof Event, value: unknown) => setForm(f => ({ ...f, [field]: value }))
  const toggleModule = (key: string) => setModuleConfig(m => ({ ...m, [key]: !m[key] }))
  const mod = (key: string) => moduleConfig[key] ?? moduleDefault(key)
  // Konfiguration oben: Spätzahlerzuschlag ist das Feld der Veranstaltung, alles andere moduleConfig
  const moduleValues = { ...moduleConfig, lateFees: form.lateFeeEnabled ?? false }
  const setModule = (key: string, on: boolean) => key === 'lateFees'
    ? set('lateFeeEnabled', on)
    : setModuleConfig(m => ({ ...m, [key]: on }))
  const text = (...values: (string | null | undefined)[]) => values.some(v => !!v?.trim())
  // Hat ein Bereich schon Einträge? Dann fragt das Abschalten nach (die Daten bleiben gespeichert)
  const moduleHasData = (key: string): boolean => {
    switch (key) {
      case 'targetAudience': return text(form.targetAudience, form.targetAudienceEn)
      case 'paymentRecipients': return !!form.paymentRecipientId || categories.some(c => c.paymentRecipientId || c.payPalRecipientId)
      case 'paymentDeadline': return form.paymentDeadlineDays != null || !!form.paymentDeadlineDate
      case 'discounts': return (form.discountRows?.length ?? 0) > 0
      case 'lateFees': return (form.lateFeeAmount ?? 0) > 0 || categories.some(c => (c.lateFeeAmount ?? 0) > 0)
      case 'cancellation': return !!form.cancellationPolicyJson
      case 'vatPercent': return (form.vatPercent ?? 0) > 0
      case 'checkIn': return !!form.hasDeposit || (form.ticketCodeFormat ?? 'Number') !== 'Number'
      case 'cashSurcharge': return surchargeScope !== 'none'
      case 'accommodation': return text(form.accommodation, form.accommodationEn)
      case 'additionalBookings': return bookings.length > 0
      case 'characterTypes': return selectedCharTypes.length > 0
      case 'cateringTavern': return text(form.catering, form.cateringEn, form.tavern, form.tavernEn)
      case 'notices': return text(form.note, form.noteEn, form.registrationInfo, form.registrationInfoEn)
      case 'additionalContent': return contents.length > 0
      default: return false
    }
  }

  const addCategory = () => setCategories(c => [...c, { _key: newKey(), name: '', count: undefined, price: undefined }])
  const updateCategory = (i: number, field: keyof CategoryRow, value: unknown) =>
    setCategories(c => c.map((r, idx) => idx === i ? { ...r, [field]: value } : r))
  const updateCategorySurcharge = (i: number, amount: number | undefined) =>
    setCategories(c => c.map((r, idx) => idx === i ? { ...r, onSitePaymentSurchargeAmount: amount, hasOnSitePaymentSurcharge: (amount ?? 0) > 0 } : r))
  const updateCategoryDeposit = (i: number, amount: number | undefined) =>
    setCategories(c => c.map((r, idx) => idx === i ? { ...r, depositAmount: amount } : r))
  const removeCategory = (i: number) => setCategories(c => c.filter((_, idx) => idx !== i))

  const addBooking = () => setBookings(b => [...b, { _key: newKey(), name: '', price: undefined, description: undefined, cancellationMode: 'AsTicket', cancellationTerms: '' }])
  const updateBooking = (i: number, field: keyof BookingRow, value: unknown) =>
    setBookings(b => b.map((r, idx) => idx === i ? { ...r, [field]: value } : r))
  const removeBooking = (i: number) => setBookings(b => b.filter((_, idx) => idx !== i))

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/events" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.eventDetail.backToEvents')}</Link>
      <div className="flex flex-wrap justify-between items-center gap-3 my-4 mb-8">
        <h1 className="text-[1.5rem]">{event.title}</h1>
        <div className="flex gap-3 items-center">
          {!canEdit && (
            <span style={{ fontSize: '0.78rem', color: 'var(--acf-888888,#888888)', background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 6, padding: '0.2rem 0.7rem' }}>
              {t('admin.eventDetail.readOnly')}
            </span>
          )}
          <Link to={`/events/${event.slug}`} target="_blank"
            className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] no-underline inline-flex items-center`}>
            {t('admin.eventDetail.preview')}
          </Link>
        </div>
      </div>

      <Section title={t('admin.eventDetail.baseDataTitle')}>
        <Row label={t('admin.eventDetail.titleField')}>
          <LocalizedField de={form.title ?? ''} en={form.titleEn ?? ''}
            onDeChange={v => set('title', v)} onEnChange={v => set('titleEn', v)}
            renderInput={(value, onChange) => (
              <input value={value} onChange={e => onChange(e.target.value)} className={inputCls} disabled={!canEdit} />
            )} />
        </Row>
        <Row label={t('admin.eventDetail.slugField')}>
          <input value={form.slug ?? ''} onChange={e => set('slug', e.target.value)}
            className={inputCls} disabled={!canEdit} />
          <p className="text-[0.78rem] text-[color:var(--acf-888888,#888888)] mt-1">{t('admin.eventDetail.slugHint')}</p>
        </Row>
        <Row label={t('admin.eventDetail.subtitle')}>
          <LocalizedField de={form.subtitle ?? ''} en={form.subtitleEn ?? ''}
            onDeChange={v => set('subtitle', v)} onEnChange={v => set('subtitleEn', v)}
            renderInput={(value, onChange) => (
              <input value={value} onChange={e => onChange(e.target.value)} className={inputCls} disabled={!canEdit} />
            )} />
        </Row>
        <Row label={t('admin.eventDetail.heroImage')}>
          <HeroImageField label="" ariaLabel={t('admin.eventDetail.heroImage')} relativeOffset hint={t('admin.eventDetail.heroImageHint')} disabled={!canEdit}
            value={form.heroImageUrl ?? ''} onChange={url => set('heroImageUrl', url || null)}
            offsetY={form.heroImageOffsetY ?? 0} onOffsetChange={offset => set('heroImageOffsetY', offset)} />
        </Row>
        <Row label={t('admin.eventDetail.description')}>
          <LocalizedField multiline de={form.description ?? ''} en={form.descriptionEn ?? ''}
            onDeChange={v => set('description', v)} onEnChange={v => set('descriptionEn', v)}
            renderInput={(value, onChange) => (
              <textarea value={value} onChange={e => onChange(e.target.value)}
                className={`${inputCls} min-h-[80px] resize-y`} disabled={!canEdit} />
            )} />
        </Row>
        <Row label={t('admin.eventDetail.showTime')}>
          <label className="flex items-center gap-2 cursor-pointer">
            <input type="checkbox" checked={form.hasTime ?? false}
              onChange={e => set('hasTime', e.target.checked)} disabled={!canEdit} />
            <span>{t('admin.eventDetail.addTime')}</span>
          </label>
        </Row>
        <Row label={t('admin.eventDetail.start')}>
          <input type={form.hasTime ? 'datetime-local' : 'date'}
            value={form.startDate ? form.startDate.slice(0, form.hasTime ? 16 : 10) : ''}
            onChange={e => set('startDate', e.target.value)} className={inputCls} disabled={!canEdit} />
        </Row>
        <Row label={t('admin.eventDetail.end')}>
          <input type={form.hasTime ? 'datetime-local' : 'date'}
            value={form.endDate ? form.endDate.slice(0, form.hasTime ? 16 : 10) : ''}
            onChange={e => set('endDate', e.target.value)} className={inputCls} disabled={!canEdit} />
        </Row>
        <Row label={t('admin.eventDetail.published')}>
          <label className="flex items-center gap-2 cursor-pointer">
            <input type="checkbox" checked={form.isPublished ?? false}
              onChange={e => set('isPublished', e.target.checked)} disabled={!canEdit} />
            <span>{t('admin.eventDetail.visibleToVisitors')}</span>
          </label>
        </Row>
      </Section>

      <Section title={t('admin.eventDetail.configTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-4">
          {t('admin.eventDetail.configHint')}
        </p>
        <div className="flex flex-col gap-1">
          <label className={`flex max-md:flex-wrap max-md:gap-y-0 items-center gap-3 px-3 py-2 rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)] ${canEdit ? 'cursor-pointer' : 'opacity-60'}`}>
            <input type="checkbox" checked={form.isSecret ?? false}
              onChange={e => set('isSecret', e.target.checked)} disabled={!canEdit} />
            <span className="flex-1 text-[0.88rem] text-[color:var(--acf-cccccc,#cccccc)]">{t('admin.eventDetail.secretEvent')}</span>
            <span className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] max-md:basis-full max-md:pl-7">{t('admin.eventDetail.secretEventHint')}</span>
          </label>
          <label className={`flex max-md:flex-wrap max-md:gap-y-0 items-center gap-3 px-3 py-2 rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)] ${canEdit ? 'cursor-pointer' : 'opacity-60'}`}>
            <input type="checkbox" checked={form.isInvitationOnly ?? false}
              onChange={e => set('isInvitationOnly', e.target.checked)} disabled={!canEdit} />
            <span className="flex-1 text-[0.88rem] text-[color:var(--acf-cccccc,#cccccc)]">{t('admin.eventDetail.invitationOnly')}</span>
            <span className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] max-md:basis-full max-md:pl-7">{t('admin.eventDetail.invitationOnlyHint')}</span>
          </label>
          <label className={`flex max-md:flex-wrap max-md:gap-y-0 items-center gap-3 px-3 py-2 rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)] ${canEdit ? 'cursor-pointer' : 'opacity-60'}`}>
            <input type="checkbox" checked={form.isApplicationEvent ?? false} data-testid="application-event"
              onChange={e => set('isApplicationEvent', e.target.checked)} disabled={!canEdit} />
            <span className="flex-1 text-[0.88rem] text-[color:var(--acf-cccccc,#cccccc)]">{t('admin.eventDetail.applicationEvent')}</span>
            <span className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] max-md:basis-full max-md:pl-7">{t('admin.eventDetail.applicationEventHint')}</span>
          </label>

        </div>
        <p className="text-[0.78rem] text-[color:var(--acf-888888,#888888)] font-semibold uppercase tracking-wide mt-5 mb-1">{t('admin.eventModules.title')}</p>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-3">{t('admin.eventModules.hint')}</p>
        <EventModuleSwitches look="editor" values={moduleValues} onChange={setModule} disabled={!canEdit} hasData={moduleHasData}
          locked={canSetAccounts ? [] : ['paymentRecipients']} />
      </Section>

      <Section title={t('admin.eventDetail.locationTitle')}>
        <Row label={t('admin.eventDetail.location')}>
          <select value={form.locationId ?? ''} onChange={e => set('locationId', e.target.value || undefined)}
            className={inputCls} disabled={!canEdit}>
            <option value="">{t('admin.eventDetail.noneOption')}</option>
            {/* Inaktive nur, wenn sie hier schon gewählt sind */}
            {locations?.filter(l => !l.inactive || l.id === form.locationId).map(l => (
              <option key={l.id} value={l.id}>{l.name}{l.inactive ? ` (${t('admin.locations.inactiveBadge')})` : ''}</option>
            ))}
          </select>
        </Row>
        {/* Zusatzinfo eingeklappt — die meisten Events brauchen sie nicht; ausgefüllt zeigt die Zeile einen Haken */}
        <details className="mt-1" data-location-notes>
          <summary className="cursor-pointer select-none text-[0.88rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] py-1">
            {t('admin.eventDetail.locationExtraInfo')}
            {(form.locationNotes || form.locationNotesEn) && <span className="ml-2 text-[color:var(--acf-66cc66,#66cc66)]">✓</span>}
          </summary>
          <div className="mt-2">
            <LocalizedField multiline de={form.locationNotes ?? ''} en={form.locationNotesEn ?? ''}
              onDeChange={v => set('locationNotes', v)} onEnChange={v => set('locationNotesEn', v)}
              renderInput={(value, onChange, lang) => (
                <textarea value={value} onChange={e => onChange(e.target.value)}
                  placeholder={lang === 'de' ? t('admin.eventDetail.locationExtraInfoPlaceholder') : undefined}
                  className={`${inputCls} min-h-[80px] resize-y`} disabled={!canEdit} />
              )} />
          </div>
        </details>
      </Section>

      <Section title={t('admin.eventDetail.dimensionsTitle')}>
        <Row label={t('admin.eventDetail.participantCategories')}>
          <div>
            {categories.map((c, i) => (
              // Handy: Karte je Kategorie, Name/Anzahl/Löschen oben, Berechtigungen und Info darunter
              <div key={i} className="grid items-start gap-2 mb-2 max-md:p-3 max-md:rounded max-md:border max-md:border-[color:var(--ac-2a2a2a,#2a2a2a)] max-md:bg-[color:var(--ac-151515,#151515)]"
                style={{ gridTemplateColumns: isMobile ? `minmax(0,1fr) 76px${canEdit ? ' 40px' : ''}` : `280px 90px auto${canEdit ? ' 32px' : ''}` }}>
                <div className="min-w-0">
                  <Translatable source={c.name} inputClassName={inputCls} disabled={!canEdit}>
                    <input placeholder={t('admin.eventDetail.categoryNamePlaceholder')} value={c.name}
                      onChange={e => updateCategory(i, 'name', e.target.value)} className={inputCls} disabled={!canEdit} />
                  </Translatable>
                </div>
                <input type="number" min={0} step={1} onKeyDown={blockMinus} placeholder={t('admin.eventDetail.countPlaceholder')} value={c.count ?? ''}
                  onChange={e => updateCategory(i, 'count', nonNegative(e.target.value))} className={inputCls} disabled={!canEdit} />
                {c.id && permissionMatrixEnabled && roles.includes('Admin') ? (
                  <button
                    onClick={() => { setPermModalCatId(c.id!); setPermModalCatName(c.name) }}
                    className="px-2 py-[0.4rem] bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-aaaaaa,#aaaaaa)] border border-[color:var(--ac-444444,#444444)] rounded cursor-pointer text-[0.78rem] whitespace-nowrap max-md:order-1 max-md:col-span-full max-md:justify-self-start max-md:px-3 max-md:py-2">
                    {t('admin.eventDetail.permissions')}
                  </button>
                ) : (
                  <span className="max-md:hidden" />
                )}
                {canEdit && <button onClick={() => removeCategory(i)} className={deleteBtnCls}>✕</button>}
                {categoryInfoEnabled && (
                  <div className="col-span-full flex items-start gap-2 mt-1 mb-1 max-md:order-2 max-md:my-0">
                    <span className="text-[0.8rem] text-[color:var(--acf-999999,#999999)] pt-[0.55rem]">{t('admin.eventDetail.infoLabel')}</span>
                    <div className="max-md:flex-1 max-md:min-w-0" style={isMobile ? undefined : { width: 260 }}>
                      <Translatable source={c.infoPrompt} inputClassName={inputCls} disabled={!canEdit}>
                        <input placeholder={t('admin.eventDetail.infoPlaceholder')} value={c.infoPrompt ?? ''}
                          onChange={e => updateCategory(i, 'infoPrompt', e.target.value || undefined)}
                          className={inputCls} disabled={!canEdit} />
                      </Translatable>
                    </div>
                  </div>
                )}
              </div>
            ))}
            {canEdit && <button onClick={addCategory} className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.85rem]`}>+ {t('admin.eventDetail.addCategory')}</button>}
          </div>
        </Row>
        {mod('vatPercent') && (
          <Row label={t('admin.eventDetail.vat')}>
            <div className="flex flex-wrap items-center gap-2">
              <div className="relative w-[120px]">
                <input
                  type="number" min={0} max={100} step={0.01}
                  placeholder="0"
                  value={form.vatPercent ?? ''}
                  onChange={e => set('vatPercent', e.target.value ? +e.target.value : null)}
                  className={`${inputCls} w-full`} style={{ paddingRight: '1.4rem' }} disabled={!canEdit}
                />
                <span className="absolute right-2 top-1/2 -translate-y-1/2 text-[0.8rem] text-[color:var(--acf-555555,#555555)] pointer-events-none select-none">%</span>
              </div>
              <span className="text-[0.8rem] text-[color:var(--acf-666666,#666666)]">{t('admin.eventDetail.vatHint')}</span>
            </div>
          </Row>
        )}
        {mod('targetAudience') && (
        <Row label={t('admin.eventDetail.targetAudience')}>
          <LocalizedField de={form.targetAudience ?? ''} en={form.targetAudienceEn ?? ''}
            onDeChange={v => set('targetAudience', v)} onEnChange={v => set('targetAudienceEn', v)}
            renderInput={(value, onChange) => (
              <input value={value} onChange={e => onChange(e.target.value)} className={inputCls} disabled={!canEdit} />
            )} />
        </Row>
        )}
        {mod('minAge') && (
        <Row label={t('admin.eventDetail.minAge')}>
          <select value={form.minAge ?? 18} onChange={e => set('minAge', +e.target.value)} className={`${inputCls} w-[120px]`} disabled={!canEdit}>
            {[0, 6, 12, 14, 16, 18, 21].map(a => <option key={a} value={a}>{a === 0 ? t('admin.eventDetail.noLimit') : `${a}+`}</option>)}
          </select>
        </Row>
        )}
        <Row label={t('admin.eventDetail.showFreeSlots')}>
          <input type="checkbox" checked={form.showFreeSlots ?? false}
            onChange={e => set('showFreeSlots', e.target.checked)} disabled={!canEdit} />
        </Row>
        <Row label={t('admin.eventDetail.waitlistWhenFull')}>
          <label className={`flex items-start gap-2 ${canEdit ? 'cursor-pointer' : 'opacity-60'}`}>
            <input type="checkbox" className="mt-[3px]" checked={moduleConfig.waitlistWhenFull ?? false}
              onChange={() => toggleModule('waitlistWhenFull')} disabled={!canEdit} />
            <span className="text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)]">
              {t('admin.eventDetail.waitlistWhenFullLabel')}
              <span className="block text-[0.78rem] text-[color:var(--acf-777777,#777777)]">{t('admin.eventDetail.waitlistWhenFullHint')}</span>
            </span>
          </label>
        </Row>
        <Row label={t('admin.eventDetail.hideCapacity')}>
          <input type="checkbox" checked={form.hideCapacity ?? false}
            onChange={e => set('hideCapacity', e.target.checked)} disabled={!canEdit} />
        </Row>
      </Section>

      <Section title={t('admin.paymentsConfig.title')}>
        <PaymentsSection
          form={form}
          setForm={setForm}
          categories={categories}
          updateCategory={(i, field, value) => updateCategory(i, field as keyof CategoryRow, value)}
          canEdit={canEdit}
          canSetAccounts={canSetAccounts}
          perCategoryRecipients={moduleConfig.perCategoryPaymentRecipients ?? false}
          setPerCategoryRecipients={v => setModuleConfig(m => ({ ...m, perCategoryPaymentRecipients: v }))}
          show={{ recipients: mod('paymentRecipients'), deadline: mod('paymentDeadline'), discounts: mod('discounts'), lateFee: form.lateFeeEnabled ?? false }}
          recipients={paymentRecipientOptions}
          payPalRecipients={payPalRecipientOptions}
        />
      </Section>

      {mod('cancellation') && (
      <Section title={t('admin.cancellationPolicy.eventTitle')}>
        <EventCancellationSection value={form.cancellationPolicyJson ?? null} canEdit={canEdit}
          eventStart={form.startDate} eventHasTime={form.hasTime ?? false}
          onChange={json => set('cancellationPolicyJson', json)} />
      </Section>
      )}

      {mod('checkIn') && (
        <Section title={t('admin.eventDetail.checkIn')}>
          <CheckInSection
            form={form}
            setForm={setForm}
            categories={categories}
            canEdit={canEdit}
            showSurcharge={mod('cashSurcharge')}
            surchargeScope={surchargeScope}
            setSurchargeScope={setSurchargeScope}
            eventSurchargeAmount={eventSurchargeAmount}
            setEventSurchargeAmount={setEventSurchargeAmount}
            updateCategorySurcharge={updateCategorySurcharge}
            updateCategoryDeposit={updateCategoryDeposit}
          />
        </Section>
      )}

      {mod('accommodation') && (
      <Section title={t('admin.eventDetail.accommodationTitle')}>
        <LocalizedField multiline de={form.accommodation ?? ''} en={form.accommodationEn ?? ''}
          onDeChange={v => set('accommodation', v)} onEnChange={v => set('accommodationEn', v)}
          renderInput={(value, onChange, lang) => (
            <textarea value={value} onChange={e => onChange(e.target.value)}
              placeholder={lang === 'de' ? t('admin.eventDetail.accommodationPlaceholder') : undefined}
              className={`${inputCls} min-h-[100px] resize-y`} disabled={!canEdit} />
          )} />
      </Section>
      )}

      {mod('additionalBookings') && (
      <Section title={t('admin.eventDetail.additionalBookingsTitle')}>
        {bookings.map((b, i) => (
          <div key={i} className="mb-3 p-3 rounded" style={{ background: 'var(--ac-181818,#181818)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)' }}>
            {/* Handy: Name und Beschreibung je eine Zeile, Preis/Kapazität/Löschen darunter */}
            <div className="grid items-start gap-2 mb-2" style={{ gridTemplateColumns: isMobile ? `minmax(0,1fr) minmax(0,1fr)${canEdit ? ' 40px' : ''}` : `1fr 1fr 90px 90px${canEdit ? ' 32px' : ''}` }}>
              <div className="min-w-0 max-md:col-span-full">
                <Translatable source={b.name} inputClassName={inputCls} disabled={!canEdit}>
                  <input placeholder={t('admin.eventDetail.bookingNamePlaceholder')} value={b.name}
                    onChange={e => updateBooking(i, 'name', e.target.value)} className={inputCls} disabled={!canEdit} />
                </Translatable>
              </div>
              <div className="min-w-0 max-md:col-span-full">
                <Translatable source={b.description} inputClassName={inputCls} disabled={!canEdit}>
                  <input placeholder={t('admin.eventDetail.bookingDescPlaceholder')} value={b.description ?? ''}
                    onChange={e => updateBooking(i, 'description', e.target.value)} className={inputCls} disabled={!canEdit} />
                </Translatable>
              </div>
              <div className="relative">
                <input type="number" min={0} onKeyDown={blockMinus} placeholder="0" value={b.price ?? ''}
                  onChange={e => updateBooking(i, 'price', nonNegative(e.target.value))}
                  className={inputCls} style={{ paddingRight: '1.4rem' }} disabled={!canEdit} />
                <span className="absolute right-2 top-1/2 -translate-y-1/2 text-[0.8rem] text-[color:var(--acf-555555,#555555)] pointer-events-none select-none">€</span>
              </div>
              <input type="number" min={0} step={1} onKeyDown={blockMinus} placeholder={t('admin.eventDetail.capacityPlaceholder')} value={b.totalCapacity ?? ''}
                title={t('admin.eventDetail.capacityTooltip')}
                onChange={e => updateBooking(i, 'totalCapacity', nonNegative(e.target.value))} className={inputCls} disabled={!canEdit} />
              {canEdit && <button onClick={() => removeBooking(i)} className={deleteBtnCls}>✕</button>}
            </div>
            <label className={`flex items-center gap-2 text-[0.83rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] ${canEdit ? 'cursor-pointer' : 'opacity-60'}`}>
              <input type="checkbox" checked={b.isAvailableForSelfService ?? false}
                onChange={e => updateBooking(i, 'isAvailableForSelfService', e.target.checked)} disabled={!canEdit} />
              {t('admin.eventDetail.selfServiceLabel')}
            </label>
            {/* Storno durch die Teilnehmenden; bei "besondere Stornokonditionen" ein Freitext, der überall angezeigt wird */}
            <div className="mt-2 flex flex-wrap items-center gap-2" data-addon-cancel-mode>
              <span className="text-[0.83rem] text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.eventDetail.cancelModeLabel')}</span>
              <select value={b.cancellationMode ?? 'AsTicket'} onChange={e => updateBooking(i, 'cancellationMode', e.target.value)}
                className={`${inputCls} !w-auto`} disabled={!canEdit}>
                {ADDON_CANCELLATION_MODES.map(m => (
                  <option key={m} value={m}>{t(`admin.eventDetail.cancelMode${m}`)}</option>
                ))}
              </select>
            </div>
            {b.cancellationMode === 'Special' && (
              <Translatable source={b.cancellationTerms} multiline className="mt-2"
                inputClassName={`${inputCls} min-h-[70px] resize-y`} disabled={!canEdit}>
                <textarea value={b.cancellationTerms ?? ''} onChange={e => updateBooking(i, 'cancellationTerms', e.target.value)}
                  placeholder={t('admin.eventDetail.cancelTermsPlaceholder')} maxLength={2000} data-addon-cancel-terms
                  className={`${inputCls} min-h-[70px] resize-y`} disabled={!canEdit} />
              </Translatable>
            )}
          </div>
        ))}
        {canEdit && <button onClick={addBooking} className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.85rem]`}>+ {t('admin.eventDetail.addBooking')}</button>}
      </Section>
      )}

      {mod('characterTypes') && (
      <Section title={t('admin.eventDetail.charTypesTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-3">
          {t('admin.eventDetail.charTypesHint')}
        </p>
        {allCharTypes.length === 0 && (
          <p className="text-[0.82rem] text-[color:var(--acf-555555,#555555)]">{t('admin.eventDetail.noCharTypesYet')}</p>
        )}
        <div className="flex flex-col gap-2">
          {allCharTypes.map(ct => {
            const checked = selectedCharTypes.includes(ct.name)
            return (
              <div key={ct.id} className="flex flex-wrap items-center gap-x-3 gap-y-1">
                <label className={`flex items-center gap-3 group ${canEdit ? 'cursor-pointer' : 'opacity-60'}`}>
                  <input
                    type="checkbox"
                    checked={checked}
                    onChange={() => setSelectedCharTypes(prev =>
                      checked ? prev.filter(n => n !== ct.name) : [...prev, ct.name]
                    )}
                    disabled={!canEdit}
                  />
                  <span className="text-[0.9rem] text-[color:var(--acf-cccccc,#cccccc)]">{ct.name}</span>
                  {ct.requiresApplication && (
                    <span className="text-[0.72rem] px-1.5 py-0.5 rounded"
                      style={{ background: 'var(--ac-3a2800,#3a2800)', color: 'var(--acf-ffaa44,#ffaa44)', border: '1px solid var(--ac-5a4000,#5a4000)' }}>
                      {t('admin.eventDetail.applicationBadge')}
                    </span>
                  )}
                </label>
              </div>
            )
          })}
        </div>
        {selectedCharTypes.length > 0 && canEdit && (
          <button onClick={() => setSelectedCharTypes([])}
            className="mt-3 text-[0.8rem] text-[color:var(--acf-555555,#555555)] bg-transparent border-0 cursor-pointer p-0 underline">
            {t('admin.eventDetail.resetSelection')}
          </button>
        )}
        <div className="mt-5">
          <Row label={t('admin.eventDetail.maxApplications')}>
            <input type="number" min={1} max={20} inputMode="numeric" value={form.maxApplicationsPerRegistration ?? 5}
              onChange={e => set('maxApplicationsPerRegistration', Math.min(20, Math.max(1, Math.round(+e.target.value) || 1)))}
              className={`${inputCls} w-[120px]`} disabled={!canEdit} />
            <p className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] mt-1">{t('admin.eventDetail.maxApplicationsHint')}</p>
          </Row>
        </div>
      </Section>
      )}

      <Section title={t('admin.eventDetail.characterEditTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-3">{t('admin.eventDetail.characterEditHint')}</p>
        <label className={`flex items-center gap-3 mb-3 ${canEdit ? 'cursor-pointer' : 'opacity-60'}`}>
          <input type="checkbox" checked={form.characterEditEnabled ?? false} disabled={!canEdit} data-testid="character-edit-enabled"
            onChange={e => set('characterEditEnabled', e.target.checked)} />
          <span className="text-[0.9rem] text-[color:var(--acf-cccccc,#cccccc)]">{t('admin.eventDetail.characterEditEnabled')}</span>
        </label>
        {form.characterEditEnabled && (
          <Row label={t('admin.eventDetail.characterEditUntil')}>
            <input type="date" value={form.characterEditUntil ?? ''} disabled={!canEdit} data-testid="character-edit-until"
              onChange={e => set('characterEditUntil', e.target.value || null)} className={`${inputCls} w-[200px] max-md:w-full`} />
            <p className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] mt-1">{t('admin.eventDetail.characterEditUntilHint')}</p>
          </Row>
        )}
      </Section>

      {mod('cateringTavern') && (
      <Section title={t('admin.eventDetail.cateringTavernTitle')}>
        <Row label={t('admin.eventDetail.catering')}>
          <LocalizedField multiline de={form.catering ?? ''} en={form.cateringEn ?? ''}
            onDeChange={v => set('catering', v)} onEnChange={v => set('cateringEn', v)}
            renderInput={(value, onChange) => (
              <textarea value={value} onChange={e => onChange(e.target.value)}
                className={`${inputCls} min-h-[80px] resize-y`} disabled={!canEdit} />
            )} />
        </Row>
        <Row label={t('admin.eventDetail.tavern')}>
          <LocalizedField multiline de={form.tavern ?? ''} en={form.tavernEn ?? ''}
            onDeChange={v => set('tavern', v)} onEnChange={v => set('tavernEn', v)}
            renderInput={(value, onChange) => (
              <textarea value={value} onChange={e => onChange(e.target.value)}
                className={`${inputCls} min-h-[80px] resize-y`} disabled={!canEdit} />
            )} />
        </Row>
      </Section>
      )}

      {mod('notices') && (
      <Section title={t('admin.eventDetail.noticesTitle')}>
        <Row label={t('admin.eventDetail.note')}>
          <LocalizedField multiline de={form.note ?? ''} en={form.noteEn ?? ''}
            onDeChange={v => set('note', v)} onEnChange={v => set('noteEn', v)}
            renderInput={(value, onChange) => (
              <textarea value={value} onChange={e => onChange(e.target.value)}
                className={`${inputCls} min-h-[80px] resize-y`} disabled={!canEdit} />
            )} />
        </Row>
        <Row label={t('admin.eventDetail.registrationInfo')}>
          <LocalizedField multiline de={form.registrationInfo ?? ''} en={form.registrationInfoEn ?? ''}
            onDeChange={v => set('registrationInfo', v)} onEnChange={v => set('registrationInfoEn', v)}
            renderInput={(value, onChange) => (
              <textarea value={value} onChange={e => onChange(e.target.value)}
                className={`${inputCls} min-h-[100px] resize-y`} disabled={!canEdit} />
            )} />
        </Row>
      </Section>
      )}

      {/* AGB sind nicht abschaltbar: Die Anmeldung verlangt immer die Zustimmung */}
      <Section title={t('admin.eventDetail.agbTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-3">{t('admin.eventDetail.agbHint')}</p>
        <Row label={t('admin.eventDetail.agbPdf')}>
          <div className="flex flex-wrap gap-2 items-center">
            <input value={form.agbUrl ?? ''} onChange={e => set('agbUrl', e.target.value)}
              placeholder={t('admin.eventDetail.agbUrlPlaceholder')} className={`${inputCls} flex-1 min-w-0 max-md:basis-full`} disabled={!canEdit} />
            {canEdit && (
              <button type="button" onClick={() => setAgbPickerOpen(true)}
                className={`${btnCls} px-3 py-[0.4rem] text-[0.85rem] whitespace-nowrap`}>
                📂 {t('admin.eventDetail.mediaLibrary')}
              </button>
            )}
            {form.agbUrl && (
              <span className="flex gap-2" data-agb-actions>
                <a href={form.agbUrl} download={form.agbFileName ?? t('admin.eventDetail.agbFileName')} data-agb-download
                  className="px-3 py-[0.4rem] rounded border border-[color:var(--ac-444444,#444444)] bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-dddddd,#dddddd)] text-[0.85rem] whitespace-nowrap no-underline hover:border-[color:var(--ac-666666,#666666)]">
                  {t('admin.eventDetail.agbDownload')}
                </a>
                <a href={form.agbUrl} target="_blank" rel="noopener noreferrer" data-agb-open
                  onClick={e => { if (openOwnPdfInNewTab(form.agbUrl!)) e.preventDefault() }}
                  className="px-3 py-[0.4rem] rounded border border-[color:var(--ac-444444,#444444)] bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-dddddd,#dddddd)] text-[0.85rem] whitespace-nowrap no-underline hover:border-[color:var(--ac-666666,#666666)]">
                  {t('admin.eventDetail.agbOpen')}
                </a>
              </span>
            )}
          </div>
        </Row>
      </Section>

      {/* ── Einladungen ───────────────────────────────────────────────────────── */}
      {(form.isInvitationOnly || invitations.length > 0) && (
        <Section title={t('admin.eventDetail.invitationsTitle')}>
          <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-4">
            {t('admin.eventDetail.invitationsHint')}
          </p>

          {/* Add emails */}
          {canEdit && (
            <div className="mb-4">
              <p className="text-[0.82rem] text-[color:var(--acf-888888,#888888)] mb-1">{t('admin.eventDetail.addEmailsHint')}</p>
              <textarea
                ref={invEmailRef}
                rows={3}
                value={invEmailInput}
                onChange={e => setInvEmailInput(e.target.value)}
                className={`${inputCls} mb-2 resize-y`}
                placeholder={t('admin.eventDetail.inviteEmailsPlaceholder')}
              />
              <button type="button"
                onClick={() => {
                  const emails = invEmailInput.split(/[\n,;]+/).map(e => e.trim()).filter(Boolean)
                  if (emails.length > 0) addInvitationsMutation.mutate(emails)
                }}
                disabled={addInvitationsMutation.isPending || !invEmailInput.trim()}
                className={`${btnCls} text-[0.85rem] mr-2`}>
                + {t('admin.eventDetail.add')}
              </button>
              {invSendResult && (
                <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.7rem', borderRadius: 12, fontWeight: 600 }}>✓ {invSendResult}</span>
              )}
            </div>
          )}

          {/* Invitation list */}
          {invitations.length > 0 && (
            <div className="mb-4">
              <div className="flex flex-col gap-1 max-h-64 overflow-y-auto pr-1">
                {invitations.map(inv => (
                  <div key={inv.id} className="flex items-center gap-2 text-[0.85rem] px-2 py-1 rounded" style={{ background: 'var(--ac-161616,#161616)' }}>
                    <span className="flex-1 min-w-0 break-all text-[color:var(--acf-cccccc,#cccccc)]">{inv.email}</span>
                    {inv.invitationSent
                      ? <span className="text-[0.75rem] text-[color:var(--acf-66dd66,#66dd66)]">✓ {t('admin.eventDetail.sent')}</span>
                      : <span className="text-[0.75rem] text-[color:var(--acf-777777,#777777)]">{t('admin.eventDetail.pending')}</span>
                    }
                    {canEdit && (
                      <button type="button" onClick={() => deleteInvitationMutation.mutate(inv.id)}
                        className="text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-ff8888,#ff8888)] bg-transparent border-0 cursor-pointer text-xs p-0 max-md:px-2 max-md:py-1 max-md:text-sm">✕</button>
                    )}
                  </div>
                ))}
              </div>
              <p className="text-[0.78rem] text-[color:var(--acf-555555,#555555)] mt-1">
                {t('admin.eventDetail.invitationsTotal', { count: invitations.length, sent: invitations.filter(i => i.invitationSent).length })}
              </p>
            </div>
          )}

          {/* Send invitations */}
          {canEdit && invitations.length > 0 && (
            <div className="border border-[color:var(--ac-333333,#333333)] rounded p-3">
              <p className="text-[0.82rem] text-[color:var(--acf-888888,#888888)] mb-2">{t('admin.eventDetail.customMessageHint')}</p>
              <textarea rows={2} value={invCustomMessage} onChange={e => setInvCustomMessage(e.target.value)}
                className={`${inputCls} resize-y mb-3`} placeholder={t('admin.eventDetail.customMessagePlaceholder')} />
              <div className="flex gap-2 flex-wrap">
                <button type="button"
                  onClick={() => sendInvitationsMutation.mutate({ onlyUnsent: true })}
                  disabled={sendInvitationsMutation.isPending}
                  className={`${btnCls} text-[0.85rem]`}>
                  {t('admin.eventDetail.sendPending', { count: invitations.filter(i => !i.invitationSent).length })}
                </button>
                <button type="button"
                  onClick={() => sendInvitationsMutation.mutate({ onlyUnsent: false })}
                  disabled={sendInvitationsMutation.isPending}
                  className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.85rem]`}>
                  {t('admin.eventDetail.resendAll')}
                </button>
              </div>
              {invSendError && <p role="alert" className="text-[0.82rem] mt-2 text-[color:var(--acf-ff8888,#ff8888)]">{invSendError}</p>}
            </div>
          )}
        </Section>
      )}

      {/* ── Anmeldeformular ────────────────────────────────────────────────────── */}
      <Section title={t('admin.eventDetail.registrationFormTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] font-semibold mb-2 mt-1">{t('admin.eventDetail.standardSectionsTitle')}</p>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-3">
          {t('admin.eventDetail.standardSectionsHint')}
        </p>
        <div className="mb-6">
          <SectionConfigurator sections={formSections} onChange={setFormSections} canEdit={canEdit} />
        </div>
        <p className="text-[0.82rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] font-semibold mb-2">{t('admin.eventDetail.requiredFieldsTitle')}</p>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-3">
          {t('admin.eventDetail.requiredFieldsHint')}
        </p>
        <div className="grid gap-1 mb-6" style={{ gridTemplateColumns: 'repeat(auto-fill, minmax(min(280px, 100%), 1fr))' }}>
          {REQUIRED_FIELD_ROWS.map(row => {
            const label = t(`admin.eventDetail.requiredFieldLabels.${row.key}`)
            const hidden = formSections.find(s => s.key === row.section)?.visible === false
            return (
              <div key={row.key} className="flex items-center gap-2 px-3 py-2 rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)]"
                style={{ opacity: hidden ? 0.45 : 1 }}>
                <span className="flex-1 text-[0.88rem] text-[color:var(--acf-cccccc,#cccccc)]">{label}</span>
                <ToggleSwitch label={label} checked={!!row.locked || requiredFields.includes(row.key)}
                  disabled={!canEdit || !!row.locked}
                  title={row.locked ? t('admin.eventDetail.alwaysRequiredTooltip') : hidden ? t('admin.eventDetail.sectionHiddenTooltip') : undefined}
                  onChange={on => setRequiredFields(prev => on ? [...prev, row.key] : prev.filter(k => k !== row.key))} />
              </div>
            )
          })}
        </div>
        <p className="text-[0.82rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] font-semibold mb-2">{t('admin.eventDetail.customFieldsTitle')}</p>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-4">
          {t('admin.eventDetail.customFieldsHint')}
        </p>

        <div className="flex flex-col gap-2 mb-4">
          {regFields.map((field, i) => (
            <div key={field.id} className="flex max-md:flex-wrap items-center gap-2 px-3 py-2 rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)]">
              <div className="flex flex-col gap-0.5">
                <button type="button" onClick={() => moveField(i, -1)} disabled={i === 0}
                  className="text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-aaaaaa,#aaaaaa)] bg-transparent border-0 cursor-pointer p-0 text-xs leading-none disabled:opacity-20 max-md:px-2 max-md:py-1 max-md:text-sm">▲</button>
                <button type="button" onClick={() => moveField(i, 1)} disabled={i === regFields.length - 1}
                  className="text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-aaaaaa,#aaaaaa)] bg-transparent border-0 cursor-pointer p-0 text-xs leading-none disabled:opacity-20 max-md:px-2 max-md:py-1 max-md:text-sm">▼</button>
              </div>
              <span className="flex-1 min-w-0 break-words text-[0.88rem] text-[color:var(--acf-cccccc,#cccccc)] max-md:basis-[calc(100%-5rem)]">{field.label}</span>
              <span className="text-[0.75rem] text-[color:var(--acf-555555,#555555)] mr-2 max-md:order-1">{field.fieldType}</span>
              <span className="text-[0.75rem] text-[color:var(--acf-777777,#777777)] max-md:order-1">{t('admin.eventDetail.requiredField')}</span>
              <span className="contents max-md:flex max-md:order-1"><ToggleSwitch label={`${field.label}: ${t('admin.eventDetail.requiredField')}`} checked={field.isRequired} disabled={!canEdit || saveFieldMutation.isPending}
                onChange={isRequired => saveFieldMutation.mutate({ fieldId: field.id, draft: { label: field.label, fieldType: field.fieldType, optionsJson: field.optionsJson ?? null, placeholder: field.placeholder ?? null, isRequired, sortOrder: field.sortOrder } })} /></span>
              <span className="mr-2 max-md:mr-0 max-md:flex-1 max-md:order-1" />
              {canEdit && (
                <>
                  <button type="button"
                    onClick={() => setEditingField({ id: field.id, label: field.label, fieldType: field.fieldType, optionsJson: field.optionsJson ?? '', placeholder: field.placeholder ?? '', isRequired: field.isRequired, sortOrder: field.sortOrder })}
                    className="text-[color:var(--acf-88aaff,#88aaff)] bg-transparent border-0 cursor-pointer text-xs p-0 mr-2 max-md:py-1.5 max-md:text-[0.8rem] max-md:order-1 max-md:mr-0">{t('admin.eventDetail.editField')}</button>
                  <button type="button" onClick={() => deleteFieldMutation.mutate(field.id)}
                    className="text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-ff8888,#ff8888)] bg-transparent border-0 cursor-pointer text-xs p-0 max-md:px-2 max-md:py-1 max-md:text-sm">✕</button>
                </>
              )}
            </div>
          ))}
        </div>

        {/* Field editor */}
        {editingField && (
          <div className="border border-[color:var(--ac-4466ff44,#4466ff44)] rounded p-4 mb-4 bg-[color:var(--ac-0d0d1a,#0d0d1a)]">
            <h3 className="text-[0.85rem] font-semibold text-[color:var(--acf-aaaaaa,#aaaaaa)] mb-3">{editingField.id ? t('admin.eventDetail.editField') : t('admin.eventDetail.newField')}</h3>
            <div className="grid gap-3" style={{ gridTemplateColumns: isMobile ? '1fr' : '1fr 1fr' }}>
              <div>
                <label className="block text-[0.78rem] text-[color:var(--acf-777777,#777777)] mb-1">{t('admin.eventDetail.fieldLabel')}</label>
                <Translatable source={editingField.label} inputClassName={inputCls}>
                  <input className={inputCls} value={editingField.label}
                    onChange={e => setEditingField(f => f && { ...f, label: e.target.value })} />
                </Translatable>
              </div>
              <div>
                <label className="block text-[0.78rem] text-[color:var(--acf-777777,#777777)] mb-1">{t('admin.eventDetail.fieldType')}</label>
                <select className={inputCls} value={editingField.fieldType}
                  onChange={e => setEditingField(f => f && { ...f, fieldType: e.target.value as FieldType })}>
                  <option value="text">{t('admin.eventDetail.typeText')}</option>
                  <option value="textarea">{t('admin.eventDetail.typeTextarea')}</option>
                  <option value="dropdown">{t('admin.eventDetail.typeDropdown')}</option>
                  <option value="radio">{t('admin.eventDetail.typeRadio')}</option>
                  <option value="checkbox">{t('admin.eventDetail.typeCheckbox')}</option>
                </select>
              </div>
            </div>
            <div className="grid gap-3 mt-3" style={{ gridTemplateColumns: isMobile ? '1fr' : '1fr 1fr' }}>
              <div>
                <label className="block text-[0.78rem] text-[color:var(--acf-777777,#777777)] mb-1">{t('admin.eventDetail.placeholderText')}</label>
                <Translatable source={editingField.placeholder} inputClassName={inputCls}>
                  <input className={inputCls} value={editingField.placeholder ?? ''}
                    onChange={e => setEditingField(f => f && { ...f, placeholder: e.target.value })} />
                </Translatable>
              </div>
              <div className="flex items-end pb-1">
                <div className="flex items-center gap-2 text-[0.85rem] text-[color:var(--acf-aaaaaa,#aaaaaa)]">
                  <ToggleSwitch label={t('admin.eventDetail.requiredField')} checked={editingField.isRequired}
                    onChange={isRequired => setEditingField(f => f && { ...f, isRequired })} />
                  {t('admin.eventDetail.requiredField')}
                </div>
              </div>
            </div>
            {(['dropdown', 'radio', 'checkbox'] as FieldType[]).includes(editingField.fieldType) && (
              <div className="mt-3">
                <label className="block text-[0.78rem] text-[color:var(--acf-777777,#777777)] mb-1">{t('admin.eventDetail.optionsLabel')}</label>
                <textarea rows={3} className={`${inputCls} resize-y`}
                  value={(() => { try { return (JSON.parse(editingField.optionsJson || '[]') as string[]).join('\n') } catch { return editingField.optionsJson ?? '' } })()}
                  onChange={e => {
                    // Roh übernehmen, ohne leere Zeilen zu filtern — sonst verschwindet jede gerade
                    // erst begonnene neue Zeile sofort wieder, weil der value-Prop aus optionsJson
                    // neu berechnet wird und den Textbereich zurücksetzt. Bereinigung erst beim Speichern.
                    const lines = e.target.value.split('\n')
                    setEditingField(f => f && { ...f, optionsJson: JSON.stringify(lines) })
                  }}
                  placeholder={t('admin.eventDetail.fieldOptionsPlaceholder')} />
              </div>
            )}
            <div className="flex flex-wrap items-center gap-3 mt-4">
              <button type="button"
                onClick={() => {
                  if (!editingField.label.trim()) return
                  const cleanedOptionsJson = (() => {
                    try {
                      const lines = (JSON.parse(editingField.optionsJson || '[]') as string[])
                        .map(l => l.trim()).filter(Boolean)
                      return lines.length > 0 ? JSON.stringify(lines) : null
                    } catch { return editingField.optionsJson || null }
                  })()
                  const draft = { label: editingField.label, fieldType: editingField.fieldType, optionsJson: cleanedOptionsJson, placeholder: editingField.placeholder || null, isRequired: editingField.isRequired, sortOrder: editingField.sortOrder }
                  if (editingField.id) {
                    saveFieldMutation.mutate({ fieldId: editingField.id, draft })
                  } else {
                    addFieldMutation.mutate(draft)
                  }
                }}
                disabled={addFieldMutation.isPending || saveFieldMutation.isPending}
                className={`${btnCls} text-[0.88rem]`}>
                {editingField.id ? t('admin.eventDetail.saveFieldChanges') : t('admin.eventDetail.createField')}
              </button>
              <button type="button" onClick={() => setEditingField(null)}
                className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.88rem]`}>{t('admin.eventDetail.cancel')}</button>
              {fieldSaved && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.eventDetail.saved')}</span>}
            </div>
          </div>
        )}

        {canEdit && !editingField && (
          <button type="button"
            onClick={() => setEditingField({ label: '', fieldType: 'text', optionsJson: '', placeholder: '', isRequired: false, sortOrder: regFields.length })}
            className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.85rem]`}>
            + {t('admin.eventDetail.addField')}
          </button>
        )}
      </Section>

      {/* ── Veranstaltungsseite ────────────────────────────────────────────────── */}
      <Section title={t('admin.eventDetail.eventPageSectionsTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-4">
          {t('admin.eventDetail.eventPageSectionsHint')}
        </p>
        <SectionConfigurator sections={orderedPageSections} onChange={setPageSections} canEdit={canEdit}
          contents={contents} contentsOn={mod('additionalContent')} onToggleContent={toggleContent} />
      </Section>

      {mod('additionalContent') && (
      <Section title={t('admin.eventDetail.contentBlocksTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-4">
          {t('admin.eventDetail.contentBlocksHint')}
        </p>
        <div className="flex flex-col gap-2">
          {orderedContents.map(block => {
            const isExpanded = expandedContentId === block.id
            const draft = editingContent[block.id] ?? { title: block.title, titleEn: block.titleEn ?? '', body: block.body, bodyEn: block.bodyEn ?? '', isPublished: block.isPublished }
            return (
              <div key={block.id} className="rounded border" style={{ borderColor: isExpanded ? 'var(--ac-4466ff55,#4466ff55)' : 'var(--ac-2a2a2a,#2a2a2a)', background: 'var(--ac-111111,#111111)' }}>
                {/* Header row */}
                <div className="flex items-center gap-2 px-3 py-2">
                  <button type="button"
                    title={block.isPublished ? t('admin.eventDetail.showHideTooltipVisible') : t('admin.eventDetail.showHideTooltipHidden')}
                    onClick={() => { if (canEdit) toggleContent(block.id) }}
                    className="bg-transparent border-0 cursor-pointer p-0 text-base leading-none max-md:px-1 max-md:py-1"
                    style={{ color: block.isPublished ? 'var(--acf-66dd66,#66dd66)' : 'var(--acf-555555,#555555)' }}>
                    {block.isPublished ? '●' : '○'}
                  </button>
                  <button type="button"
                    onClick={() => {
                      setExpandedContentId(isExpanded ? null : block.id)
                      if (!editingContent[block.id]) {
                        setEditingContent(prev => ({ ...prev, [block.id]: { title: block.title, titleEn: block.titleEn ?? '', body: block.body, bodyEn: block.bodyEn ?? '', isPublished: block.isPublished } }))
                      }
                    }}
                    className="flex-1 min-w-0 break-words text-left bg-transparent border-0 cursor-pointer p-0 text-[0.9rem] font-medium"
                    style={{ color: block.title ? 'var(--acf-e0dcd4,#e0dcd4)' : 'var(--acf-555555,#555555)' }}>
                    {block.title || t('admin.eventDetail.noTitle')}
                  </button>
                  {canEdit && (
                    <button type="button" onClick={() => deleteContentMutation.mutate(block.id)}
                      className="bg-transparent border-0 text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer p-0 text-sm leading-none max-md:px-2 max-md:py-1">✕</button>
                  )}
                </div>

                {/* Editor (expanded) */}
                {isExpanded && (
                  <div className="px-3 pb-3 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)] pt-3">
                    <div className="mb-3">
                      <LocalizedField de={draft.title} en={draft.titleEn}
                        onDeChange={v => setEditingContent(prev => ({ ...prev, [block.id]: { ...draft, title: v } }))}
                        onEnChange={v => setEditingContent(prev => ({ ...prev, [block.id]: { ...draft, titleEn: v } }))}
                        renderInput={(value, onChange, lang) => (
                          <input
                            className="block w-full px-[0.6rem] py-[0.5rem] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm"
                            placeholder={lang === 'de' ? t('admin.eventDetail.titlePlaceholder') : undefined}
                            value={value}
                            onChange={e => onChange(e.target.value)}
                            disabled={!canEdit}
                          />
                        )} />
                    </div>
                    <LocalizedField multiline de={draft.body} en={draft.bodyEn}
                      onDeChange={v => setEditingContent(prev => ({ ...prev, [block.id]: { ...draft, body: v } }))}
                      onEnChange={v => setEditingContent(prev => ({ ...prev, [block.id]: { ...draft, bodyEn: v } }))}
                      renderInput={(value, onChange) => (
                        <RichTextEditor
                          value={value}
                          onChange={onChange}
                          minHeight={200}
                        />
                      )} />
                    {canEdit && (
                      <div className="flex items-center gap-3 mt-3">
                        <button type="button"
                          onClick={() => saveContentMutation.mutate({ contentId: block.id, data: draft })}
                          disabled={saveContentMutation.isPending}
                          className="px-4 py-1.5 bg-[#4466ff] text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-60">
                          {saveContentMutation.isPending && saveContentMutation.variables?.contentId === block.id ? t('admin.eventDetail.saving') : t('admin.eventDetail.save')}
                        </button>
                        {contentSaved === block.id && (
                          <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.eventDetail.saved')}</span>
                        )}
                      </div>
                    )}
                  </div>
                )}
              </div>
            )
          })}
        </div>
        {canEdit && (
          <button type="button" onClick={() => addContentMutation.mutate()}
            disabled={addContentMutation.isPending}
            className="mt-3 px-4 py-2 bg-[color:var(--ac-333333,#333333)] border border-[color:var(--ac-555555,#555555)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] text-sm font-semibold cursor-pointer hover:bg-[color:var(--ac-3a3a3a,#3a3a3a)] disabled:opacity-60">
            + {t('admin.eventDetail.addContentBlock')}
          </button>
        )}
      </Section>
      )}

      {agbPickerOpen && (
        <MediaPickerModal
          filter="all"
          onSelect={(url, displayName) => { set('agbUrl', url); set('agbFileName', displayName); setAgbPickerOpen(false) }}
          onClose={() => setAgbPickerOpen(false)}
        />
      )}

      {permModalCatId && (
        <TicketPermissionsModal
          categoryId={permModalCatId}
          categoryName={permModalCatName}
          onClose={() => setPermModalCatId(null)}
        />
      )}

      {canShare && id && (
        <Section title={t('admin.eventAccess.title')}>
          <EventAccessSection eventId={id} />
        </Section>
      )}

      {/* Fußleiste: Änderungen speichern sich selbst; hier Stand, Rückgängig und Zurücksetzen */}
      {/* Handy: Stand in eigener Zeile, Knöpfe teilen sich die Breite darunter */}
      <div className="mt-8 -mx-8 -mb-8 px-8 py-3 max-sm:-mx-4 max-sm:-mb-4 max-sm:px-4 max-md:py-2 max-md:gap-2 flex gap-3 items-center flex-wrap"
        style={{ position: 'sticky', bottom: 0, zIndex: 20, background: 'var(--ac-111111,#111111)', borderTop: '1px solid var(--ac-333333,#333333)' }}>
        {canEdit && <>
          <span data-testid="autosave-status" className="text-[0.85rem] max-md:basis-full max-md:text-[0.8rem]"
            style={{ color: saveStatus.kind === 'error' && draftJson === failedJsonRef.current ? 'var(--acf-ff6666,#ff6666)' : saving || dirty ? 'var(--acf-aaaaaa,#aaaaaa)' : 'var(--acf-66cc66,#66cc66)' }}>
            {statusText}
          </span>
          <button onClick={undo} disabled={!canUndo || saving}
            title={!canUndo ? t('admin.eventDetail.autosave.noUndo') : `${t('admin.eventDetail.autosave.lastChange')}\n${lastChange.join('\n')}`}
            className={`${btnCls} ${footerBtnMobile} disabled:opacity-40 disabled:cursor-default`} style={{ background: 'var(--ac-333333,#333333)', color: 'var(--acf-ffffff,#ffffff)' }}>
            {t('admin.eventDetail.autosave.undo')}
          </button>
          <button onClick={resetToOpened} disabled={atOpened || saving} title={t('admin.eventDetail.autosave.resetHint')}
            className={`${btnCls} ${footerBtnMobile} disabled:opacity-40 disabled:cursor-default`} style={{ background: 'var(--ac-333333,#333333)', color: 'var(--acf-ffffff,#ffffff)' }}>
            {t('admin.eventDetail.autosave.reset')}
          </button>
        </>}
        <button onClick={() => navigate('/admin/events')} className={`${btnCls} ${footerBtnMobile} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] md:ml-auto`}>
          {t('admin.eventDetail.back')}
        </button>
      </div>
    </div>
  )
}

// contents: freie Inhaltsbereiche in der Liste (nur Veranstaltungsseite). Sichtbar schaltet sie onToggleContent am Bereich selbst.
function SectionConfigurator({ sections, onChange, canEdit, contents, contentsOn = true, onToggleContent }: {
  sections: SectionConfigItem[]
  onChange: (s: SectionConfigItem[]) => void
  canEdit: boolean
  contents?: ContentBlock[]
  contentsOn?: boolean
  onToggleContent?: (id: string) => void
}) {
  const { t } = useTranslation()
  const contentOf = (key: string) => { const id = contentIdOf(key); return id === null ? undefined : contents?.find(c => c.id === id) }
  const sorted = [...sections].sort((a, b) => a.sortOrder - b.sortOrder)
  const move = (index: number, dir: -1 | 1) => {
    const next = [...sorted]
    const target = index + dir
    if (target < 0 || target >= next.length) return
    ;[next[index], next[target]] = [next[target], next[index]]
    onChange(next.map((s, i) => ({ ...s, sortOrder: i })))
  }
  const toggle = (key: string) => onChange(sections.map(s => s.key === key ? { ...s, visible: !s.visible } : s))
  return (
    <div className="flex flex-col gap-1">
      {sorted.map((item, i) => {
        const content = contentOf(item.key)
        const s = content ? { ...item, visible: content.isPublished && contentsOn } : item
        return (
        <div key={s.key} data-section={s.key}
          className="flex items-center gap-2 px-3 py-2 rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)]"
          style={{ opacity: s.visible ? 1 : 0.45 }}>
          {canEdit && (
            <div className="flex flex-col gap-0.5">
              <button type="button" onClick={() => move(i, -1)} disabled={i === 0}
                className="text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-aaaaaa,#aaaaaa)] bg-transparent border-0 cursor-pointer p-0 text-xs leading-none disabled:opacity-20 max-md:px-2 max-md:py-1 max-md:text-sm">▲</button>
              <button type="button" onClick={() => move(i, 1)} disabled={i === sorted.length - 1}
                className="text-[color:var(--acf-555555,#555555)] hover:text-[color:var(--acf-aaaaaa,#aaaaaa)] bg-transparent border-0 cursor-pointer p-0 text-xs leading-none disabled:opacity-20 max-md:px-2 max-md:py-1 max-md:text-sm">▼</button>
            </div>
          )}
          <span className="flex-1 min-w-0 break-words text-[0.88rem] text-[color:var(--acf-cccccc,#cccccc)]">
            {content ? content.title || t('admin.eventDetail.noTitle') : t(`admin.eventDetail.sectionLabels.${s.key}`, { defaultValue: s.label })}
            {content && <span className="text-[0.75rem] text-[color:var(--acf-777777,#777777)]"> · {t('admin.eventDetail.contentBlockTag')}</span>}
          </span>
          {s.locked ? (
            <span className="text-[0.78rem] px-2 py-0.5 rounded" style={{ background: 'var(--ac-1a2a3a,#1a2a3a)', color: 'var(--acf-6699cc,#6699cc)' }}
              title={t('admin.eventDetail.alwaysVisibleTooltip')}>
              {t('admin.eventDetail.always_visible')}
            </span>
          ) : canEdit && (!content || contentsOn) ? (
            <button type="button" onClick={() => content ? onToggleContent?.(content.id) : toggle(s.key)}
              title={s.visible ? t('admin.eventDetail.hide') : t('admin.eventDetail.show')}
              className="text-[0.78rem] px-2 py-0.5 max-md:py-1.5 rounded border-0 cursor-pointer"
              style={{ background: s.visible ? 'var(--ac-1a3a1a,#1a3a1a)' : 'var(--ac-2a1a1a,#2a1a1a)', color: s.visible ? 'var(--acf-66cc66,#66cc66)' : 'var(--acf-aa5555,#aa5555)' }}>
              {s.visible ? t('admin.eventDetail.visible') : t('admin.eventDetail.hidden')}
            </button>
          ) : (
            <span className="text-[0.78rem]" style={{ color: s.visible ? 'var(--acf-66cc66,#66cc66)' : 'var(--acf-555555,#555555)' }}>
              {s.visible ? t('admin.eventDetail.visible') : t('admin.eventDetail.hidden')}
            </span>
          )}
        </div>
        )
      })}
    </div>
  )
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-6 max-md:p-4 mb-6 max-md:mb-4 border border-[color:var(--ac-333333,#333333)] min-w-0">
      <h2 className="text-base font-bold text-[color:var(--acf-aaaaaa,#aaaaaa)] uppercase tracking-wide mb-4">
        {title}
      </h2>
      {children}
    </div>
  )
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    // Handy: Beschriftung über dem Feld, Feld in voller Breite
    <div className="grid gap-3 max-md:gap-1 items-start mb-3 max-md:mb-4 grid-cols-1 md:grid-cols-[160px_1fr]">
      <span className="text-[0.85rem] text-[color:var(--acf-888888,#888888)] pt-2 max-md:pt-0">{label}</span>
      <div className="min-w-0">{children}</div>
    </div>
  )
}
