import { useMemo } from 'react'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../../../api/client'
import type { EventRegistrationsResponse } from '../../../types/registration'
import { useMyPermissions, type MyPermissions } from '../../../hooks/useMyPermissions'
import { EventRight, useEventAccess, useGlobalRoles } from '../../../hooks/useEventAccess'
import { countByCategory } from './helpers'

export type InfomailTemplate = { id: string; name: string }
export type InvoiceFlags = { invoicesEnabled: boolean; receiptsEnabled: boolean }

/** Daten der Ticketverwaltung einer Veranstaltung */
export function useEventTickets(slug: string) {
  const { data, isLoading } = useQuery<EventRegistrationsResponse>({
    queryKey: ['event-tickets', slug],
    queryFn: () => apiClient.get<EventRegistrationsResponse>(`/events/${slug}/registrations`).then(r => r.data),
    // Änderungen aus der Check-In-App und von anderen Personen erscheinen ohne Neuladen
    refetchInterval: 15_000,
  })

  // Feingranulare, kategoriebasierte Berechtigungen (Status ändern / als bezahlt markieren /
  // Bewerbungen verwalten können pro Rolle auf einzelne Ticketkategorien beschränkt sein)
  const { data: perms } = useMyPermissions()
  const access = useEventAccess()

  // Rechnung/Quittung (Einstellungen → Tickets) — Knöpfe nur, wenn eingeschaltet und mit dem Recht für Zahlungen
  const { data: invoiceFlags } = useQuery<InvoiceFlags>({
    queryKey: ['invoice-flags'],
    queryFn: () => apiClient.get('/invoices/flags').then(r => r.data),
  })

  const { data: groupList = [] } = useQuery<string[]>({
    queryKey: ['groups'],
    queryFn: () => apiClient.get<string[]>('/groups').then(r => r.data),
  })

  const { data: infomailTemplates = [] } = useQuery<InfomailTemplate[]>({
    queryKey: ['infomail-templates'],
    queryFn: () => apiClient.get<InfomailTemplate[]>('/infomails/templates').then(r => r.data),
    enabled: !!perms?.canManageInfomails || access.has(slug, EventRight.Infomails),
  })

  return { data, isLoading, perms, invoiceFlags, groupList, infomailTemplates }
}

/** Was die angemeldete Person in der Ticketverwaltung dieser Veranstaltung darf */
export function useTicketRights(slug: string, perms: MyPermissions | undefined) {
  const roles = useGlobalRoles()
  const access = useEventAccess()
  const categoryAllows = (categoryId: string, perm: (p: MyPermissions['ticketPermissions'][number]) => boolean) =>
    !!perms?.ticketPermissions.some(p => p.categoryId === categoryId && perm(p))
  return {
    // Muss mit den Authorize-Attributen der statisch geschützten Registrations-Endpunkte übereinstimmen
    // (Bearbeiten/Löschen/Wiederherstellen/Mails erneut senden/Bewerbung anfordern/Charaktertyp ändern = Admin,Registrar,Ticketverwaltung)
    canWrite: roles.some(r => ['Admin', 'Registrar', 'Ticketverwaltung'].includes(r)) || access.has(slug, EventRight.Tickets),
    // Überbuchen (Warteliste -> bestätigt bei voller Kategorie) dürfen nur Admin und Eventmanager — der Server prüft das auch
    canOverbook: roles.some(r => r === 'Admin' || r === 'EventManager') || access.has(slug, EventRight.Admin),
    // Infomail an eine einzelne Person (Versand nur Admin, wie der Broadcast)
    canSendInfomail: roles.includes('Admin') || access.has(slug, EventRight.Infomails),
    // DSGVO-Auskunft wie der Server: Rolle mit Schreibzugriff und "Bestätigen & Stornieren (alle)" oder Admin
    canExportData: !!(perms?.isAdmin || perms?.canManageAllRegistrations),
    staff: access.staff,
    canChangeStatus: (categoryId: string) =>
      !!perms && (perms.canManageAllRegistrations || categoryAllows(categoryId, p => p.canConfirm || p.canCancel)),
    canChangePayment: (categoryId: string) =>
      !!perms && (perms.canManageAllPayments || categoryAllows(categoryId, p => p.canMarkPaid)),
    canReviewApplication: (categoryId: string) =>
      !!perms && (perms.canManageAllApplications || categoryAllows(categoryId, p => p.canManageApplications)),
  }
}
export type TicketRights = ReturnType<typeof useTicketRights>

/** Belegte, eingegangene und wartende Plätze je Kategorie */
export function useCategoryCounts(data: EventRegistrationsResponse | undefined) {
  const registrations = data?.registrations
  // Bewerbungsveranstaltung: "Eingegangen" belegt noch keinen Platz, erst die Zulassung bestätigt das Ticket (wie der Server)
  const applicationEvent = data?.isApplicationEvent ?? false
  // Belegte Plätze je Kategorie — Tickets auf der Warteliste belegen keinen Platz und werden getrennt gezählt
  const booked = useMemo(() => countByCategory(registrations, r =>
    !r.isDeleted && r.status !== 'Cancelled' && r.status !== 'Transferred' && r.status !== 'Waitlisted'
    && !(applicationEvent && r.status === 'Pending')), [registrations, applicationEvent])
  // Status "Eingegangen": belegt schon einen Platz, kann aber noch ohne Bestätigung bleiben.
  // Platzanzeige: bestätigt (belegt ohne diese) / alle nicht stornierten samt Warteliste / Plätze
  const pending = useMemo(() => countByCategory(registrations, r => !r.isDeleted && r.status === 'Pending'), [registrations])
  const waitlisted = useMemo(() => countByCategory(registrations, r => !r.isDeleted && r.status === 'Waitlisted'), [registrations])
  return { applicationEvent, booked, pending, waitlisted }
}
export type CategoryCounts = ReturnType<typeof useCategoryCounts>
