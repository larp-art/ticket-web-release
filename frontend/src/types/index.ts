export interface User {
  id: string
  email: string
  firstName: string
  lastName: string
  unlimitedTickets: boolean
  roles: string[]
}

// Rabattoption im Anmeldeformular (GET /events/{slug}). restriction "login": nur mit Benutzerkonto nutzbar.
export interface DiscountOptionPublic {
  id: string
  label: string
  amount?: number | null
  perCategory: boolean
  requiresReason: boolean
  categoryAmounts: Record<string, number>
  restriction?: 'login' | null
}

// Preisstufe (Frühzahler) im Event-Editor: Enddatum YYYY-MM-DD, Bezeichnung, Preis je Ticketart am _key der Ticketart
export interface PriceStageRow {
  id: string
  endsOn: string
  label: string
  prices: Record<string, number>
}

// Rabattoption, wie der Event-Editor sie bearbeitet (siehe DiscountOptionsEditor). Beträge je Ticketart am _key der Ticketart.
export interface DiscountOptionRow {
  id?: string
  _key: string
  label: string
  amount?: number
  perCategory: boolean
  categoryAmounts: Record<string, number>
  requiresReason: boolean
  requiresLogin: boolean
  allowedRoles: string[]
  // Rabattcode: gesetzt = Option erst nach Eingabe des Codes sichtbar; Grenzen wirken nur mit Code
  code?: string
  maxRedemptions?: number
  codeValidUntil?: string // YYYY-MM-DD
}

export interface EventParticipantCategory {
  lateFeeAmount?: number | null
  id: string
  name: string
  count?: number
  price?: number
  freeSlots?: number
  // Öffentliche Ansicht mit Preisstufen: heute gültiger Preis und Preis je Stufe (null = normaler Preis)
  currentPrice?: number | null
  stagePrices?: { id: string; price?: number | null }[]
  sortOrder: number
  hasOnSitePaymentSurcharge?: boolean
  onSitePaymentSurchargeAmount?: number
  depositAmount?: number
  infoPrompt?: string
  paymentRecipientId?: string | null
  // PayPal-Empfänger dieser Ticketart (nur mit Modul perCategoryPaymentRecipients), null = der der Veranstaltung
  payPalRecipientId?: string | null
  // Zahlungsart der Veranstaltung für diese Ticketart abgeschaltet (nur mit perCategoryPaymentRecipients)
  noBankTransfer?: boolean
  noPayPal?: boolean
}

export interface EventAdditionalBooking {
  id: string
  name: string
  price?: number
  description?: string
  sortOrder: number
  totalCapacity?: number
  isAvailableForSelfService?: boolean
  // Storno durch die Teilnehmenden: Always | AsTicket | Never | Special (dann cancellationTerms als Freitext)
  cancellationMode?: string
  cancellationTerms?: string | null
  available?: number | null
}

