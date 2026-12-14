// Pastellfarben für dunkle Themes, gesättigte Dunkelfarben für helles Theme
export const STATUS_COLORS_DARK: Record<string, string> = {
  Pending:        'var(--ac-fg-attention)',
  Confirmed:      'var(--ac-fg-info)',
  Waitlisted:     'var(--ac-fg-warning-bright)',
  Paid:           'var(--ac-fg-success)',
  PartialPayment: 'var(--ac-fg-success-soft)',
  Cancelled:      'var(--ac-fg-danger-strong)',
  Transferred:    'var(--ac-fg-info-soft)',
}
export const STATUS_COLORS_LIGHT: Record<string, string> = {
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
export const STATUS_VALUES = ['Pending', 'Confirmed', 'Waitlisted', 'Paid', 'PartialPayment', 'Cancelled', 'Transferred']

// Blacklist-Markierung: rot, solange nicht bestätigt; gelb, wenn die Orga trotz Treffer bestätigt hat (auch bezahlt/angezahlt)
const BLACKLIST_RED = { badge: '#b01818', badgeText: '#fff', border: '#c03030', noticeBg: 'var(--ac-danger-bg-strong)', noticeText: 'var(--ac-fg-danger-soft)', link: '#ffb0b0', muted: 'var(--ac-fg-danger)' }
const BLACKLIST_YELLOW = { badge: 'var(--ac-warning-solid)', badgeText: 'var(--ac-fg-on-warning)', border: 'var(--ac-warning-solid)', noticeBg: 'var(--ac-warning-bg-strong)', noticeText: 'var(--ac-fg-warning-soft)', link: 'var(--ac-fg-warning-bright)', muted: 'var(--ac-fg-warning)' }
export const blacklistColors = (status: string) =>
  status === 'Confirmed' || status === 'Paid' || status === 'PartialPayment' ? BLACKLIST_YELLOW : BLACKLIST_RED
// Für diese Status vergibt der Server eine neue Rechnungsnummer (InvoiceService.InvoiceableStatuses)
export const INVOICEABLE_STATUSES = ['Confirmed', 'PartialPayment', 'Paid']

export const APP_COLORS_DARK: Record<string, string> = {
  Pending:  'var(--ac-fg-warning)',
  Accepted: 'var(--ac-fg-success)',
  Rejected: 'var(--ac-fg-danger-strong)',
}
export const APP_COLORS_LIGHT: Record<string, string> = {
  Pending:  '#8a6000',
  Accepted: '#1a6a1a',
  Rejected: '#bb1111',
}

export const sel = 'px-2 py-1.5 bg-admin-surface border border-admin-border rounded text-admin-text text-[0.85rem] cursor-pointer'

// Spalten der Ticketliste (Kopfzeile und Zeilen am Desktop)
export const COLS = '262px 125px 150px 145px 62px 94px 80px'

export type SortField = 'name' | 'category' | 'group' | 'room' | 'status' | 'date'

export interface EditForm {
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
