/** Lagergruppe einer Veranstaltung (api/events/{slug}/camp-groups) */
export interface CampGroup {
  id: string
  name: string
  /** #rrggbb */
  color: string
  /** Schlüssel aus utils/campSymbols.ts */
  symbol?: string | null
  /** Eigenes Wappen, hat Vorrang vor dem Symbol */
  imageUrl?: string | null
  sortOrder: number
  /** Namen der zugeordneten Gruppen */
  groups: string[]
}

export interface CampGroupsData {
  campGroups: CampGroup[]
  /** Zugeteilte Gruppen der Veranstaltung mit der Zahl der Personen */
  groups: { name: string; count: number; campGroupId?: string | null }[]
  /** Personen je Lagergruppe, einschließlich einzeln zugeordneter */
  memberCounts: Record<string, number>
}
