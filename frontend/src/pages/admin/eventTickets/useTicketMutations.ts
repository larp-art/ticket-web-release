import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { errorText } from '../../../utils/errorText'
import { useDialogs } from '../../../components/ui/DialogProvider'
import type { EventRegistrationsResponse } from '../../../types/registration'
import type { CategoryCounts } from './useEventTickets'
import { fmtDateTime } from './helpers'

/** Fehler zeigen und die Liste neu laden */
export function useOnActionError(slug: string) {
  const { t } = useTranslation()
  const { alert } = useDialogs()
  const qc = useQueryClient()
  return (err: unknown) => {
    void alert(errorText(err) ?? t('admin.eventTickets.actionFailed'))
    qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
  }
}

/** Gruppe einer Anmeldung (je Zeile, damit die Zeile ihre Eingabe nach dem Speichern zurücksetzen kann) */
export function useGroupMutation(slug: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, assignedGroup }: { id: string; assignedGroup: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/assigned-group`, { assignedGroup }),
    // Nach dem Neuladen gilt wieder der Wert vom Server (z. B. in der Schreibweise der Gruppenliste)
    onSuccess: async () => {
      qc.invalidateQueries({ queryKey: ['groups'] })
      await qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
    },
  })
}

/** Gezahlter Betrag (je Zeile). receivedOn: Eingangstag nur dieser Anmeldung (Feld in den Details); ohne Angabe gilt das
 *  Datum oben über der Liste */
export function usePaidMutation(slug: string, paymentPolicy: string | undefined, paidOn: string) {
  const qc = useQueryClient()
  const onActionError = useOnActionError(slug)
  return useMutation({
    onError: onActionError,
    mutationFn: ({ id, paidAmount, receivedOn }: { id: string; paidAmount: number | null; receivedOn?: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/paid-amount`,
        paymentPolicy === 'Stages' ? { paidAmount, paidOn: receivedOn ?? (paidOn || null) } : { paidAmount }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] }),
  })
}

