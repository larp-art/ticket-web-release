import type { ApplicationSummary } from './application'
import type { CampGroup } from './campGroups'
import type { RegistrationField } from './index'

// Antwort von GET /events/{slug}/registrations (RegistrationsController.GetAll). Ticketverwaltung, Druckerei und
// Zusatzbuchungs-Teilnehmerliste lesen denselben Endpunkt und teilen sich daher Typ und Query-Key ['event-tickets', slug].

/** Rabatt an einer Anmeldung; reason = Begründung bei "für Rabatt bewerben", code = eingelöster Rabattcode */
export interface RegistrationDiscountRow {
  id: string
  discountOptionId: string | null
  label: string
  amount: number
  reason: string | null
  code: string | null
}

/** Über "Meine Buchung" nachgebuchte Zusatzbuchung (RegistrationAddon) */
export interface SelfServiceAddon {
  additionalBookingId: string
  // Booked | Waitlisted | Cancelled
  status: string
  waitlistPosition: number | null
  createdAt: string
}

/** Eine Anmeldung (Ticket) in der Ticketliste */
export interface EventRegistration {
  id: string
  firstName: string
  lastName: string
  email: string
  address: string
  birthDate: string
  participantCategoryId: string
  agbAccepted: boolean
  discountLabel: string | null
  discountAmount: number | null
  // Einzelne Rabatte (Summe in discountAmount)
  discounts: RegistrationDiscountRow[]
  lateFeeAmount: number | null
  lateFeeAppliedAt: string | null
  // Fällig gebliebene Gebühr selbst stornierter Zusatzbuchungen (Storno nach der kostenfreien Stufe)
  addonCancellationFee: number | null
  // Festgeschriebener Stufenpreis (Preisstufen); der gültige Preis je Anmeldung steht in ticketPrices
  stagePriceLocked: number | null
  stageLockedOn: string | null
  stageLockedId: string | null
  stageLockedLabel: string | null
  invalidatedAt: string | null
  invalidReason: string | null
  importantInfo: string | null
  /** Einwilligung zu den Gesundheitsangaben bei der Anmeldung angekreuzt; null = keine erfasst */
  healthConsentAt?: string | null
  categoryInfo: string | null
  additionalBookingIdsJson: string | null
  characterName: string | null
  characterGroup: string | null
  characterDescription: string | null
  characterType: string | null
  characterImageUrl: string | null
  // Charakterdaten selbst anpassen: null = wie die Veranstaltung, sonst freigeschaltet (true) oder gesperrt (false)
  characterEditOverride: boolean | null
  // Letzte eigene Änderung der Person, bis die Orga sie im Verlauf abhakt
  characterChangedAt: string | null
  status: string
  transferNote: string | null
  // null ohne das Recht "Zugangscode sehen" (CryptCodeAccess)
  cryptCode: string | null
  ticketNumber: number | null
  assignedGroup: string | null
  /** Nur die von Hand gesetzte Lagergruppe; die wirksame steht in campByRegistration */
  campGroupId: string | null
  assignedRoom: string | null
  paidAmount: number | null
  createdAt: string
  isDeleted: boolean
  deletedAt: string | null
  customFieldAnswersJson: string | null
  applicationRequestedAt: string | null
  // Beginn der Zahlungsfrist (Bestätigung oder Zahlungsaufforderung von Hand), null = läuft noch nicht
  paymentPeriodStartedAt: string | null
  // Beginn der Widerrufs-/Stornofristen "seit Bestätigung"/"seit Zahlung" (null bei Altdaten)
  confirmedAt: string | null
  paidAt: string | null
  // Storno: wann, durch die Teilnehmenden selbst ("Meine Buchung"), ob in der Stufe "kostenfrei" (volle Rückzahlung;
  // Feldname aus der früheren Widerrufsfrist) und die Stornogebühr der Stufe "gegen Gebühr"
  cancelledAt: string | null
  cancelledBySelf: boolean
  cancelledAsWithdrawal: boolean
  cancellationFee: number | null
  // Ticketübertragung: angefragt (Link an die Ersatzperson), Verweise zwischen altem und neuem Ticket
  transferRequestName: string | null
  transferRequestEmail: string | null
  transferRequestedAt: string | null
  transferredFromId: string | null
  transferredToId: string | null
  // Link zum Übernahme-Formular ist verschickt und noch nicht benutzt
  transferLinkOpen: boolean
  checkedIn: boolean
  checkedInAt: string | null
  checkedOut: boolean
  checkedOutAt: string | null
  paidSurcharge: number | null
  paidDeposit: number | null
  depositReturned: number | null
  depositNote: string | null
  // Rechnungsnummer, sobald eine Rechnung erstellt wurde (bleibt danach gleich)
  invoiceNumber: string | null
  // Maßgebliche Bewerbung (zugelassen, sonst neueste angenommene, in Prüfung oder abgelehnte)
  application: ApplicationSummary | null
  // Alle Bewerbungen der Anmeldung in der Reihenfolge des Einreichens
  applications: ApplicationSummary[]
  selfServiceAddons: SelfServiceAddon[]
}

