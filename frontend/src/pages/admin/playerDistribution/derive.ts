import type { CampGroup } from '../../../types/campGroups'
import { groupKey } from '../../../utils/groupColors'
import { areaM2 } from '../../../utils/sitePlan/geometry'
import { takesPeople, type SitePlanDoc } from '../../../utils/sitePlan/types'
import { uiLocale } from '../../../utils/format'
import { plotKey } from './helpers'
import type { TileMode } from './tiles'
import type {
  Assignment, DistributionData, MapMarker, MultiFilterKey, Participant, ParticipantSection, Plot, Position, Room, TableField, TableRow,
} from './types'

// Reine Ableitungen aus den geladenen Daten (Gruppieren, Sortieren, Filtern), ohne React

/** Gezeichnete Plätze aller Areale samt den Personen darauf */
export function buildPlots(markers: MapMarker[], positions: Position[], plans: Map<string, SitePlanDoc>): Plot[] {
  const people = new Map<string, string[]>()
  for (const m of markers) {
    if (!m.shapeId) continue
    const key = plotKey(m.positionId, m.shapeId)
    people.set(key, [...(people.get(key) ?? []), m.registrationId])
  }
  return positions.flatMap(position => {
    const doc = plans.get(position.id)
    return (doc?.shapes ?? []).filter(takesPeople).map(shape => {
      const key = plotKey(position.id, shape.id)
      return { key, position, shape, areaM2: areaM2(shape, doc!.unitsPerMeter), people: people.get(key) ?? [] }
    })
  })
}

function byGroup(people: Participant[]): [string, Participant[]][] {
  // Verschiedene Schreibweisen desselben Namens zusammen, angezeigt wird die erste
  const groups = new Map<string, [string, Participant[]]>()
  people.forEach(p => {
    const key = groupKey(p.assignedGroup)
    if (!groups.has(key)) groups.set(key, [p.assignedGroup?.trim() ?? '', []])
    groups.get(key)![1].push(p)
  })
  return [...groups.values()].sort(([a], [b]) => {
    if (!a && b) return 1; if (a && !b) return -1; return a.localeCompare(b, uiLocale())
  })
}

/** Teilnehmerliste: je Lagergruppe ein Abschnitt (ohne Lagergruppen-Darstellung nur einer), darin nach Gruppen */
export function buildSections(people: Participant[], camps: Map<string, CampGroup>, tileMode: TileMode): ParticipantSection[] {
  if (tileMode === 'group') return [{ camp: undefined, count: people.length, groups: byGroup(people) }]
  return [...camps.values(), null]
    .map(camp => {
      const members = people.filter(p => (p.campGroupId ?? null) === (camp?.id ?? null))
      return { camp, count: members.length, groups: byGroup(members) }
    })
    .filter(s => s.count > 0)
}

export interface AreaGroup { position?: Position; rooms: Room[]; plots: Plot[] }

/** Blockansicht: Zimmer und Plätze je Areal, Zimmer ohne Areal am Ende */
export function buildRoomsByPosition(data: DistributionData, plots: Plot[]): AreaGroup[] {
  const posMap = new Map<string | null, Room[]>()
  posMap.set(null, [])
  data.positions.forEach(p => posMap.set(p.id, []))
  data.rooms.forEach(r => {
    const key = r.positionId ?? null
    if (!posMap.has(key)) posMap.set(key, [])
    posMap.get(key)!.push(r)
  })
  const result: AreaGroup[] = []
  data.positions.forEach(p => {
    const rooms = posMap.get(p.id) ?? []
    const own = plots.filter(x => x.position.id === p.id).sort((a, b) => a.shape.name.localeCompare(b.shape.name, uiLocale(), { numeric: true }))
    if (rooms.length > 0 || own.length > 0) result.push({ position: p, rooms, plots: own })
  })
  const unpositioned = posMap.get(null) ?? []
  if (unpositioned.length > 0) result.push({ position: undefined, rooms: unpositioned, plots: [] })
  return result
}

