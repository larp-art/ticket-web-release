import type { DragEvent } from 'react'
import type { Participant, RoomFormData } from './types'

// Bild schon vor dem Hochladen abgelehnt, message ist der Text für die Seite
export class UploadRejected extends Error {}

export const plotKey = (positionId: string, shapeId: string) => `${positionId}/${shapeId}`
/** Breite eines gezeichneten Plans bei 100 % */
export const PLAN_WIDTH = 1150

export const EMPTY_ROOM_FORM: RoomFormData = { name: '', bedCount: 2, positionId: '', positionDetail: '' }

// Zieh-Art eines Zimmers (Lageplan, Ablage) und zum Umsortieren der geöffneten Zimmer in der Kartenansicht (darf nicht als
// Person in ein Bett fallen)
export const ROOM_DRAG_TYPE = 'application/x-room-id'
export const OPEN_ROOM_DRAG_TYPE = 'application/x-open-room'

// Markiertes Zimmer (blau) und Suchtreffer (orange): Rahmen in der Farbe plus farbiger Ring, darum eine helle und eine dunkle
// Linie, damit er auf jedem Hintergrund (auch auf einem gleichfarbigen Grundriss) sichtbar bleibt; der Schein kommt nur dazu.
// Als Schatten statt breiterem Rahmen, damit sich nichts verschiebt.
export const SELECTED_COLOR = 'var(--ac-accent)'
export const SEARCH_COLOR = 'var(--ac-warning-light)'
export function markShadow(color: string): string {
  return `0 0 0 2px ${color}, 0 0 0 3px rgba(255,255,255,0.9), 0 0 0 5px rgba(0,0,0,0.85), 0 0 18px 6px color-mix(in srgb, ${color} 60%, transparent)`
}
// Farbe der Markierung: Auswahl vor Suchtreffer
export function markColor(selected: boolean | undefined, searchHit: boolean): string | null {
  return selected ? SELECTED_COLOR : searchHit ? SEARCH_COLOR : null
}

/** Wird gerade eine Person gezogen (und nicht ein Zimmer oder ein geöffnetes Zimmer umsortiert)? */
export function isPersonDrag(e: DragEvent, dragRegId: string | null): boolean {
  return !!dragRegId && !e.dataTransfer.types.includes(ROOM_DRAG_TYPE) && !e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)
}

export function matchesSearch(p: Participant | undefined, term: string): boolean {
  return !!p && !!term && `${p.firstName} ${p.lastName}`.toLowerCase().includes(term.toLowerCase())
}
