// Veranstaltung: Typen, die mehrere Seiten teilen und nicht schon im großen Event-Typ (types/index.ts) stehen

/** Veranstaltung in der Admin-Liste (GET /admin/events, EventsController.GetAllAdmin) */
export interface AdminEventListItem {
  id: string
  title: string
  slug: string
  description: string | null
  startDate: string
  endDate: string
  hasTime: boolean
  isPublished: boolean
  isSecret: boolean
  isInvitationOnly: boolean
  locationId: string | null
  registrationCount: number
}

/** Charaktertyp zur Auswahl (GET /character-type-options, mit /admin auch die in Tickets ausgeblendeten) */
export interface CharacterTypeOption {
  id: string
  name: string
  showInTickets: boolean
  requiresApplication: boolean
  sortOrder: number
}

/**
 * Abschnitt der Eventseite bzw. des Anmeldeformulars (pageSectionsJson/formSectionsJson der Veranstaltung).
 * locked: Abschnitt ist Pflicht (z.B. Name & Kontakt, AGB), bleibt immer sichtbar. Fehlt er in einer älteren gespeicherten
 * Konfiguration, kommt er an den Anfang statt ans Ende (reconcileSections).
 */
export interface SectionConfigItem {
  key: string
  label: string
  visible: boolean
  sortOrder: number
  locked?: boolean
}