/** Auswahl in den Spaltenfiltern der Tabelle */
export function buildTableOptions(data: DistributionData, plots: Plot[]): Record<MultiFilterKey, string[]> {
  return {
    gruppe: [...new Set(data.participants.map(p => p.assignedGroup).filter((g): g is string => !!g))].sort(),
    lager:  data.campGroups.map(c => c.name),
    ticket: [...new Set(data.participants.map(p => p.participantCategoryName).filter((t): t is string => !!t))].sort(),
    raum:   [...new Set([...data.rooms.map(r => r.name), ...plots.map(p => p.shape.name)])].filter(Boolean).sort((a, b) => a.localeCompare(b, uiLocale(), { numeric: true })),
    platz:  [...new Set(data.positions.map(p => p.name))].sort(),
  }
}

export interface TableLookups {
  assignmentByReg: Map<string, Assignment>
  markerByReg: Map<string, MapMarker>
  plotMap: Map<string, Plot>
  camps: Map<string, CampGroup>
  roomMap: Map<string, Room>
  positionMap: Map<string, Position>
}

export interface TableFilters {
  sortField: TableField | null
  sortDir: 'asc' | 'desc'
  name: string
  multi: Record<MultiFilterKey, string[]>
}

/** Zeilen der Tabelle, gefiltert und sortiert */
export function buildTableRows(data: DistributionData, lookups: TableLookups, filters: TableFilters): TableRow[] {
  const { assignmentByReg, markerByReg, plotMap, camps, roomMap, positionMap } = lookups
  let rows: TableRow[] = data.participants.map(p => {
    const a = assignmentByReg.get(p.id)
    const room = a ? roomMap.get(a.roomId) : undefined
    const marker = markerByReg.get(p.id)
    const positionId = room ? room.positionId : marker?.positionId
    const areal = positionId ? positionMap.get(positionId)?.name : undefined
    const plot = marker?.shapeId ? plotMap.get(plotKey(marker.positionId, marker.shapeId)) : undefined
    return { p, a, room, areal, place: room?.name ?? (plot ? plot.shape.name || plot.position.name : undefined), onMap: !!marker, camp: p.campGroupId ? camps.get(p.campGroupId) : undefined }
  })
  if (filters.name) {
    const q = filters.name.toLowerCase()
    rows = rows.filter(r => `${r.p.firstName} ${r.p.lastName}`.toLowerCase().includes(q))
  }
  const mf = filters.multi
  if (mf.gruppe.length > 0) rows = rows.filter(r => r.p.assignedGroup != null && mf.gruppe.includes(r.p.assignedGroup))
  if (mf.lager.length > 0) rows = rows.filter(r => r.camp != null && mf.lager.includes(r.camp.name))
  if (mf.ticket.length > 0) rows = rows.filter(r => r.p.participantCategoryName != null && mf.ticket.includes(r.p.participantCategoryName))
  if (mf.raum.length > 0)   rows = rows.filter(r => r.place != null && mf.raum.includes(r.place))
  if (mf.platz.length > 0)  rows = rows.filter(r => r.areal != null && mf.platz.includes(r.areal))
  const { sortField, sortDir } = filters
  if (sortField) {
    rows = [...rows].sort((x, y) => {
      let a = '', b = ''
      switch (sortField) {
        case 'name':   a = `${x.p.lastName} ${x.p.firstName}`; b = `${y.p.lastName} ${y.p.firstName}`; break
        case 'gruppe': a = x.p.assignedGroup ?? ''; b = y.p.assignedGroup ?? ''; break
        case 'lager':  a = x.camp?.name ?? ''; b = y.camp?.name ?? ''; break
        case 'ticket': a = x.p.participantCategoryName ?? ''; b = y.p.participantCategoryName ?? ''; break
        case 'raum':   a = x.place ?? ''; b = y.place ?? ''; break
        case 'platz':  a = x.areal ?? ''; b = y.areal ?? ''; break
      }
      const cmp = a.localeCompare(b, uiLocale(), { numeric: true })
      return sortDir === 'asc' ? cmp : -cmp
    })
  }
  return rows
}
