import type { CampGroup } from '../../../types/campGroups'
import type { PlanShape } from '../../../utils/sitePlan/types'

// Antwort von GET /events/{slug}/distribution (PlayerDistributionController.GetDistribution)

export interface Position {
  id: string
  name: string
  sortOrder: number
  backgroundImageUrl?: string
}

export interface Room {
  id: string
  positionId?: string
  name: string
  bedCount: number
  positionDetail?: string
  sortOrder: number
  x?: number
  y?: number
}

export interface Assignment {
  id: string
  roomId: string
  registrationId: string
  slotIndex: number
}

export interface Participant {
  id: string
  firstName: string
  lastName: string
  assignedGroup?: string
  status: string
  participantCategoryName?: string
  /** Wirksame Lagergruppe: von Hand gesetzt, sonst nach der Gruppe */
  campGroupId?: string | null
  campGroupManual?: boolean
}

/** Person auf dem Lageplan (X/Y in Prozent): frei oder auf einem gezeichneten Platz (shapeId) */
export interface MapMarker {
  registrationId: string
  positionId: string
  shapeId?: string | null
  x: number
  y: number
  /** Gruppenplaner der Fläche (Detailplaner über „Meine Buchung“, nur mit Addon) */
  groupPlanner?: boolean
}

export interface DistributionData {
  markers: MapMarker[]
  campGroups: CampGroup[]
  positions: Position[]
  rooms: Room[]
  assignments: Assignment[]
  participants: Participant[]
}

// ── Nur in der Oberfläche ────────────────────────────────────────────────────

/** Gezeichneter Platz, der Teilnehmende aufnimmt */
export interface Plot {
  /** Areal und Form: Dieselbe Vorlage in zwei Arealen ergibt gleiche Form-Ids */
  key: string
  position: Position
  shape: PlanShape
  areaM2: number | null
  /** Anmeldungen auf diesem Platz */
  people: string[]
}

export interface ParticipantSection {
  /** undefined = keine Überschrift (ohne Lagergruppen), null = ohne Lagergruppe */
  camp: CampGroup | null | undefined
  count: number
  groups: [string, Participant[]][]
}

export interface RoomFormData { name: string; bedCount: number; positionId: string; positionDetail: string }

export type ViewMode = 'graphic' | 'map' | 'table'
export type MobilePane = 'participants' | 'rooms'
export type TableField = 'name' | 'gruppe' | 'lager' | 'ticket' | 'raum' | 'platz'
export type MultiFilterKey = Exclude<TableField, 'name'>

export interface TableRow {
  p: Participant
  a: Assignment | undefined
  room: Room | undefined
  areal: string | undefined
  place: string | undefined
  onMap: boolean
  camp: CampGroup | undefined
}

/** Hinweis unten im Fenster (Zimmer voll usw.). Objekt statt Text: Derselbe Hinweis noch einmal startet die Anzeigezeit neu */
export type AssignNotice = { text: string }

/** Fenster der Seite, höchstens eines offen */
export type DistributionDialog = 'groups' | 'positions' | 'rooms' | 'sync'
