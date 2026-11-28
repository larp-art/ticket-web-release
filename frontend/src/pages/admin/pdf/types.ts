export interface Registration {
  id: string
  firstName: string
  lastName: string
  assignedRoom?: string
  assignedGroup?: string
  characterName?: string
  characterType?: string
  participantCategoryId: string
  status: string
  ticketNumber?: number
  isDeleted?: boolean
}

export const STATUS_LABELS: Record<string, string> = {
  Pending: 'Eingegangen',
  Confirmed: 'Bestätigt',
  Waitlisted: 'Warteliste',
  Paid: 'Bezahlt',
  PartialPayment: 'Teilzahlung',
}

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
