import { ADMIN_ROLES, useAuth } from '../context/AuthContext'
import { useMyPermissions } from './useMyPermissions'

/** Rechte einer Freigabe (Server: EventRights). Eine Freigabe enthält immer View, Admin enthält alle. */
export const EventRight = {
  View: 1, Edit: 2, Tickets: 4, Applications: 8, Payments: 16, Distribution: 32, Infomails: 64, CheckIn: 128, Admin: 256,
} as const

/** Reicht für die Ticketliste einer Veranstaltung */
export const TICKET_LIST_RIGHTS = EventRight.Tickets | EventRight.Applications | EventRight.Payments
/** Reicht für den Postausgang */
export const OUTBOX_RIGHTS = TICKET_LIST_RIGHTS | EventRight.Infomails

/**
 * Wirksame Rollen: ohne die, die nur für bestimmte Veranstaltungen zuständig sind. Für sie zählen nur die Freigaben.
 * Das Token kennt die Zuständigkeit nicht, daher bis zum Laden der Rechte alle Rollen. Der Server prüft ohnehin selbst.
 */
export function useGlobalRoles(): string[] {
  const { user } = useAuth()
  return useMyPermissions().data?.globalRoles ?? user?.roles ?? []
}

/** Rechte aus den Freigabelisten. Rollen für alle Veranstaltungen kommen dazu und werden getrennt geprüft. */
export function useEventAccess() {
  const { data, isLoading } = useMyPermissions()
  const list = data?.eventAccess ?? []
  const staff = useGlobalRoles().some(r => ADMIN_ROLES.includes(r))

  /** Hat die Person eins der Rechte (Bitmaske) in der Veranstaltung? Veranstaltung als Id oder slug. */
  const has = (event: string | undefined, anyOf: number) =>
    !!event && list.some(a => (a.eventId === event || a.slug === event) && (a.rights & anyOf) !== 0)

  return {
    isLoading,
    has,
    /** Hat die Person eins der Rechte in irgendeiner Veranstaltung? */
    hasAny: (anyOf: number) => list.some(a => (a.rights & anyOf) !== 0),
    /** Für Übersichten: mit einer Admin-Rolle für alle Veranstaltungen alles, sonst nur Veranstaltungen mit einem der Rechte */
    shows: (eventId: string, anyOf: number) => staff || has(eventId, anyOf),
    /** Mit einer eingebauten Admin-Rolle für alle Veranstaltungen im Backend */
    staff,
    /** Kommt (auch) über Freigaben oder das Recht "Veranstaltungen anlegen" ins Backend */
    hasEventArea: list.length > 0 || !!data?.canCreateEvents,
  }
}
