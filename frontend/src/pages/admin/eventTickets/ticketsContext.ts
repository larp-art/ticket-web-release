import { createContext, useContext } from 'react'
import type { EventRegistrationsResponse } from '../../../types/registration'
import type { CampGroup } from '../../../types/campGroups'
import type { TicketRights, InfomailTemplate, InvoiceFlags } from './useEventTickets'
import type { TicketMutations } from './useTicketMutations'

export type StatusOption = { value: string; label: string; color: string }

/** Was Zeilen, Details und Fenster der Ticketverwaltung gemeinsam brauchen (statt langer Prop-Listen) */
export interface TicketsContextValue {
  slug: string
  data: EventRegistrationsResponse
  isMobile: boolean
  rights: TicketRights
  statuses: StatusOption[]
  statusMap: Record<string, StatusOption>
  infomailTemplates: InfomailTemplate[]
  invoiceFlags?: InvoiceFlags
  // Preisstufen: Eingangstag für Zahlungen, die hier erfasst werden (Standard heute, nie in der Zukunft)
  paidOn: string
  todayIso: string
  campOf: (registrationId: string) => CampGroup | undefined
  mutations: TicketMutations
  // Fenster der Seite öffnen
  openEdit: (registrationId: string) => void
  askDelete: (registrationId: string) => void
  openTestPayment: (registrationId: string) => void
  openHistory: (registrationId: string) => void
  showImage: (url: string) => void
  // Infosammlung-Vorschau: die gewählte Vorlage gilt für jedes Ticket, das man danach aufklappt
  previewTemplateId: string
  setPreviewTemplateId: (id: string) => void
}

export const TicketsContext = createContext<TicketsContextValue | null>(null)

export function useTickets(): TicketsContextValue {
  const ctx = useContext(TicketsContext)
  if (!ctx) throw new Error('useTickets nur innerhalb der Ticketverwaltung')
  return ctx
}
