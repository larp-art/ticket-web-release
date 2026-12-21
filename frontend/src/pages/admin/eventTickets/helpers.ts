import type { EventRegistration, EventRegistrationsResponse } from '../../../types/registration'
import type { CampGroup } from '../../../types/campGroups'
import { euro } from '../../../utils/money'
import { uiLocale } from '../../../utils/format'
import type { SortField } from './constants'

export const fmt = (v: number | null | undefined) => v == null ? '—' : euro(v)

export const fmtDateTime = (iso?: string) => iso
  ? new Date(iso).toLocaleString(uiLocale(), { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
  : '?'

/** Heutiger Tag als yyyy-mm-dd (Ortszeit) */
export function todayIsoDay() {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

export function localDay(iso: string): Date {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
  return new Date(y, m - 1, d)
}

// Bei der Anmeldung gewählte Zusatzbuchungen (JSON-Liste an der Anmeldung)
export function registrationAddonIds(r: Pick<EventRegistration, 'additionalBookingIdsJson'>): string[] {
  if (!r.additionalBookingIdsJson) return []
  try { return JSON.parse(r.additionalBookingIdsJson) as string[] } catch { return [] }
}

/** Datei aus einer Blob-Antwort herunterladen */
export function downloadBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = fileName
  a.click()
  URL.revokeObjectURL(url)
}

// Bewerbungen eines Tickets: Ist eine zugelassen, ist nichts mehr offen. Sonst kann neben einer angenommenen noch eine auf ihre
// Prüfung warten, dann gilt beides, damit sie nicht untergeht.
export function ticketApplications(r: EventRegistration) {
  const apps = r.applications ?? (r.application ? [r.application] : [])
  const admitted = apps.some(a => a.isAdmitted)
  return {
    admitted,
    pending: !admitted && apps.some(a => a.status === 'Pending'),
    admissionOpen: !admitted && apps.some(a => a.status === 'Accepted'),
  }
}

export type OverdueLevel = 'none' | 'warning' | 'critical'

export function getPaymentOverdueLevel(reg: EventRegistration, dueDate: Date | null): OverdueLevel {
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

/** Preis, Rabatt und Zahlungsstand einer Anmeldung (Zeile und Details) */
export function registrationPrice(reg: EventRegistration, data: EventRegistrationsResponse) {
  const additionalIds = registrationAddonIds(reg)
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
  return { additionalIds, stagePrice, ticketPrice, discount, endPrice, paidExtras, paidTowardsPrice, fullyPaid }
}
export type RegistrationPrice = ReturnType<typeof registrationPrice>

/** Anzahl der Anmeldungen je Ticketkategorie, die die Bedingung erfüllen */
export function countByCategory(registrations: EventRegistration[] | undefined, include: (r: EventRegistration) => boolean) {
  const counts: Record<string, number> = {}
  registrations
    ?.filter(include)
    .forEach(r => { counts[r.participantCategoryId] = (counts[r.participantCategoryId] ?? 0) + 1 })
  return counts
}

export type AddonSource = 'all' | 'initial' | 'rebooked'

export interface TicketFilters {
  search: string
  status: string
  app: string
  // Nur Tickets mit offener Markierung "Charakter geändert"
  character: boolean
  group: string
  camp: string
  room: string
  category: string
  // Zusatzbuchung: '' = alle; sonst nur Tickets mit dieser Zusatzbuchung — wahlweise nur die nachgebuchten (über "Meine Buchung")
  addon: string
  addonSource: AddonSource
  showDeleted: boolean
  blacklist: boolean
  sortBy: SortField
  sortDir: 'asc' | 'desc'
}

export const INITIAL_FILTERS: TicketFilters = {
  search: '', status: 'all', app: 'all', character: false, group: '', camp: '', room: '', category: '',
  addon: '', addonSource: 'all', showDeleted: false, blacklist: false, sortBy: 'date', sortDir: 'desc',
}

export function filterRegistrations(data: EventRegistrationsResponse, f: TicketFilters, campOf: (id: string) => CampGroup | undefined) {
  return data.registrations.filter(r => {
    if (r.isDeleted && !f.showDeleted) return false
    const q = f.search.toLowerCase()
    const matchSearch = !f.search
      || r.firstName.toLowerCase().includes(q)
      || r.lastName.toLowerCase().includes(q)
    const matchStatus = f.status === 'all' || r.status === f.status
    const matchGroup = (!f.group || (r.assignedGroup ?? '') === f.group)
      && (!f.camp || (f.camp === 'none' ? !campOf(r.id) : campOf(r.id)?.id === f.camp))
    const matchRoom = !f.room || (r.assignedRoom ?? '') === f.room
    const matchCategory = !f.category || r.participantCategoryId === f.category
    const addonInitial = !!f.addon && registrationAddonIds(r).includes(f.addon)
    const addonRebooked = !!f.addon && (r.selfServiceAddons ?? []).some(sa => sa.additionalBookingId === f.addon)
    const matchAddon = !f.addon
      || (f.addonSource === 'all' && (addonInitial || addonRebooked))
      || (f.addonSource === 'initial' && addonInitial)
      || (f.addonSource === 'rebooked' && addonRebooked)
    const requestedNotSubmitted = !r.application && !!r.applicationRequestedAt
    const matchApp = f.app === 'all'
      || (f.app === 'none' && !r.application && !r.applicationRequestedAt)
      || (f.app === 'Pending' && (ticketApplications(r).pending || requestedNotSubmitted))
      || (f.app === 'AdmissionOpen' && ticketApplications(r).admissionOpen)
      || (f.app === 'Admitted' && ticketApplications(r).admitted)
      || (f.app === 'Rejected' && r.application?.status === 'Rejected')
    const matchBlacklist = !f.blacklist || !!data.blacklistHits?.[r.id]
    const matchCharacter = !f.character || !!r.characterChangedAt
    return matchSearch && matchStatus && matchGroup && matchRoom && matchCategory && matchApp && matchAddon && matchBlacklist && matchCharacter
  })
}

export function sortRegistrations(list: EventRegistration[], f: TicketFilters, categories: Record<string, string>) {
  // Nur nachgebuchte: die jüngste Nachbuchung zuerst — so sieht man, wer zuletzt (über die Grenze) gebucht hat.
  const rebookedAt = (r: EventRegistration) => (r.selfServiceAddons ?? []).find(sa => sa.additionalBookingId === f.addon)?.createdAt ?? ''
  return [...list].sort((a, b) => {
    if (f.addon && f.addonSource === 'rebooked') return rebookedAt(b).localeCompare(rebookedAt(a))
    let cmp = 0
    switch (f.sortBy) {
      case 'name':     cmp = `${a.lastName}${a.firstName}`.localeCompare(`${b.lastName}${b.firstName}`, uiLocale()); break
      case 'category': cmp = (categories[a.participantCategoryId] ?? '').localeCompare(categories[b.participantCategoryId] ?? '', uiLocale()); break
      case 'group':    cmp = (a.assignedGroup ?? '￿').localeCompare(b.assignedGroup ?? '￿', uiLocale()); break
      case 'room':     cmp = (a.assignedRoom ?? '￿').localeCompare(b.assignedRoom ?? '￿', uiLocale()); break
      case 'status':   cmp = a.status.localeCompare(b.status); break
      case 'date':     cmp = new Date(a.createdAt).getTime() - new Date(b.createdAt).getTime(); break
    }
    return f.sortDir === 'asc' ? cmp : -cmp
  })
}