/** Gemeinsame Aktionen der Ticketverwaltung (Status, Check-In, Bewerbungen, Spätzahlung …) */
export function useTicketMutations(slug: string, data: EventRegistrationsResponse | undefined, counts: CategoryCounts, canOverbook: boolean) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { alert, confirm } = useDialogs()
  const onActionError = useOnActionError(slug)
  const invalidate = () => qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
  const invalidateWithOutbox = () => {
    invalidate()
    qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
  }

  const status = useMutation({
    mutationFn: ({ id, status, transferNote }: { id: string; status: string; transferNote?: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/status`, { status, transferNote }),
    onSuccess: () => {
      invalidate()
      qc.invalidateQueries({ queryKey: ['registration-mails', slug] })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
    onError: (err: unknown) => {
      const msg = errorText(err)
      if (msg) void alert(msg)
      invalidate()
    },
  })

  // Direktes Einchecken aus der Ticketverwaltung (blaues "E"-Flag) — derselbe Endpunkt wie
  // die Check-In-Ansicht/Offline-App, inkl. serverseitigem Bezahlt-Gate (409, falls der
  // Status zwischenzeitlich nicht mehr "Paid" ist).
  const checkin = useMutation({
    mutationFn: (id: string) => apiClient.post(`/checkin/${slug}/participants/${id}/checkin`),
    onSuccess: invalidate,
    onError: (err: unknown) => { void alert(errorText(err) ?? t('admin.eventTickets.checkinFailed')) },
  })

  const camp = useMutation({
    mutationFn: ({ id, campGroupId }: { id: string; campGroupId: string | null }) =>
      apiClient.put(`/events/${slug}/camp-groups/registrations/${id}`, { campGroupId }),
    onSuccess: invalidate,
  })

  const charType = useMutation({
    mutationFn: ({ id, characterType }: { id: string; characterType: string }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/character-type`, { characterType }),
    onSuccess: invalidate,
  })

  const characterEdit = useMutation({
    mutationFn: ({ id, override }: { id: string; override: boolean | null }) =>
      apiClient.patch(`/events/${slug}/registrations/${id}/character-edit`, { override }),
    onSuccess: invalidate,
    onError: () => { void alert(t('admin.characterHistory.editFailed')) },
  })

  const review = useMutation({
    onError: onActionError,
    mutationFn: ({ appId, ...request }: { appId: string; decision: string; note?: string; admit?: boolean }) =>
      apiClient.patch(`/character-applications/${appId}/status`, request),
    onSuccess: invalidate,
  })
  const admission = useMutation({
    onError: onActionError,
    mutationFn: ({ appId, admitted }: { appId: string; admitted: boolean }) =>
      apiClient.put(`/character-applications/${appId}/admission`, { admitted }),
    onSuccess: invalidate,
  })

  const lateFee = useMutation({
    onError: onActionError,
    mutationFn: (id: string) => apiClient.post<{ mailQueued: boolean }>(`/events/${slug}/registrations/${id}/late-fee`),
    onSuccess: res => {
      invalidateWithOutbox()
      if (!res.data.mailQueued) void alert(t('admin.eventTickets.lateFeeNoMail'))
    },
  })
  const removeLateFee = useMutation({
    onError: onActionError,
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/registrations/${id}/late-fee`),
    onSuccess: invalidateWithOutbox,
  })
  const invalidateTicket = useMutation({
    onError: onActionError,
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiClient.post(`/events/${slug}/registrations/${id}/invalidate`, { reason, sendEmail: true }),
    onSuccess: invalidateWithOutbox,
  })

  const restore = useMutation({
    onError: onActionError,
    mutationFn: (id: string) => apiClient.post(`/events/${slug}/registrations/${id}/restore`),
    onSuccess: invalidate,
  })

  // Nachgebuchte Zusatzbuchung entfernen bzw. Stornogebühr einer Zusatzbuchung erlassen
  const removeRebooking = (registrationId: string, addonId: string) =>
    apiClient.delete(`/events/${slug}/registrations/${registrationId}/selfservice-addons/${addonId}`).then(invalidate)
  const waiveAddonCancellationFee = (registrationId: string) =>
    apiClient.delete(`/events/${slug}/registrations/${registrationId}/addon-cancellation-fee`).then(invalidate)

  async function changeStatus(reg: { id: string; status: string; participantCategoryId: string }, newStatus: string) {
    const applicationEvent = counts.applicationEvent
    const occupies = !['Waitlisted', 'Cancelled', 'Transferred'].includes(newStatus) && !(applicationEvent && newStatus === 'Pending')
    const cap = data?.categoryCapacities?.[reg.participantCategoryId]
    const booked = counts.booked[reg.participantCategoryId] ?? 0
    const takesNewPlace = reg.status === 'Waitlisted' || (applicationEvent && reg.status === 'Pending')
    if (takesNewPlace && occupies && cap != null && booked >= cap) {
      const name = data?.categories[reg.participantCategoryId] ?? ''
      if (!canOverbook) { await alert(t('admin.eventTickets.overbookNotAllowed', { name, booked, cap })); return }
      if (!(await confirm(t('admin.eventTickets.overbookConfirm', { name, booked, cap })))) return
    }
    status.mutate({ id: reg.id, status: newStatus })
  }

  // Überbuchte Zusatzbuchung: die zuletzt gebuchten über der Grenze auf die Warteliste der Zusatzbuchung (mit Rückfrage und Namen)
  async function resolveAddonOverbooking(addonId: string, name: string) {
    try {
      const { data: over } = await apiClient.get<{ firstName: string; lastName: string; rebooked: boolean; bookedAt: string; status: string }[]>(
        `/events/${slug}/registrations/addon-overbooking/${addonId}`)
      if (over.length === 0) return
      const list = over.map(h => `• ${h.firstName} ${h.lastName} — ${h.rebooked ? t('admin.eventTickets.rebookedOn', { date: fmtDateTime(h.bookedAt) }) : t('admin.eventTickets.addonAtRegistration', { date: fmtDateTime(h.bookedAt) })}${h.status === 'Paid' ? ` (${t('admin.eventTickets.addonResolvePaid')})` : ''}`).join('\n')
      if (!(await confirm(t('admin.eventTickets.addonResolveConfirm', { name, count: over.length, list })))) return
      await apiClient.post(`/events/${slug}/registrations/addon-overbooking/${addonId}/resolve`)
      invalidate()
    } catch (err: unknown) {
      void alert(errorText(err) ?? t('admin.eventTickets.addonResolveFailed'))
    }
  }

  return {
    status, checkin, camp, charType, characterEdit, review, admission, lateFee, removeLateFee, invalidateTicket, restore,
    removeRebooking, waiveAddonCancellationFee, changeStatus, resolveAddonOverbooking,
  }
}
export type TicketMutations = ReturnType<typeof useTicketMutations>