export interface Event {
  id: string
  title: string
  titleEn?: string | null
  subtitle?: string
  subtitleEn?: string | null
  slug: string
  description?: string
  descriptionEn?: string | null
  startDate: string
  endDate: string
  hasTime: boolean
  isPublished: boolean
  locationId?: string
  location?: Location
  locationNotes?: string
  locationNotesEn?: string | null
  totalCapacity?: number
  showFreeSlots?: boolean
  hideCapacity?: boolean
  /** Ausgebuchte Kategorien bleiben buchbar — "Anmeldung auf Warteliste" (Schalter im Veranstaltungs-Editor) */
  waitlistWhenFull?: boolean
  // Öffentliche Ansicht: Rabattoptionen fürs Anmeldeformular; Admin-Ansicht: Entities (siehe DiscountOptionsEditor)
  discountOptions?: DiscountOptionPublic[]
  // Öffentliche Ansicht: Es gibt Rabattoptionen, die erst ein Rabattcode freischaltet (Feld "Rabattcode" anzeigen)
  hasDiscountCodes?: boolean
  // Nur im Event-Editor: Bearbeitungsstand der Rabattoptionen
  discountRows?: DiscountOptionRow[]
  // Zahlungskonzept: Deadline (Zahlungsziel + Spätzahlerzuschlag) oder Stages (Preisstufen nach Zahlungseingang)
  paymentPolicy?: string
  priceStagesJson?: string | null
  stageReminderMode?: string
  stageReminderDays?: number
  // Nur im Event-Editor: Bearbeitungsstand der Preisstufen
  priceStageRows?: PriceStageRow[]
  // Öffentliche Ansicht: Preisstufen (aktuelle markiert)
  priceStages?: { id: string; endsOn: string; label?: string | null; current: boolean; past: boolean }[]
  paymentDeadlineMode?: string
  paymentDeadlineDays?: number | null
  paymentDeadlineDate?: string | null
  paymentDeadlineAlwaysShowDate?: boolean
  lateFeeEnabled?: boolean
  lateFeeTrigger?: string
  lateFeePerCategory?: boolean
  lateFeeAmount?: number | null
  minAge?: number
  // Optionales Titelbild der Eventseite (Bühne/Hero) und vertikaler Bildausschnitt in px (-300..300)
  heroImageUrl?: string | null
  heroImageOffsetY?: number
  // Eigene Storno-Staffel (JSON wie utils/cancellationPolicy), null = die aus den Zahlungsdaten
  cancellationPolicyJson?: string | null
  maxApplicationsPerRegistration?: number
  // Teilnehmende dürfen ihre Charakterdaten im Ticket anpassen, auf Wunsch bis einschließlich dieses Tags (YYYY-MM-DD)
  characterEditEnabled?: boolean
  characterEditUntil?: string | null
  targetAudience?: string
  targetAudienceEn?: string | null
  accommodation?: string
  accommodationEn?: string | null
  catering?: string
  cateringEn?: string | null
  tavern?: string
  tavernEn?: string | null
  note?: string
  noteEn?: string | null
  registrationInfo?: string
  registrationInfoEn?: string | null
  agbUrl?: string
  agbFileName?: string
  characterTypesJson?: string
  // Öffentliche Eventseite: false = Bereich Charaktertypen abgeschaltet, das Formular fragt keinen ab
  characterTypesEnabled?: boolean
  vatPercent?: number | null
  isSecret?: boolean
  isInvitationOnly?: boolean
  pageSectionsJson?: string | null
  formSectionsJson?: string | null
  requiredFormFieldsJson?: string | null
  moduleConfigJson?: string | null
  paymentRecipientId?: string | null
  // Zahlungsarten: Überweisung und/oder PayPal-Link (Standard: nur Überweisung); payPalRecipientId null = erster PayPal-Empfänger
  allowBankTransfer?: boolean
  allowPayPal?: boolean
  payPalRecipientId?: string | null
  hasDeposit?: boolean
  uniformDepositAmount?: number | null
  checkInCanCreateTickets?: boolean
  checkInCanEditTickets?: boolean
  ticketCodeFormat?: 'Number' | 'Qr' | 'Barcode' | 'QrAndBarcode'
  ticketCodeInEmail?: boolean
  contents?: EventContent[]
  ticketTypes?: TicketType[]
  participantCategories?: EventParticipantCategory[]
  additionalBookings?: EventAdditionalBooking[]
  registrationFields?: RegistrationField[]
}

export interface RegistrationField {
  id: string
  label: string
  fieldType: 'text' | 'textarea' | 'dropdown' | 'radio' | 'checkbox'
  optionsJson?: string | null
  placeholder?: string | null
  isRequired: boolean
  sortOrder: number
}

export interface EventInvitation {
  id: string
  email: string
  invitedAt: string
  invitationSent: boolean
  sentAt?: string | null
}

