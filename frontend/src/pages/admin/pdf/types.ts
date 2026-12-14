import type { EventRegistration } from '../../../types/registration'

// Was Raumzettel und Listen der Druckerei von einer Anmeldung brauchen (Ausschnitt aus GET /events/{slug}/registrations)
export type PrintRegistration = Pick<EventRegistration,
  'id' | 'firstName' | 'lastName' | 'assignedRoom' | 'assignedGroup' | 'characterName' | 'characterType'
  | 'participantCategoryId' | 'status' | 'ticketNumber' | 'isDeleted'>

// Daten für Rechnung bzw. Quittung (InvoiceDocumentDto im Backend, InvoiceService)
export interface InvoiceLine { name: string; amount: number; isDeposit: boolean }
export interface InvoiceData {
  kind: 'invoice' | 'receipt'
  invoiceNumber: string | null
  date: string
  issuer: { name: string | null; address: string | null; taxNumber: string | null; vatId: string | null; contact: string | null }
  logoUrl: string | null
  taxNote: string | null
  footerText: string | null
  recipient: { name: string; address: string | null; email: string }
  event: { title: string; startDate: string; endDate: string }
  ticketNumber: number | null
  category: string | null
  status: string
  lines: InvoiceLine[]
  total: number
  paid: number
  outstanding: number
  dueDate: string | null
  bank: { accountHolder: string; iban: string; bic: string | null; bank: string | null; reference: string | null } | null
  payment: { received: number; towardsPrice: number; surcharge: number; deposit: number; method: string | null } | null
}