export interface AddonCapacity {
  totalCapacity: number | null
  isAvailableForSelfService: boolean
  bookedCount: number
  waitlistedCount: number
}

/** Rabattoption der Veranstaltung (zum Hinzufügen in "Bearbeiten") */
export interface TicketsDiscountOption {
  id: string
  label: string
  amount: number | null
  perCategory: boolean
  requiresReason: boolean
  categoryAmounts: Record<string, number>
}

/** Storno-Staffel eines Tickets: aktuelle Stufe und Stufen mit Ende (lastDay, time nur wenn nicht am Tagesende) */
export interface TicketCancellation {
  configured: boolean
  phase: 'Open' | 'Free' | 'Fee' | 'Transfer' | 'Closed'
  stages: { phase: 'Free' | 'Fee' | 'Transfer'; lastDay: string; time: string | null; current: boolean; past: boolean }[]
  feeType: 'Percent' | 'Fixed' | null
  feeValue: number | null
}

/** Blacklist-Treffer (BlacklistMatcher); entryId und reason nur für Admins */
export interface BlacklistHit {
  kind: 'email' | 'nameBirthDate' | 'name'
  entryId: string | null
  reason: string | null
}

/** Gültiger Ticketpreis einer Anmeldung bei Preisstufen (festgeschrieben oder heutige Stufe) */
export interface TicketPrice {
  price: number | null
  locked: boolean
  label: string | null
  endsOn: string | null
  nextPrice: number | null
  stageLockedOn: string | null
}

export interface EventRegistrationsResponse {
  title: string
  titleEn: string | null
  slug: string
  // Bewerbungsveranstaltung: eingegangene Anmeldungen belegen noch keinen Platz
  isApplicationEvent: boolean
  campGroups: CampGroup[]
  // Wirksame Lagergruppe je Anmeldung (von Hand, sonst nach der Gruppe)
  campByRegistration: Record<string, string>
  totalCapacity: number
  showFreeSlots: boolean
  freeSlots: number | null
  categories: Record<string, string>
  categoryPrices: Record<string, number>
  categoryCapacities: Record<string, number>
  additionalBookings: Record<string, string>
  additionalBookingPrices: Record<string, number>
  addonCapacities: Record<string, AddonCapacity>
  registrations: EventRegistration[]
  characterTypes: string[]
  // Raum → Bereich (Druckerei), auch für alte Zuteilungen ohne Bereich im Raumnamen
  areaByRoom: Record<string, string>
  registrationFields: RegistrationField[]
  // Zahlungsziel je Anmeldung (PaymentDue im Backend)
  paymentDue: Record<string, string | null>
  // Rabattoptionen der Veranstaltung (zum Hinzufügen in "Bearbeiten")
  discountOptions: TicketsDiscountOption[]
  // Fälliger Spätzahlerzuschlag je Anmeldung im Verzug (LateFees im Backend)
  lateFeesDue: Record<string, number>
  // Storno-Staffel je Anmeldung (CancellationSchedules im Backend)
  cancellationSchedules: Record<string, TicketCancellation>
  blacklistHits: Record<string, BlacklistHit>
  // Was die Veranstaltung für Tickets ohne eigene Einstellung erlaubt (Charakterdaten anpassen)
  characterEditByEvent: boolean
  // Deadline (Zahlungsziel + Spätzahlerzuschlag) oder Stages (Preisstufen)
  paymentPolicy: string
  // null ohne Preisstufen und ohne festgeschriebene Stufenpreise
  ticketPrices: Record<string, TicketPrice> | null
}