export interface EventContent {
  id: string
  title: string
  titleEn?: string | null
  body: string
  bodyEn?: string | null
  sortOrder: number
  isPublished: boolean
}

export interface TicketType {
  id: string
  name: string
  description?: string
  price: number
  totalCapacity: number
  maxPerUser: number
  requiresApplication: boolean
  hasPrimarySecondaryChoice: boolean
  isActive: boolean
}

export type LocationType = 'None' | 'Burg' | 'Herberge' | 'Zeltplatz' | 'Sonstiges' | 'Hüttendorf'

export const LOCATION_TYPE_OPTIONS: { value: number; labelKey: string }[] = [
  { value: 1, labelKey: 'castle' },
  { value: 2, labelKey: 'inn' },
  { value: 8, labelKey: 'cabinVillage' },
  { value: 4, labelKey: 'campsite' },
  { value: 16, labelKey: 'other' },
]

export interface Location {
  id: string
  name: string
  address?: string
  description?: string
  types: number
  maxCapacity?: number
  googleMapsUrl?: string
  latitude?: number | null
  longitude?: number | null
  what3Words?: string | null
  updatedAt?: string
  hubPushDisabled?: boolean
  /** Inaktiv: standardmäßig ausgeblendet, im Event-Editor nicht mehr wählbar */
  inactive?: boolean
  /** Konto, das die Location angelegt hat (darf sie neben Admins inaktiv setzen) */
  createdByUserId?: string | null
  /** Von einem Location-Hub übernommen (wird nie gepusht) */
  isPulled?: boolean
  pulledRecordUri?: string | null
  documents: LocationDocument[]
  links: LocationLink[]
}

export interface LocationDocument {
  id: string
  fileName: string
  contentType: string
  fileSizeBytes: number
  uploadedAt: string
  license?: string | null
  author?: string | null
  aiGenerated?: boolean
}

export interface LocationLink {
  id: string
  name: string
  url: string
  notes?: string
  sortOrder: number
}

export interface Order {
  id: string
  status: 'Pending' | 'Confirmed' | 'Cancelled' | 'Refunded'
  createdAt: string
  tickets: Ticket[]
}

export interface Ticket {
  id: string
  ticketTypeId: string
  ticketType: TicketType & { event: Event }
  category: 'Standard' | 'Primary' | 'Secondary'
  ticketCode?: string
}

export interface TicketApplication {
  id: string
  status: 'Pending' | 'Approved' | 'Rejected' | 'Waitlisted'
  primaryTicketType: TicketType
  secondaryTicketType?: TicketType
  fallbackStandardTicketType?: TicketType
  applicationText?: string
  submittedAt: string
  decidedAt?: string
}

export interface GalleryListItem {
  id: string
  slug: string
  title: string
  description?: string
  sortOrder: number
  imageCount: number
  coverUrl?: string
}

export interface GalleryImage {
  id: string
  caption?: string
  width?: number
  height?: number
  url: string
  thumbUrl: string
}

export interface GalleryDetail {
  id: string
  slug: string
  title: string
  description?: string
  images: GalleryImage[]
}

export interface GalleryAdminItem extends GalleryListItem {
  r2Bucket: string
  r2Prefix: string
  isPublished: boolean
  createdAt: string
}

export interface MerchProduct {
  id: string
  slug: string
  name: string
  description?: string
  price: number
  imageUrl?: string
  stockQuantity?: number
}

export interface MerchProductAdminItem extends MerchProduct {
  isPublished: boolean
  sortOrder: number
  createdAt: string
}

export interface MerchOrderItem {
  productName: string
  unitPrice: number
  quantity: number
}

export interface MerchOrderAdminItem {
  id: string
  orderNumber: number
  firstName: string
  lastName: string
  email: string
  shippingAddress: string
  status: 'Pending' | 'Paid' | 'Shipped' | 'Cancelled'
  paidAmount?: number
  transferNote?: string
  createdAt: string
  items: MerchOrderItem[]
}
