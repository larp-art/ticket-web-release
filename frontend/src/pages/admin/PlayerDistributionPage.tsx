import { useState, useEffect, useMemo, useRef, createContext, useContext } from 'react'
import { useParams, Link, useNavigate, useSearchParams } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { imageUploadHint, uploadErrorText, uploadProblem } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import { GroupScheme, contrastText, groupColor, groupInitials, groupKey, personInitials } from '../../utils/groupColors'
import type { CampGroup } from '../../types/campGroups'
import { CampBadge, hasCrest } from '../../components/CampBadge'
import MaterialIcon from '../../components/MaterialIcon'
import { GroupsModal } from '../../components/GroupsModal'
import { isNewItem, locationDiffQuery, LocationPullDialog } from '../../components/locationSync/LocationPullDialog'
import { LocationPushDialog } from '../../components/locationSync/LocationPushDialog'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import { PlanImage } from '../../components/sitePlan/PlanImage'
import { PlanLayer, usePlanFormat } from '../../components/sitePlan/PlanLayer'
import { areaM2, flatten, labelPoint, pointInPolygon, polygonArea } from '../../utils/sitePlan/geometry'
import { takesPeople, type PlanShape, type SitePlanDoc, type StoredSitePlan } from '../../utils/sitePlan/types'
import { useIsMobile } from '../../hooks/useIsMobile'
import { uiLocale } from '../../utils/format'

// ── Types ─────────────────────────────────────────────────────────────────────

// Bild schon vor dem Hochladen abgelehnt, message ist der Text für die Seite
class UploadRejected extends Error {}

interface Position {
  id: string
  name: string
  sortOrder: number
  backgroundImageUrl?: string
}

interface Room {
  id: string
  positionId?: string
  name: string
  bedCount: number
  positionDetail?: string
  sortOrder: number
  x?: number
  y?: number
}

interface Assignment {
  id: string
  roomId: string
  registrationId: string
  slotIndex: number
}

interface Participant {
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
interface MapMarker {
  registrationId: string
  positionId: string
  shapeId?: string | null
  x: number
  y: number
}

interface DistributionData {
  markers: MapMarker[]
  campGroups: CampGroup[]
  positions: Position[]
  rooms: Room[]
  assignments: Assignment[]
  participants: Participant[]
}

/** Gezeichneter Platz, der Teilnehmende aufnimmt */
interface Plot {
  /** Areal und Form: Dieselbe Vorlage in zwei Arealen ergibt gleiche Form-Ids */
  key: string
  position: Position
  shape: PlanShape
  areaM2: number | null
  /** Anmeldungen auf diesem Platz */
  people: string[]
}
const plotKey = (positionId: string, shapeId: string) => `${positionId}/${shapeId}`
/** Breite eines gezeichneten Plans bei 100 % */
const PLAN_WIDTH = 1150

// ── Group color system ────────────────────────────────────────────────────────

// Darstellung der Kacheln: Wappen der Lagergruppe (Bild oder Symbol, sonst Initialen der Person), nur ihre Farbe, oder wie
// bisher eine Farbe je Gruppe. Merkt sich der Browser.
const TILE_MODES = ['crest', 'camp', 'group'] as const
type TileMode = typeof TILE_MODES[number]
const TILE_MODE_KEY = 'larp_dist_tile_mode'

const NEUTRAL: GroupScheme = { bg: '#444444', text: '#ffffff' }

interface TileContext { mode: TileMode; camps: Map<string, CampGroup>; overrides: Record<string, GroupScheme> }
const TileCtx = createContext<TileContext>({ mode: 'group', camps: new Map(), overrides: {} })

function groupScheme(group: string | undefined, overrides: Record<string, GroupScheme>): GroupScheme {
  return group ? overrides[group] ?? { bg: groupColor(group), text: '#fff' } : NEUTRAL
}

/** Farben einer Person und, wenn gewünscht und vorhanden, das Wappen ihrer Lagergruppe */
function useTile(p: Pick<Participant, 'assignedGroup' | 'campGroupId'>): GroupScheme & { camp?: CampGroup; crest: boolean } {
  const { mode, camps, overrides } = useContext(TileCtx)
  const camp = p.campGroupId ? camps.get(p.campGroupId) : undefined
  if (mode === 'group') return { ...groupScheme(p.assignedGroup, overrides), camp, crest: false }
  if (!camp) return { ...NEUTRAL, crest: false }
  return { bg: camp.color, text: contrastText(camp.color), camp, crest: mode === 'crest' && hasCrest(camp) }
}

// ── RoomFormRow (module-level to prevent focus loss) ──────────────────────────

interface RoomFormData { name: string; bedCount: number; positionId: string; positionDetail: string }
const EMPTY_ROOM_FORM: RoomFormData = { name: '', bedCount: 2, positionId: '', positionDetail: '' }

const rfInp = 'bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-333333,#333333)] rounded px-2 py-[5px] text-sm text-[color:var(--acf-eeeeee,#eeeeee)] outline-none focus:border-[color:var(--ac-4466ff,#4466ff)]'

// Markiertes Zimmer (blau) und Suchtreffer (orange): Rahmen in der Farbe plus farbiger Ring, darum eine helle und eine dunkle
// Linie, damit er auf jedem Hintergrund (auch auf einem gleichfarbigen Grundriss) sichtbar bleibt; der Schein kommt nur dazu.
// Als Schatten statt breiterem Rahmen, damit sich nichts verschiebt.
// Zieh-Art zum Umsortieren der geöffneten Zimmer in der Kartenansicht (darf nicht als Person in ein Bett fallen)
const OPEN_ROOM_DRAG_TYPE = 'application/x-open-room'
const SELECTED_COLOR = 'var(--ac-4d7cff,#4d7cff)'
const SEARCH_COLOR = 'var(--ac-ffaa44,#ffaa44)'
function markShadow(color: string): string {
  return `0 0 0 2px ${color}, 0 0 0 3px rgba(255,255,255,0.9), 0 0 0 5px rgba(0,0,0,0.85), 0 0 18px 6px color-mix(in srgb, ${color} 60%, transparent)`
}
// Farbe der Markierung: Auswahl vor Suchtreffer
function markColor(selected: boolean | undefined, searchHit: boolean): string | null {
  return selected ? SELECTED_COLOR : searchHit ? SEARCH_COLOR : null
}

/** Wird gerade eine Person gezogen (und nicht ein Zimmer oder ein geöffnetes Zimmer umsortiert)? */
function isPersonDrag(e: React.DragEvent, dragRegId: string | null): boolean {
  return !!dragRegId && !e.dataTransfer.types.includes('application/x-room-id') && !e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)
}

function matchesSearch(p: Participant | undefined, term: string): boolean {
  return !!p && !!term && `${p.firstName} ${p.lastName}`.toLowerCase().includes(term.toLowerCase())
}

function RoomFormRow({ f, setF, positions }: {
  f: RoomFormData
  setF: (v: RoomFormData) => void
  positions: Position[]
}) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  return (
    <div style={{ display: 'grid', gap: 6, gridTemplateColumns: isMobile ? 'minmax(0,1fr) 64px' : '1fr 60px 140px' }}>
      <input className={rfInp} placeholder={t('admin.playerDistribution.roomNamePlaceholder')} value={f.name}
        onChange={e => setF({ ...f, name: e.target.value })} />
      <input className={rfInp} type="number" min={1} placeholder={t('admin.playerDistribution.beds')} value={f.bedCount}
        onChange={e => setF({ ...f, bedCount: Number(e.target.value) })} />
      <select className={rfInp} value={f.positionId}
        onChange={e => setF({ ...f, positionId: e.target.value })}
        style={isMobile ? { gridColumn: '1 / -1' } : undefined}>
        <option value="">{t('admin.playerDistribution.areaPlaceholder')}</option>
        {positions.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
      </select>
      <input className={rfInp} placeholder={t('admin.playerDistribution.positionDetailPlaceholder')} value={f.positionDetail}
        onChange={e => setF({ ...f, positionDetail: e.target.value })}
        style={{ gridColumn: '1 / -1' }} />
    </div>
  )
}

// ── ParticipantCard ───────────────────────────────────────────────────────────

interface CardProps {
  participant: Participant
  size?: number
  assigned?: boolean
  dragging?: boolean
  draggable?: boolean
  onDragStart?: (e: React.DragEvent) => void
  onDragEnd?: (e: React.DragEvent) => void
  searchHit?: boolean
  onClick?: () => void
  clickTitle?: string
  /** Auf dem Lageplan: Name mit eigenem Grund, damit er auf jedem Bild lesbar ist */
  onMap?: boolean
}

function ParticipantCard({ participant, size = 60, assigned, dragging, draggable: isDraggable = true, onDragStart, onDragEnd, searchHit, onClick, clickTitle, onMap }: CardProps) {
  const { t } = useTranslation()
  const scheme = useTile(participant)
  const initials = personInitials(participant.firstName, participant.lastName)
  const name = `${participant.firstName} ${participant.lastName}`
  const tooltip = t('admin.playerDistribution.cardTooltip', {
    name,
    group: participant.assignedGroup || t('admin.playerDistribution.noGroup'),
    camp: scheme.camp?.name ?? '—',
    category: participant.participantCategoryName ?? '—',
    status: participant.status,
  })

  return (
    <div
      data-participant={participant.id}
      draggable={isDraggable}
      onDragStart={onDragStart}
      onDragEnd={onDragEnd}
      onClick={onClick ? (e) => { e.stopPropagation(); onClick() } : undefined}
      title={clickTitle ? `${tooltip}\n\n${clickTitle}` : tooltip}
      style={{
        width: size,
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        gap: 3,
        cursor: onClick ? 'pointer' : isDraggable ? 'grab' : 'default',
        opacity: dragging ? 0.4 : 1,
        userSelect: 'none',
        flexShrink: 0,
      }}
    >
      <div style={{
        width: size, height: size,
        background: scheme.bg,
        borderRadius: 10,
        display: 'flex', alignItems: 'center', justifyContent: 'center',
        color: scheme.text, fontWeight: 700, fontSize: size * 0.33,
        boxShadow: searchHit ? markShadow(SEARCH_COLOR) : assigned ? 'none' : '0 2px 6px rgba(0,0,0,0.4)',
        // bereits zugeteilt: nur das Kürzel blasser, der Name bleibt lesbar
        opacity: assigned && !searchHit ? 0.5 : 1,
        flexShrink: 0,
      }}>
        {scheme.crest && scheme.camp ? <CampBadge camp={scheme.camp} size={size} radius={10} /> : initials}
      </div>
      {/* Fixed height so all cards have uniform total height */}
      <div style={{
        width: size,
        ...(onMap
          ? { maxHeight: 28, background: 'rgba(0,0,0,0.78)', borderRadius: 4, padding: '1px 3px', boxSizing: 'border-box' as const }
          : { height: 28 }),
        textAlign: 'center',
        fontSize: 10,
        lineHeight: 1.3,
        color: onMap ? '#ffffff' : assigned ? 'var(--at-muted)' : 'var(--acf-bbbbbb,#bbbbbb)',
        wordBreak: 'break-word',
        overflow: 'hidden',
        display: '-webkit-box',
        WebkitLineClamp: 2,
        WebkitBoxOrient: 'vertical',
      }}>
        {name}
      </div>
    </div>
  )
}

// ── RoomBlock ─────────────────────────────────────────────────────────────────

interface RoomBlockProps {
  room: Room
  assignments: Assignment[]
  participantMap: Map<string, Participant>
  dragRegId: string | null
  draggingRoomId: string | null
  layoutEdit: boolean
  mapDraggable?: boolean
  compact?: boolean
  overbooked?: boolean
  onParticipantDrop: (roomId: string, slotIndex: number) => void
  /** Person auf das Zimmer gezogen, ohne ein Bett zu treffen: nächstes freies Bett */
  onParticipantDropOnRoom: (roomId: string) => void
  onParticipantDragStart: (regId: string) => void
  onParticipantDragEnd: () => void
  onRoomDragStart?: (roomId: string) => void
  onRoomDragEnd?: () => void
  onParticipantDoubleClick?: (regId: string) => void
  /** Kleines × oben rechts an jeder Person: nimmt sie aus dem Zimmer */
  onParticipantRemove?: (regId: string) => void
  selected?: boolean
  searchTerm?: string
  onSelect?: (roomId: string) => void
}

function RoomBlock({
  room, assignments, participantMap, dragRegId, draggingRoomId, layoutEdit, mapDraggable, compact, overbooked,
  onParticipantDrop, onParticipantDropOnRoom, onParticipantDragStart, onParticipantDragEnd, onRoomDragStart, onRoomDragEnd,
  onParticipantDoubleClick, onParticipantRemove, selected, searchTerm = '', onSelect,
}: RoomBlockProps) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const [slotDragOver, setSlotDragOver] = useState<number | null>(null)
  const [roomDragOver, setRoomDragOver] = useState(false)

  const slotMap = useMemo(() => {
    const m = new Map<number, string>()
    assignments.filter(a => a.roomId === room.id).forEach(a => m.set(a.slotIndex, a.registrationId))
    return m
  }, [assignments, room.id])

  const slotSize = compact ? 48 : 60
  const isDraggable = mapDraggable ?? layoutEdit
  const isDraggingThis = draggingRoomId === room.id
  const bc = room.bedCount
  const slotGridCols = bc <= 4 ? bc : bc <= 8 ? Math.ceil(bc / 2) : Math.ceil(bc / 3)
  const searchHit = [...slotMap.values()].some(id => matchesSearch(participantMap.get(id), searchTerm))
  const mark = markColor(selected, searchHit)

  return (
    <div
      data-room-block={room.id}
      data-marked={mark ? (selected ? 'selected' : 'search') : undefined}
      onClick={onSelect ? (e) => { e.stopPropagation(); onSelect(room.id) } : undefined}
      style={{
        background: roomDragOver && dragRegId ? 'var(--ac-0a1a3a,#0a1a3a)' : 'var(--ac-1a1a1a,#1a1a1a)',
        border: `1px solid ${mark ?? (overbooked ? 'var(--ac-e05a5a,#e05a5a)' : 'var(--ac-2a2a2a,#2a2a2a)')}`,
        borderRadius: 10,
        padding: compact ? '8px 10px 10px' : '10px 12px 12px',
        minWidth: compact ? 140 : 180,
        // Handy: Block über die ganze Breite, Betten brechen um (siehe Raster unten)
        width: isMobile && !compact ? '100%' : undefined,
        cursor: isDraggable ? 'grab' : onSelect ? 'pointer' : 'default',
        opacity: isDraggingThis ? 0.5 : 1,
        boxShadow: mark ? markShadow(mark) : overbooked ? '0 0 0 1px var(--ac-e05a5a44,#e05a5a44)' : undefined,
        transition: 'box-shadow 0.15s, border-color 0.15s',
      }}
      draggable={isDraggable}
      onDragStart={(e) => {
        if (!isDraggable) return
        e.stopPropagation()
        e.dataTransfer.setData('application/x-room-id', room.id)
        e.dataTransfer.effectAllowed = 'move'
        onRoomDragStart?.(room.id)
      }}
      onDragEnd={() => onRoomDragEnd?.()}
      // Über einem Bett fängt das Bett ab (stopPropagation), hier kommt nur der Rest des Zimmers an
      onDragOver={(e) => {
        if (layoutEdit || !isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation(); setRoomDragOver(true)
      }}
      onDragLeave={() => setRoomDragOver(false)}
      onDrop={(e) => {
        setRoomDragOver(false)
        if (layoutEdit || !isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation()
        onParticipantDropOnRoom(room.id)
      }}
    >
      <div style={{ fontSize: 12, fontWeight: 600, color: 'var(--acf-cccccc,#cccccc)', marginBottom: 6, display: 'flex', alignItems: 'center', gap: 4 }}>
        {isDraggable && <span style={{ color: 'var(--acf-444444,#444444)', fontSize: 14, lineHeight: 1 }}>⠿</span>}
        <span style={{ flex: 1, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
          {room.name}
          {room.positionDetail && <span style={{ fontWeight: 400, color: 'var(--acf-555555,#555555)', marginLeft: 6 }}>{room.positionDetail}</span>}
        </span>
        <span style={{ color: 'var(--at-muted)', fontSize: 10, flexShrink: 0 }}>{room.bedCount}×</span>
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: isMobile && !compact ? `repeat(auto-fill, ${slotSize + 6}px)` : `repeat(${slotGridCols}, ${slotSize + 6}px)`, gap: 4 }}>
        {Array.from({ length: room.bedCount }, (_, i) => {
          const occupantId = slotMap.get(i)
          const occupant = occupantId ? participantMap.get(occupantId) : undefined
          const isTarget = slotDragOver === i && !layoutEdit
          const isSelf = occupantId === dragRegId

          return (
            <div
              key={i}
              onDragOver={(e) => {
                if (!layoutEdit && !e.dataTransfer.types.includes('application/x-room-id') && !e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)) {
                  e.preventDefault(); e.stopPropagation(); setSlotDragOver(i)
                }
              }}
              onDragLeave={() => setSlotDragOver(null)}
              onDrop={(e) => {
                if (layoutEdit) return
                e.preventDefault()
                e.stopPropagation()
                setSlotDragOver(null)
                onParticipantDrop(room.id, i)
              }}
              style={{
                width: slotSize + 6,
                minHeight: slotSize + 32,
                border: `2px dashed ${isTarget ? 'var(--ac-4466ff,#4466ff)' : 'var(--at-border)'}`,
                borderRadius: 8,
                background: isTarget ? 'var(--ac-0a1a3a,#0a1a3a)' : 'transparent',
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'center',
                transition: 'border-color 0.1s, background 0.1s',
                position: 'relative',
              }}
            >
              {occupant && onParticipantRemove && !layoutEdit && (
                <button
                  type="button"
                  data-remove-participant={occupantId}
                  onClick={(e) => { e.stopPropagation(); onParticipantRemove(occupantId!) }}
                  title={t('admin.playerDistribution.removeFromRoom')}
                  aria-label={t('admin.playerDistribution.removeFromRoom')}
                  style={{ position: 'absolute', top: -7, right: -7, zIndex: 2, width: isMobile ? 26 : 18, height: isMobile ? 26 : 18, padding: 0, background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-666666,#666666)', borderRadius: '50%', color: 'var(--acf-dddddd,#dddddd)', fontSize: isMobile ? 14 : 11, lineHeight: 1, cursor: 'pointer', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
                  ×
                </button>
              )}
              {occupant ? (
                <div
                  style={{ display: 'contents' }}
                  onClick={(e) => e.stopPropagation()}
                  onDoubleClick={(e) => { e.stopPropagation(); if (occupantId) onParticipantDoubleClick?.(occupantId) }}
                >
                  <ParticipantCard
                    participant={occupant}
                    size={slotSize}
                    searchHit={matchesSearch(occupant, searchTerm)}
                    dragging={isSelf}
                    draggable={!layoutEdit}
                    onDragStart={(e) => { e.stopPropagation(); onParticipantDragStart(occupantId!) }}
                    onDragEnd={onParticipantDragEnd}
                  />
                </div>
              ) : (
                <span style={{ fontSize: 10, color: 'var(--at-muted)' }}>{i + 1}</span>
              )}
            </div>
          )
        })}
      </div>
    </div>
  )
}

// ── PersonIcon ────────────────────────────────────────────────────────────────

function PersonIcon({ participant, size = 14 }: { participant: Participant; size?: number }) {
  const scheme = useTile(participant)
  if (scheme.crest && scheme.camp) return <CampBadge camp={scheme.camp} size={size} />
  if (!participant.assignedGroup && !scheme.camp) return null
  return (
    <span style={{
      width: size, height: size, borderRadius: 3, flexShrink: 0,
      background: scheme.bg,
      display: 'inline-flex', alignItems: 'center', justifyContent: 'center',
      color: scheme.text, fontSize: Math.floor(size * 0.55), fontWeight: 700,
    }}>
      {personInitials(participant.firstName, participant.lastName)}
    </span>
  )
}

// ── MiniMapRoomBlock (placed blocks on the floor-plan map) ───────────────────

interface MiniMapRoomBlockProps {
  room: Room
  assignments: Assignment[]
  participantMap: Map<string, Participant>
  searchTerm?: string
  selected?: boolean
  onDragStart: () => void
  onDragEnd: () => void
  onSelect: (roomId: string) => void
  dragRegId: string | null
  onParticipantDropOnRoom: (roomId: string) => void
}

function MiniMapRoomBlock({ room, assignments, participantMap, searchTerm, selected, onDragStart, onDragEnd, onSelect, dragRegId, onParticipantDropOnRoom }: MiniMapRoomBlockProps) {
  const [hovered, setHovered] = useState(false)
  const [dragOver, setDragOver] = useState(false)

  const slotAssignments = assignments
    .filter(a => a.roomId === room.id)
    .sort((a, b) => a.slotIndex - b.slotIndex)

  const occupied = slotAssignments.length
  const free = room.bedCount - occupied

  const isHighlighted = !!searchTerm && slotAssignments.some(a => matchesSearch(participantMap.get(a.registrationId), searchTerm))
  const mark = markColor(selected, isHighlighted)

  return (
    <div
      data-room-block={room.id}
      data-marked={mark ? (selected ? 'selected' : 'search') : undefined}
      draggable
      onDragStart={e => {
        e.dataTransfer.setData('application/x-room-id', room.id)
        e.dataTransfer.effectAllowed = 'move'
        onDragStart()
      }}
      onDragEnd={onDragEnd}
      onMouseEnter={() => setHovered(true)}
      onMouseLeave={() => setHovered(false)}
      onClick={e => { e.stopPropagation(); onSelect(room.id) }}
      onDragOver={e => {
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation(); setDragOver(true)
      }}
      onDragLeave={() => setDragOver(false)}
      onDrop={e => {
        setDragOver(false)
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation()
        onParticipantDropOnRoom(room.id)
      }}
      style={{
        position: 'relative',
        background: dragOver && dragRegId ? 'var(--ac-0a1a3a,#0a1a3a)' : selected ? 'var(--ac-0d1a2a,#0d1a2a)' : 'var(--ac-181818,#181818)',
        border: `2px solid ${mark ?? 'var(--ac-2a2a2a,#2a2a2a)'}`,
        borderRadius: 8,
        padding: '5px 9px',
        cursor: 'pointer',
        minWidth: 90,
        maxWidth: 150,
        userSelect: 'none',
        boxShadow: mark ? markShadow(mark) : '0 2px 8px rgba(0,0,0,0.5)',
        transition: 'box-shadow 0.2s, border-color 0.2s',
      }}
    >
      <div style={{ fontSize: 11, fontWeight: 600, color: 'var(--acf-cccccc,#cccccc)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis', maxWidth: 130 }}>
        {room.name}
      </div>
      <div style={{ fontSize: 11, color: free === 0 ? 'var(--acf-e05a5a,#e05a5a)' : 'var(--acf-6abb6a,#6abb6a)', marginTop: 1 }}>
        {occupied}/{room.bedCount}
      </div>

      {/* Hover tooltip */}
      {hovered && !selected && (
        <div
          onClick={e => e.stopPropagation()}
          style={{
            position: 'absolute', top: '100%', left: 0, marginTop: 6,
            background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 8,
            padding: '8px 10px', zIndex: 100, minWidth: 180,
            boxShadow: '0 4px 16px rgba(0,0,0,0.7)',
            pointerEvents: 'none',
          }}
        >
          <div style={{ fontSize: 10, color: 'var(--acf-555555,#555555)', marginBottom: 5, textTransform: 'uppercase', letterSpacing: '0.06em' }}>
            {room.name}
          </div>
          {Array.from({ length: room.bedCount }, (_, i) => {
            const a = slotAssignments.find(a => a.slotIndex === i)
            const p = a ? participantMap.get(a.registrationId) : undefined
            const nameMatch = p && searchTerm && `${p.firstName} ${p.lastName}`.toLowerCase().includes(searchTerm.toLowerCase())
            return (
              <div key={i} style={{
                display: 'flex', gap: 6, alignItems: 'center',
                padding: '3px 0',
                borderBottom: i < room.bedCount - 1 ? '1px solid var(--ac-1a1a1a,#1a1a1a)' : 'none',
              }}>
                <span style={{ fontSize: 10, color: 'var(--at-muted)', width: 14, flexShrink: 0 }}>{i + 1}</span>
                {p ? (
                  <>
                    <PersonIcon participant={p} size={13} />
                    <span style={{ fontSize: 12, color: nameMatch ? 'var(--acf-ffaa44,#ffaa44)' : 'var(--acf-cccccc,#cccccc)', fontWeight: nameMatch ? 600 : 400 }}>
                      {p.firstName} {p.lastName}
                    </span>
                  </>
                ) : (
                  <span style={{ fontSize: 11, color: 'var(--at-muted)' }}>—</span>
                )}
              </div>
            )
          })}
        </div>
      )}
    </div>
  )
}

// ── MapPerson (frei auf dem Lageplan liegende Person) ────────────────────────

function MapPerson({ participant, marker, dragging, draggable, searchTerm, onDragStart, onDragEnd, onRemove }: {
  participant: Participant
  marker: MapMarker
  dragging: boolean
  draggable: boolean
  searchTerm: string
  onDragStart: () => void
  onDragEnd: () => void
  onRemove: () => void
}) {
  const { t } = useTranslation()
  const [hovered, setHovered] = useState(false)
  return (
    <div
      data-map-person={participant.id}
      onMouseEnter={() => setHovered(true)}
      onMouseLeave={() => setHovered(false)}
      onClick={e => e.stopPropagation()}
      onDoubleClick={e => { e.stopPropagation(); onRemove() }}
      style={{ position: 'absolute', left: `${marker.x}%`, top: `${marker.y}%`, transform: 'translate(-50%, -50%)', zIndex: hovered ? 19 : 2 }}
    >
      <ParticipantCard participant={participant} size={44} onMap dragging={dragging} draggable={draggable}
        searchHit={matchesSearch(participant, searchTerm)} onDragStart={onDragStart} onDragEnd={onDragEnd} />
      <button type="button" onClick={onRemove} data-remove-map-person={participant.id}
        onFocus={() => setHovered(true)} onBlur={() => setHovered(false)}
        title={t('admin.playerDistribution.removePersonFromMap')} aria-label={t('admin.playerDistribution.removePersonFromMap')}
        // Nur bei Maus oder Tastaturfokus sichtbar, sonst verdecken die Knöpfe bei vielen Personen den Plan
        style={{ position: 'absolute', top: -7, right: -7, width: 18, height: 18, padding: 0, opacity: hovered && !dragging ? 1 : 0, background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-666666,#666666)', borderRadius: '50%', color: 'var(--acf-dddddd,#dddddd)', fontSize: 11, lineHeight: 1, cursor: 'pointer', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
        ×
      </button>
    </div>
  )
}

// ── PlotBlock (gezeichneter Platz) ───────────────────────────────────────────

function PlotBlock({ plot, participantMap, dragRegId, selected, searchTerm, onSelect, onDrop, onPersonDragStart, onPersonDragEnd, onRemove, onClose }: {
  plot: Plot
  participantMap: Map<string, Participant>
  dragRegId: string | null
  selected: boolean
  searchTerm: string
  onSelect: (key: string) => void
  onDrop: (plot: Plot) => void
  onPersonDragStart: (id: string) => void
  onPersonDragEnd: () => void
  onRemove: (id: string) => void
  onClose?: () => void
}) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const format = usePlanFormat()
  const { camps } = useContext(TileCtx)
  const [dragOver, setDragOver] = useState(false)
  const { shape, people } = plot
  const camp = shape.campGroupId ? camps.get(shape.campGroupId) : undefined
  const over = !!shape.capacity && people.length > shape.capacity
  const full = !!shape.capacity && people.length >= shape.capacity
  const mark = markColor(selected, people.some(id => matchesSearch(participantMap.get(id), searchTerm)))

  return (
    <div
      data-plot={shape.name}
      onClick={e => { e.stopPropagation(); onSelect(plot.key) }}
      onDragOver={e => {
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation(); setDragOver(true)
      }}
      onDragLeave={() => setDragOver(false)}
      onDrop={e => {
        setDragOver(false)
        if (!isPersonDrag(e, dragRegId)) return
        e.preventDefault(); e.stopPropagation()
        onDrop(plot)
      }}
      style={{
        background: dragOver && dragRegId ? 'var(--ac-0a1a3a,#0a1a3a)' : 'var(--ac-1a1a1a,#1a1a1a)',
        border: `1px solid ${mark ?? (over ? 'var(--ac-e05a5a,#e05a5a)' : 'var(--ac-2a2a2a,#2a2a2a)')}`,
        boxShadow: mark ? markShadow(mark) : camp ? `inset 4px 0 0 ${camp.color}` : undefined,
        borderRadius: 10, padding: '10px 12px 12px 14px', minWidth: 190, maxWidth: 330, width: isMobile ? '100%' : undefined, boxSizing: 'border-box', cursor: 'pointer',
      }}
    >
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 8, fontSize: 12 }}>
        {camp && <CampBadge camp={camp} size={20} />}
        <span style={{ flex: 1, minWidth: 0, fontWeight: 600, color: 'var(--acf-cccccc,#cccccc)', overflowWrap: 'anywhere' }}>
          {shape.name || plot.position.name}
          {plot.areaM2 !== null && <span style={{ fontWeight: 400, color: 'var(--acf-777777,#777777)', marginLeft: 6 }}>{format.area(plot.areaM2)}</span>}
        </span>
        <span style={{ flexShrink: 0, color: over || full ? 'var(--acf-e05a5a,#e05a5a)' : 'var(--acf-6abb6a,#6abb6a)' }}>
          {people.length}{shape.capacity ? `/${shape.capacity}` : ''}
        </span>
        {onClose && (
          <button onClick={e => { e.stopPropagation(); onClose() }} title={t('admin.playerDistribution.close')} aria-label={t('admin.playerDistribution.close')}
            style={{ background: 'none', border: 0, color: 'var(--acf-666666,#666666)', fontSize: 18, lineHeight: 1, cursor: 'pointer', padding: 0 }}>×</button>
        )}
      </div>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
        {people.length === 0 && <span style={{ fontSize: 12, color: 'var(--acf-777777,#777777)' }}>{t('admin.playerDistribution.plotEmpty')}</span>}
        {people.map(id => {
          const person = participantMap.get(id)
          return person && (
            <div key={id} style={{ position: 'relative' }} onClick={e => e.stopPropagation()} onDoubleClick={() => onRemove(id)}>
              <ParticipantCard participant={person} size={52} searchHit={matchesSearch(person, searchTerm)} dragging={dragRegId === id}
                onDragStart={e => { e.stopPropagation(); onPersonDragStart(id) }} onDragEnd={onPersonDragEnd} />
              <button type="button" onClick={() => onRemove(id)} title={t('admin.playerDistribution.removeFromPlot')} aria-label={t('admin.playerDistribution.removeFromPlot')}
                style={{ position: 'absolute', top: -6, right: -6, width: isMobile ? 26 : 18, height: isMobile ? 26 : 18, padding: 0, background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-666666,#666666)', borderRadius: '50%', color: 'var(--acf-dddddd,#dddddd)', fontSize: isMobile ? 14 : 11, lineHeight: 1, cursor: 'pointer' }}>×</button>
            </div>
          )
        })}
      </div>
    </div>
  )
}

/** Kleine Kacheln der Personen auf einem Platz, unter seiner Beschriftung auf dem Plan */
function PlotPeople({ plot, doc, participantMap, searchTerm }: {
  plot: Plot
  doc: SitePlanDoc
  participantMap: Map<string, Participant>
  searchTerm: string
}) {
  const { at } = labelPoint(flatten(plot.shape))
  const max = 10
  return (
    <div style={{ position: 'absolute', left: `${at[0] / doc.width * 100}%`, top: `${at[1] / doc.height * 100}%`, transform: 'translate(-50%, 17px)', width: 88, display: 'flex', flexWrap: 'wrap', justifyContent: 'center', gap: 2, pointerEvents: 'none' }}>
      {plot.people.slice(0, max).map(id => {
        const person = participantMap.get(id)
        return person && <PersonDot key={id} participant={person} hit={matchesSearch(person, searchTerm)} />
      })}
      {plot.people.length > max && (
        <span style={{ fontSize: 10, fontWeight: 700, color: '#ffffff', background: 'rgba(0,0,0,0.78)', borderRadius: 4, padding: '1px 3px' }}>+{plot.people.length - max}</span>
      )}
    </div>
  )
}

function PersonDot({ participant, hit }: { participant: Participant; hit: boolean }) {
  const tile = useTile(participant)
  return (
    <span style={{ display: 'inline-flex', borderRadius: 4, outline: `${hit ? 3 : 1}px solid ${hit ? SEARCH_COLOR : 'rgba(255,255,255,0.9)'}` }}>
      {tile.crest && tile.camp
        ? <CampBadge camp={tile.camp} size={14} />
        : <span style={{ width: 14, height: 14, borderRadius: 3, background: tile.bg }} />}
    </span>
  )
}

// ── ManagePositionsModal ──────────────────────────────────────────────────────

function ManagePositionsModal({ slug, positions, canPushToLocation, onClose }: {
  slug: string
  positions: Position[]
  /** Die Veranstaltung hat eine Location, und die Person darf Locations bearbeiten */
  canPushToLocation: boolean
  onClose: () => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const key = ['distribution', slug]
  const [name, setName] = useState('')
  const [editId, setEditId] = useState<string | null>(null)
  const [editName, setEditName] = useState('')
  const [uploadingPosId, setUploadingPosId] = useState<string | null>(null)
  const [pushId, setPushId] = useState<string | null>(null)
  const fileRef = useRef<HTMLInputElement>(null)

  const createMut = useMutation({
    mutationFn: (n: string) => apiClient.post(`/events/${slug}/distribution/positions`, { name: n }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setName('') },
  })
  const updateMut = useMutation({
    mutationFn: ({ id, n }: { id: string; n: string }) =>
      apiClient.put(`/events/${slug}/distribution/positions/${id}`, { name: n }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setEditId(null) },
  })
  const deleteMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/distribution/positions/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })
  const [bgError, setBgError] = useState<string | null>(null)
  const uploadBgMut = useMutation({
    onMutate: () => setBgError(null),
    onError: err => setBgError(uploadErrorText(err, t, t('admin.playerDistribution.uploadPlanFailed'))),
    mutationFn: async ({ id, file }: { id: string; file: File }) => {
      const problem = await uploadProblem(file, t)
      if (problem) { setBgError(problem); return }
      const fd = new FormData(); fd.append('file', file)
      return apiClient.post(`/events/${slug}/distribution/positions/${id}/background`, fd, {
        headers: { 'Content-Type': 'multipart/form-data' },
      })
    },
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })
  const clearBgMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/distribution/positions/${id}/background`),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })

  const isMobile = useIsMobile()
  const inp = 'w-full bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-333333,#333333)] rounded px-3 py-[6px] text-sm text-[color:var(--acf-eeeeee,#eeeeee)] outline-none focus:border-[color:var(--ac-4466ff,#4466ff)]'
  const iconBtn: React.CSSProperties = { padding: isMobile ? '7px 10px' : '3px 8px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-3a3a3a,#3a3a3a)', borderRadius: 6, cursor: 'pointer', fontSize: 12, color: 'var(--acf-888888,#888888)' }

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)', zIndex: 1000, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      <div style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 12, padding: isMobile ? 16 : 28, width: 480, maxWidth: 'calc(100vw - 2rem)', maxHeight: isMobile ? '90dvh' : '80vh', display: 'flex', flexDirection: 'column', gap: 16 }}>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
          <h2 style={{ margin: 0, fontSize: 17, color: 'var(--acf-eeeeee,#eeeeee)' }}>{t('admin.playerDistribution.manageAreasTitle')}</h2>
          <button onClick={onClose} style={{ background: 'none', border: 0, color: 'var(--acf-666666,#666666)', fontSize: 22, lineHeight: 1, cursor: 'pointer', padding: '0 2px' }} title={t('admin.playerDistribution.close')}>×</button>
        </div>
        <div style={{ overflowY: 'auto', flex: 1, display: 'flex', flexDirection: 'column', gap: 8 }}>
          {positions.length === 0 && <p style={{ color: 'var(--acf-555555,#555555)', fontSize: 13 }}>{t('admin.playerDistribution.noAreasYet')}</p>}
          {positions.map(p => (
            <div key={p.id} style={{ display: 'flex', gap: 6, alignItems: 'center', padding: '6px 4px', borderBottom: '1px solid var(--ac-222222,#222222)' }}>
              {/* Thumbnail */}
              {p.backgroundImageUrl
                ? <img src={p.backgroundImageUrl} style={{ width: 36, height: 24, objectFit: 'cover', borderRadius: 4, flexShrink: 0 }} />
                : <div style={{ width: 36, height: 24, background: 'var(--ac-222222,#222222)', borderRadius: 4, display: 'flex', alignItems: 'center', justifyContent: 'center', flexShrink: 0 }}>
                    <span style={{ fontSize: 11, color: 'var(--acf-444444,#444444)' }}>🗺</span>
                  </div>
              }
              {editId === p.id ? (
                <>
                  <input className={inp} value={editName} onChange={e => setEditName(e.target.value)} style={{ flex: 1 }} />
                  <button onClick={() => updateMut.mutate({ id: p.id, n: editName })} style={{ ...iconBtn, color: 'var(--acf-88aaff,#88aaff)' }}>✓</button>
                  <button onClick={() => setEditId(null)} style={iconBtn}>✕</button>
                </>
              ) : (
                <>
                  <span style={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column', alignItems: 'flex-start', gap: 4, color: 'var(--acf-cccccc,#cccccc)', fontSize: 13, overflowWrap: 'anywhere' }}>
                    {p.name}
                    {canPushToLocation && (
                      <button type="button" data-push-area={p.name} onClick={() => setPushId(p.id)} aria-label={t('admin.locationSync.pushButtonFor', { name: p.name })}
                        style={{ ...iconBtn, padding: isMobile ? '7px 10px' : '2px 8px', fontSize: 12, color: 'var(--acf-88aaff,#88aaff)' }}>
                        ↑ {t('admin.locationSync.pushButton')}
                      </button>
                    )}
                  </span>
                  <button onClick={() => { setEditId(p.id); setEditName(p.name) }} style={iconBtn} title={t('admin.playerDistribution.rename')}>✎</button>
                  <button onClick={() => { setUploadingPosId(p.id); fileRef.current?.click() }} style={iconBtn} title={t('admin.playerDistribution.uploadBackground')}>🖼</button>
                  {p.backgroundImageUrl && (
                    <button onClick={() => clearBgMut.mutate(p.id)} style={{ ...iconBtn, color: 'var(--acf-e05a5a,#e05a5a)' }} title={t('admin.playerDistribution.removeBackground')}>⌫</button>
                  )}
                  <button onClick={() => deleteMut.mutate(p.id)} style={{ ...iconBtn, color: 'var(--acf-e05a5a,#e05a5a)' }}>✕</button>
                </>
              )}
            </div>
          ))}
        </div>
        {bgError && <p role="alert" data-testid="area-image-error" style={{ margin: 0, fontSize: 13, color: 'var(--acf-ff8888,#ff8888)', overflowWrap: 'anywhere' }}>{bgError}</p>}
        <p style={{ margin: 0, fontSize: 12, color: 'var(--acf-888888,#888888)' }}>{imageUploadHint(t)}</p>
        <input ref={fileRef} type="file" accept="image/*" style={{ display: 'none' }}
          onChange={e => {
            const file = e.target.files?.[0]
            if (file && uploadingPosId) uploadBgMut.mutate({ id: uploadingPosId, file })
            e.target.value = ''
          }} />
        <div style={{ display: 'flex', gap: 8 }}>
          <input className={inp} placeholder={t('admin.playerDistribution.areaNamePlaceholder')} value={name} onChange={e => setName(e.target.value)}
            onKeyDown={e => { if (e.key === 'Enter' && name.trim()) createMut.mutate(name.trim()) }} />
          <button onClick={() => { if (name.trim()) createMut.mutate(name.trim()) }}
            style={{ padding: '6px 16px', background: '#4466ff', border: 0, borderRadius: 8, color: '#fff', cursor: 'pointer', whiteSpace: 'nowrap' }}>
            + {t('admin.playerDistribution.add')}
          </button>
        </div>
        <button onClick={onClose} style={{ alignSelf: 'flex-end', padding: '6px 20px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 8, color: 'var(--acf-aaaaaa,#aaaaaa)', cursor: 'pointer' }}>
          {t('admin.playerDistribution.close')}
        </button>
      </div>
      {pushId && <LocationPushDialog slug={slug} positionId={pushId} onClose={() => setPushId(null)} />}
    </div>
  )
}

// ── ManageRoomsModal ──────────────────────────────────────────────────────────

function ManageRoomsModal({ slug, rooms, positions, onClose }: {
  slug: string
  rooms: Room[]
  positions: Position[]
  onClose: () => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const key = ['distribution', slug]
  const [form, setForm] = useState<RoomFormData>(EMPTY_ROOM_FORM)
  const [editId, setEditId] = useState<string | null>(null)
  const [editForm, setEditForm] = useState<RoomFormData>(EMPTY_ROOM_FORM)
  const isMobile = useIsMobile()

  const createMut = useMutation({
    mutationFn: () => apiClient.post(`/events/${slug}/distribution/rooms`, {
      name: form.name, bedCount: Number(form.bedCount),
      positionId: form.positionId || null, positionDetail: form.positionDetail || null,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setForm(EMPTY_ROOM_FORM) },
  })
  const updateMut = useMutation({
    mutationFn: () => apiClient.put(`/events/${slug}/distribution/rooms/${editId}`, {
      name: editForm.name, bedCount: Number(editForm.bedCount),
      positionId: editForm.positionId || null, positionDetail: editForm.positionDetail || null,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setEditId(null) },
  })
  const deleteMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/distribution/rooms/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)', zIndex: 1000, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      <div style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 12, padding: isMobile ? 16 : 28, width: 540, maxWidth: 'calc(100vw - 2rem)', maxHeight: isMobile ? '90dvh' : '85vh', display: 'flex', flexDirection: 'column', gap: 16 }}>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
          <h2 style={{ margin: 0, fontSize: 17, color: 'var(--acf-eeeeee,#eeeeee)' }}>{t('admin.playerDistribution.manageRoomsTitle')}</h2>
          <button onClick={onClose} style={{ background: 'none', border: 0, color: 'var(--acf-666666,#666666)', fontSize: 22, lineHeight: 1, cursor: 'pointer', padding: '0 2px' }} title={t('admin.playerDistribution.close')}>×</button>
        </div>
        <div style={{ overflowY: 'auto', flex: 1, display: 'flex', flexDirection: 'column', gap: 6 }}>
          {rooms.length === 0 && <p style={{ color: 'var(--acf-555555,#555555)', fontSize: 13 }}>{t('admin.playerDistribution.noRoomsYet')}</p>}
          {rooms.map(r => {
            const posName = positions.find(p => p.id === r.positionId)?.name
            return (
              <div key={r.id}>
                {editId === r.id ? (
                  <div style={{ padding: 10, background: 'var(--ac-111111,#111111)', borderRadius: 8, border: '1px solid var(--ac-2a2a2a,#2a2a2a)', display: 'flex', flexDirection: 'column', gap: 8 }}>
                    <RoomFormRow f={editForm} setF={setEditForm} positions={positions} />
                    <div style={{ display: 'flex', gap: 8 }}>
                      <button onClick={() => updateMut.mutate()} style={{ padding: '4px 14px', background: '#4466ff', border: 0, borderRadius: 6, color: '#fff', cursor: 'pointer', fontSize: 13 }}>{t('admin.playerDistribution.save')}</button>
                      <button onClick={() => setEditId(null)} style={{ padding: '4px 10px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 6, color: 'var(--acf-aaaaaa,#aaaaaa)', cursor: 'pointer', fontSize: 13 }}>{t('admin.playerDistribution.cancel')}</button>
                    </div>
                  </div>
                ) : (
                  <div style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '6px 4px', borderBottom: '1px solid var(--ac-1e1e1e,#1e1e1e)' }}>
                    <span style={{ flex: 1, color: 'var(--acf-cccccc,#cccccc)', fontSize: 13 }}>
                      {r.name}
                      {posName && <span style={{ color: 'var(--acf-555555,#555555)', marginLeft: 6 }}>({posName})</span>}
                      {r.positionDetail && <span style={{ color: 'var(--acf-555555,#555555)', marginLeft: 4 }}>{r.positionDetail}</span>}
                    </span>
                    <span style={{ color: 'var(--acf-444444,#444444)', fontSize: 11, whiteSpace: 'nowrap' }}>{r.bedCount} {t('admin.playerDistribution.slotsAbbrev')}</span>
                    {r.x != null && <span style={{ color: 'var(--acf-888888,#888888)', display: 'inline-flex' }}><MaterialIcon name="location_on" size={14} title={t('admin.playerDistribution.onMap')} /></span>}
                    <button onClick={() => { setEditId(r.id); setEditForm({ name: r.name, bedCount: r.bedCount, positionId: r.positionId || '', positionDetail: r.positionDetail || '' }) }}
                      style={{ padding: isMobile ? '7px 10px' : '3px 8px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-3a3a3a,#3a3a3a)', borderRadius: 6, color: 'var(--acf-888888,#888888)', cursor: 'pointer', fontSize: 12 }}>✎</button>
                    <button onClick={() => deleteMut.mutate(r.id)}
                      style={{ padding: isMobile ? '7px 10px' : '3px 8px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-3a3a3a,#3a3a3a)', borderRadius: 6, color: 'var(--acf-e05a5a,#e05a5a)', cursor: 'pointer', fontSize: 12 }}>✕</button>
                  </div>
                )}
              </div>
            )
          })}
        </div>
        <div style={{ padding: 12, background: 'var(--ac-111111,#111111)', borderRadius: 8, border: '1px solid var(--ac-2a2a2a,#2a2a2a)', display: 'flex', flexDirection: 'column', gap: 8 }}>
          <p style={{ margin: 0, fontSize: 11, color: 'var(--acf-555555,#555555)' }}>{t('admin.playerDistribution.newRoomTitle')}</p>
          <RoomFormRow f={form} setF={setForm} positions={positions} />
          <button onClick={() => { if (form.name.trim()) createMut.mutate() }}
            style={{ alignSelf: 'flex-start', padding: '6px 16px', background: '#4466ff', border: 0, borderRadius: 8, color: '#fff', cursor: 'pointer' }}>
            + {t('admin.playerDistribution.add')}
          </button>
        </div>
        <button onClick={onClose} style={{ alignSelf: 'flex-end', padding: '6px 20px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 8, color: 'var(--acf-aaaaaa,#aaaaaa)', cursor: 'pointer' }}>
          {t('admin.playerDistribution.close')}
        </button>
      </div>
    </div>
  )
}

// ── ParticipantListPanel ──────────────────────────────────────────────────────

interface ParticipantSection {
  /** undefined = keine Überschrift (ohne Lagergruppen), null = ohne Lagergruppe */
  camp: CampGroup | null | undefined
  count: number
  groups: [string, Participant[]][]
}

function ParticipantListPanel({ sections, placedIds, dragRegId, layoutEdit, onDragStart, onDragEnd, onUnassignDrop, totalCount, searchTerm = '', targetRoom, targetHint, onParticipantClick, fullWidth, hint }: {
  sections: ParticipantSection[]
  /** Wer schon ein Bett oder einen Platz auf dem Lageplan hat */
  placedIds: Set<string>
  dragRegId: string | null
  layoutEdit: boolean
  onDragStart: (id: string) => void
  onDragEnd: () => void
  onUnassignDrop: () => void
  totalCount: number
  searchTerm?: string
  /** Markiertes Zimmer: ein Klick auf eine Person fügt sie dort ins nächste freie Bett ein */
  targetRoom?: { name: string }
  /** Hinweis zum markierten Ziel, sonst der für Zimmer */
  targetHint?: string
  onParticipantClick?: (id: string) => void
  /** Handy: volle Breite statt Seitenspalte, scrollt mit der Seite */
  fullWidth?: boolean
  /** Hinweis über der Liste, solange kein Zimmer markiert ist (Handy) */
  hint?: string | null
}) {
  const { t } = useTranslation()
  const [dragOver, setDragOver] = useState(false)
  const { mode, overrides } = useContext(TileCtx)

  return (
    <div
      onDragOver={(e) => { if (!layoutEdit) { e.preventDefault(); setDragOver(true) } }}
      onDragLeave={() => setDragOver(false)}
      onDrop={() => { setDragOver(false); onUnassignDrop() }}
      style={{
        width: fullWidth ? '100%' : 220,
        flexShrink: 0,
        borderRight: fullWidth ? undefined : `1px solid ${dragOver ? 'var(--ac-4466ff,#4466ff)' : 'var(--ac-1e1e1e,#1e1e1e)'}`,
        background: dragOver ? 'var(--ac-0a0f1e,#0a0f1e)' : 'var(--ac-111111,#111111)',
        overflowY: fullWidth ? undefined : 'auto',
        padding: fullWidth ? '12px' : '12px 8px',
        transition: 'border-color 0.1s, background 0.1s',
      }}
    >
      <p style={{ fontSize: 11, color: 'var(--acf-444444,#444444)', margin: '0 0 10px', textTransform: 'uppercase', letterSpacing: '0.08em' }}>
        {t('admin.playerDistribution.participantsCount', { count: totalCount })}
      </p>
      {hint && !targetRoom && (
        <div style={{ fontSize: 12, lineHeight: 1.4, color: 'var(--acf-999999,#999999)', background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 6, padding: '8px 10px', margin: '0 0 10px' }}>
          {hint}
        </div>
      )}
      {targetRoom && (
        <div data-testid="click-assign-hint" style={{ fontSize: 11, lineHeight: 1.4, color: 'var(--acf-9db4ff,#9db4ff)', background: 'var(--ac-0d1a33,#0d1a33)', border: `1px solid ${SELECTED_COLOR}`, borderRadius: 6, padding: '6px 8px', margin: '0 0 10px' }}>
          {targetHint ?? t('admin.playerDistribution.clickToAssign', { room: targetRoom.name })}
        </div>
      )}
      {sections.map(section => (
      <section key={section.camp === undefined ? '__all__' : section.camp?.id ?? '__none__'} style={{ marginBottom: section.camp === undefined ? 0 : 18 }}>
      {section.camp !== undefined && (
        <div data-camp-section={section.camp?.name ?? ''} style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 8, paddingBottom: 5, borderBottom: `2px solid ${section.camp?.color ?? 'var(--ac-444444,#444444)'}` }}>
          {section.camp && <CampBadge camp={section.camp} size={24} />}
          <span style={{ fontSize: 13, fontWeight: 600, color: 'var(--acf-cccccc,#cccccc)', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
            {section.camp?.name ?? t('admin.campGroups.without')}
          </span>
          <span style={{ fontSize: 11, color: 'var(--acf-888888,#888888)', marginLeft: 'auto', flexShrink: 0 }}>{section.count}</span>
        </div>
      )}
      {section.groups.map(([group, members]) => (
        <div key={group || '__none__'} style={{ marginBottom: 14 }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 6 }}>
            {/* Farbe je Gruppe nur in dieser Darstellung, sonst stünden zwei Farbsysteme nebeneinander */}
            {mode === 'group' && (
              <div style={{ width: 20, height: 20, background: groupScheme(group, overrides).bg, borderRadius: 4, flexShrink: 0, display: 'flex', alignItems: 'center', justifyContent: 'center', color: groupScheme(group, overrides).text, fontSize: 9, fontWeight: 700 }}>
                {groupInitials(group)}
              </div>
            )}
            <span style={{ fontSize: 11, color: 'var(--acf-888888,#888888)', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{group || t('admin.playerDistribution.noGroup')}</span>
            <span style={{ fontSize: 10, color: 'var(--at-muted)', marginLeft: 'auto', flexShrink: 0 }}>{members.length}</span>
          </div>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, paddingLeft: 4 }}>
            {members.map(p => (
              <ParticipantCard
                key={p.id}
                participant={p}
                size={60}
                assigned={placedIds.has(p.id)}
                searchHit={matchesSearch(p, searchTerm)}
                dragging={dragRegId === p.id}
                draggable={!layoutEdit}
                onDragStart={() => onDragStart(p.id)}
                onDragEnd={onDragEnd}
                onClick={targetRoom && onParticipantClick ? () => onParticipantClick(p.id) : undefined}
                clickTitle={targetRoom ? targetHint ?? t('admin.playerDistribution.clickToAssign', { room: targetRoom.name }) : undefined}
              />
            ))}
          </div>
        </div>
      ))}
      </section>
      ))}
      {totalCount === 0 && <p style={{ color: 'var(--at-muted)', fontSize: 13 }}>{t('admin.playerDistribution.noActiveRegistrations')}</p>}
    </div>
  )
}

// ── MultiSelectFilter ─────────────────────────────────────────────────────────

function MultiSelectFilter({ options, selected, onChange, alignRight, large }: {
  options: string[]
  selected: string[]
  onChange: (v: string[]) => void
  /** Ausklapper am rechten Rand ausrichten (Handy, rechte Spalte: sonst ragt er über den Bildschirm) */
  alignRight?: boolean
  /** Größere Schaltfläche (Handy) */
  large?: boolean
}) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!open) return
    const handler = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', handler)
    return () => document.removeEventListener('mousedown', handler)
  }, [open])

  const visible = search ? options.filter(o => o.toLowerCase().includes(search.toLowerCase())) : options
  const active = selected.length > 0

  const toggle = (v: string) =>
    onChange(selected.includes(v) ? selected.filter(s => s !== v) : [...selected, v])

  const label = selected.length === 0 ? t('admin.playerDistribution.all') : selected.length === 1 ? selected[0] : `${selected.length} ×`

  return (
    <div ref={ref} style={{ position: 'relative', width: '100%' }}>
      <button onClick={() => setOpen(v => !v)} style={{
        width: '100%', background: active ? 'var(--ac-0d1a2a,#0d1a2a)' : 'var(--ac-111111,#111111)',
        border: `1px solid ${active ? 'var(--ac-4466ff,#4466ff)' : 'var(--ac-2a2a2a,#2a2a2a)'}`, borderRadius: 4,
        padding: large ? '8px 10px' : '2px 6px', color: active ? 'var(--acf-88aaff,#88aaff)' : large ? 'var(--acf-999999,#999999)' : 'var(--acf-555555,#555555)',
        fontSize: large ? 13 : 11, cursor: 'pointer', textAlign: 'left',
        overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap',
      }}>
        {label}
      </button>
      {open && (
        <div style={{
          position: 'absolute', top: '100%', ...(alignRight ? { right: 0 } : { left: 0 }), marginTop: 2, zIndex: 300,
          background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 6,
          minWidth: 160, maxWidth: 240, maxHeight: 220, display: 'flex', flexDirection: 'column',
          boxShadow: '0 4px 16px rgba(0,0,0,0.7)',
        }}>
          <input autoFocus value={search} onChange={e => setSearch(e.target.value)}
            placeholder={t('admin.playerDistribution.search')}
            style={{ padding: '5px 8px', background: 'var(--ac-111111,#111111)', border: 0, borderBottom: '1px solid var(--ac-222222,#222222)', color: 'var(--acf-cccccc,#cccccc)', fontSize: large ? 16 : 11, outline: 'none' }} />
          <div style={{ overflowY: 'auto', flex: 1 }}>
            <label style={{ display: 'flex', gap: 6, alignItems: 'center', padding: '4px 8px', cursor: 'pointer', borderBottom: '1px solid var(--ac-1a1a1a,#1a1a1a)' }}>
              <input type="checkbox" checked={selected.length === 0} onChange={() => onChange([])}
                style={{ accentColor: 'var(--ac-4466ff,#4466ff)', flexShrink: 0 }} />
              <span style={{ fontSize: 11, color: 'var(--acf-666666,#666666)' }}>{t('admin.playerDistribution.all')}</span>
            </label>
            {visible.map(o => (
              <label key={o} style={{ display: 'flex', gap: 6, alignItems: 'center', padding: '4px 8px', cursor: 'pointer',
                background: selected.includes(o) ? 'var(--ac-0d1a2a,#0d1a2a)' : 'transparent' }}>
                <input type="checkbox" checked={selected.includes(o)} onChange={() => toggle(o)}
                  style={{ accentColor: 'var(--ac-4466ff,#4466ff)', flexShrink: 0 }} />
                <span style={{ fontSize: 11, color: selected.includes(o) ? 'var(--acf-88aaff,#88aaff)' : 'var(--acf-aaaaaa,#aaaaaa)',
                  overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{o}</span>
              </label>
            ))}
            {visible.length === 0 && <p style={{ fontSize: 11, color: 'var(--acf-444444,#444444)', padding: '6px 8px', margin: 0 }}>{t('admin.playerDistribution.noMatches')}</p>}
          </div>
          {active && (
            <button onClick={() => onChange([])}
              style={{ padding: '4px 8px', background: 'none', border: 0, borderTop: '1px solid var(--ac-222222,#222222)', color: 'var(--acf-555555,#555555)', fontSize: 11, cursor: 'pointer', textAlign: 'left' }}>
              ✕ {t('admin.playerDistribution.clearSelection')}
            </button>
          )}
        </div>
      )}
    </div>
  )
}

// ── Main Page ─────────────────────────────────────────────────────────────────

type ViewMode = 'graphic' | 'map' | 'table'
type TableField = 'name' | 'gruppe' | 'lager' | 'ticket' | 'raum' | 'platz'

export default function PlayerDistributionPage() {
  const { t } = useTranslation()
  const { slug } = useParams<{ slug: string }>()
  const [searchParams] = useSearchParams()
  const qc = useQueryClient()
  const mapImageRef = useRef<HTMLDivElement>(null)
  const isMobile = useIsMobile()

  const navigate = useNavigate()
  // Der Plan-Editor führt mit ?view=map&area=… auf die Karte des Areals zurück
  const [view, setView] = useState<ViewMode>(() => searchParams.get('view') === 'map' ? 'map' : 'graphic')
  // Handy, Blockansicht: Teilnehmer und Zimmer abwechselnd statt nebeneinander
  const [mobilePane, setMobilePane] = useState<'participants' | 'rooms'>('rooms')
  const paneTopRef = useRef<HTMLDivElement>(null)
  // Beim Wechsel an den Anfang der Liste springen (sonst bleibt man mitten in der anderen Liste stehen)
  const switchPane = (pane: 'participants' | 'rooms') => {
    setMobilePane(pane)
    requestAnimationFrame(() => {
      const el = paneTopRef.current
      const scroller = document.querySelector('.admin-layout > div:last-child')
      if (el && scroller && el.getBoundingClientRect().top < scroller.getBoundingClientRect().top) el.scrollIntoView({ block: 'start' })
    })
  }
  const [layoutEdit, setLayoutEdit] = useState(false)
  const [selectedPosId, setSelectedPosId] = useState<string | null>(() => searchParams.get('area'))
  const [showPositions, setShowPositions] = useState(false)
  const [showRooms, setShowRooms] = useState(false)
  const [showGroups, setShowGroups] = useState(false)
  const [showSyncDialog, setShowSyncDialog] = useState(false)
  const [selectedRoomId, setSelectedRoomId] = useState<string | null>(null)
  const [selectedPlotKey, setSelectedPlotKey] = useState<string | null>(null)
  const [dragPlotKey, setDragPlotKey] = useState<string | null>(null)
  const [mapZoom, setMapZoom] = useState(1)
  const [dragRegId, setDragRegId] = useState<string | null>(null)
  const [draggingRoomId, setDraggingRoomId] = useState<string | null>(null)
  const [hoveredMapRoomId, setHoveredMapRoomId] = useState<string | null>(null)
  const [participantSearch, setParticipantSearch] = useState('')
  // Objekt statt Text: Derselbe Hinweis noch einmal startet die Anzeigezeit neu
  const [assignNotice, setAssignNotice] = useState<{ text: string } | null>(null)
  useEffect(() => {
    if (!assignNotice) return
    const timer = setTimeout(() => setAssignNotice(null), 8000)
    return () => clearTimeout(timer)
  }, [assignNotice])
  // Kartenansicht: rechts geöffnete Zimmer, oben das zuletzt geöffnete; Umsortieren per Ziehen am Griff
  const [openRoomIds, setOpenRoomIds] = useState<string[]>([])
  const [dragOpenRoomId, setDragOpenRoomId] = useState<string | null>(null)
  const [openDrop, setOpenDrop] = useState<{ id: string; after: boolean } | null>(null)
  // In der Blockansicht markiertes Zimmer ist beim Wechsel zur Karte dort geöffnet; ein schon offenes rückt ins Bild
  useEffect(() => {
    if (view !== 'map' || !selectedRoomId) return
    setOpenRoomIds(prev => prev.includes(selectedRoomId) ? prev : [selectedRoomId, ...prev])
    requestAnimationFrame(() => document.querySelector(`[data-open-room="${selectedRoomId}"]`)?.scrollIntoView({ block: 'nearest' }))
  }, [view, selectedRoomId])
  // Escape hebt die Markierung auf und schließt den Hinweis
  useEffect(() => {
    if (!selectedRoomId && !selectedPlotKey && !assignNotice) return
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') { setSelectedRoomId(null); setSelectedPlotKey(null); setAssignNotice(null) } }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [selectedRoomId, selectedPlotKey, assignNotice])
  const [filterCategory, setFilterCategory] = useState(() => searchParams.get('category') ?? '')
  const [groupColorOverrides, setGroupColorOverrides] = useState<Record<string, GroupScheme>>(() => {
    try {
      const raw = localStorage.getItem(`larp_dist_group_colors_${slug}`)
      return raw ? JSON.parse(raw) : {}
    } catch { return {} }
  })

  const [filterCamp, setFilterCamp] = useState('')
  const [tileChoice, setTileChoice] = useState<TileMode>(() => {
    try { return TILE_MODES.find(m => m === localStorage.getItem(TILE_MODE_KEY)) ?? 'crest' } catch { return 'crest' }
  })
  const changeTileMode = (mode: TileMode) => {
    setTileChoice(mode)
    try { localStorage.setItem(TILE_MODE_KEY, mode) } catch { /* */ }
  }

  // Undo stack
  const undoStackRef = useRef<Array<{ registrationId: string; prevRoomId: string | null; prevSlotIndex: number; prevMarker?: MapMarker }>>([])
  const [canUndo, setCanUndo] = useState(false)

  // Table sort + filter
  const [tableSortField, setTableSortField] = useState<TableField | null>(null)
  const [tableSortDir, setTableSortDir] = useState<'asc' | 'desc'>('asc')
  const [tableNameFilter, setTableNameFilter] = useState('')
  const [tableMultiFilters, setTableMultiFilters] = useState<Record<'gruppe' | 'lager' | 'ticket' | 'raum' | 'platz', string[]>>({
    gruppe: [], lager: [], ticket: [], raum: [], platz: [],
  })

  const { data, isLoading } = useQuery<DistributionData>({
    queryKey: ['distribution', slug],
    queryFn: () => apiClient.get<DistributionData>(`/events/${slug}/distribution`).then(r => r.data),
    enabled: !!slug,
  })

  const { data: storedPlans } = useQuery<StoredSitePlan[]>({
    queryKey: ['distribution-plans', slug],
    queryFn: () => apiClient.get<StoredSitePlan[]>(`/events/${slug}/distribution/plans`).then(r => r.data),
    enabled: !!slug,
  })

  const assignMut = useMutation({
    mutationFn: (body: { registrationId: string; roomId: string | null; slotIndex: number }) =>
      apiClient.put(
        `/events/${slug}/distribution/registrations/${body.registrationId}/assignment`,
        { roomId: body.roomId, slotIndex: body.slotIndex }
      ),
    // Auch nach einem Fehler neu laden: Die Ansicht zeigt die Änderung schon vorher
    onSettled: () => qc.invalidateQueries({ queryKey: ['distribution', slug] }),
  })

  const markerMut = useMutation({
    mutationFn: ({ registrationId, ...place }: MapMarker) =>
      apiClient.put(`/events/${slug}/distribution/registrations/${registrationId}/marker`, place),
    // Z. B. Platz inzwischen voll oder gelöscht: Liste und Plan zeigen nach dem Neuladen den wahren Stand
    onError: () => {
      setAssignNotice({ text: t('admin.playerDistribution.placeFailed') })
      qc.invalidateQueries({ queryKey: ['distribution-plans', slug] })
    },
    onSettled: () => qc.invalidateQueries({ queryKey: ['distribution', slug] }),
  })

  // Kurzer Weg ohne Areale und Räume: Grundriss hochladen, Personen direkt darauf ziehen. Der Plan braucht ein Areal, das
  // entsteht dabei von selbst.
  const planFileRef = useRef<HTMLInputElement>(null)
  const planMut = useMutation({
    mutationFn: async ({ file, positionId }: { file: File; positionId?: string }) => {
      // Vor dem Anlegen des Areals prüfen
      const problem = await uploadProblem(file, t)
      if (problem) throw new UploadRejected(problem)
      const id = positionId ?? (await apiClient.post<{ id: string }>(`/events/${slug}/distribution/positions`, { name: t('admin.playerDistribution.planName') })).data.id
      const fd = new FormData()
      fd.append('file', file)
      try {
        await apiClient.post(`/events/${slug}/distribution/positions/${id}/background`, fd, { headers: { 'Content-Type': 'multipart/form-data' } })
      } catch (err) {
        // Bild nicht lesbar: das eben angelegte leere Areal nicht stehen lassen
        if (!positionId) await apiClient.delete(`/events/${slug}/distribution/positions/${id}`).catch(() => {})
        throw err
      }
      return id
    },
    onSuccess: id => { setSelectedPosId(id); setView('map') },
    onSettled: () => qc.invalidateQueries({ queryKey: ['distribution', slug] }),
  })

  // Plan zeichnen: am gewählten Areal, sonst an einem neuen
  const drawPlanMut = useMutation({
    mutationFn: async (positionId?: string) =>
      positionId ?? (await apiClient.post<{ id: string }>(`/events/${slug}/distribution/positions`, { name: t('admin.playerDistribution.planName') })).data.id,
    onSuccess: id => {
      qc.invalidateQueries({ queryKey: ['distribution', slug] })
      navigate(`/admin/distribution/${slug}/plan/${id}`)
    },
  })

  const campMut = useMutation({
    mutationFn: ({ id, campGroupId }: { id: string; campGroupId: string | null }) =>
      apiClient.put(`/events/${slug}/camp-groups/registrations/${id}`, { campGroupId }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['distribution', slug] })
      qc.invalidateQueries({ queryKey: ['camp-groups', slug] })
    },
  })

  const { data: locationDiff } = useQuery({ ...locationDiffQuery(slug), enabled: !!slug && !!data, staleTime: 30_000 })
  const refreshDiff = () => qc.invalidateQueries({ queryKey: ['location-diff', slug] })
  const { data: perms } = useMyPermissions()

  const updateRoomPosMut = useMutation({
    mutationFn: ({ roomId, x, y }: { roomId: string; x: number; y: number }) =>
      apiClient.patch(`/events/${slug}/distribution/rooms/${roomId}/position`, { x, y }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['distribution', slug] }),
  })

  const clearRoomPosMut = useMutation({
    mutationFn: (roomId: string) =>
      apiClient.delete(`/events/${slug}/distribution/rooms/${roomId}/position`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['distribution', slug] }),
  })

  // Derived data
  const participantMap = useMemo(() => {
    const m = new Map<string, Participant>()
    data?.participants.forEach(p => m.set(p.id, p))
    return m
  }, [data?.participants])

  const assignmentByReg = useMemo(() => {
    const m = new Map<string, Assignment>()
    data?.assignments.forEach(a => m.set(a.registrationId, a))
    return m
  }, [data?.assignments])

  const markerByReg = useMemo(() => new Map((data?.markers ?? []).map(m => [m.registrationId, m])), [data?.markers])
  const placedIds = useMemo(() => new Set([...assignmentByReg.keys(), ...markerByReg.keys()]), [assignmentByReg, markerByReg])

  const plans = useMemo(() => new Map((storedPlans ?? []).map(p => [p.positionId, p.plan])), [storedPlans])
  const plots = useMemo((): Plot[] => {
    const people = new Map<string, string[]>()
    for (const m of data?.markers ?? []) {
      if (!m.shapeId) continue
      const key = plotKey(m.positionId, m.shapeId)
      people.set(key, [...(people.get(key) ?? []), m.registrationId])
    }
    return (data?.positions ?? []).flatMap(position => {
      const doc = plans.get(position.id)
      return (doc?.shapes ?? []).filter(takesPeople).map(shape => {
        const key = plotKey(position.id, shape.id)
        return { key, position, shape, areaM2: areaM2(shape, doc!.unitsPerMeter), people: people.get(key) ?? [] }
      })
    })
  }, [data?.markers, data?.positions, plans])
  const plotMap = useMemo(() => new Map(plots.map(p => [p.key, p])), [plots])
  const plotOf = (m: MapMarker | undefined) => m?.shapeId ? plotMap.get(plotKey(m.positionId, m.shapeId)) : undefined
  const selectedPlot = selectedPlotKey ? plotMap.get(selectedPlotKey) : undefined

  const camps = useMemo(() => new Map((data?.campGroups ?? []).map(c => [c.id, c])), [data?.campGroups])
  // Ohne Lagergruppen gibt es nur die Farben je Gruppe
  const tileMode: TileMode = camps.size === 0 ? 'group' : tileChoice
  const tileContext = useMemo(() => ({ mode: tileMode, camps, overrides: groupColorOverrides }), [tileMode, camps, groupColorOverrides])

  const roomMap = useMemo(() => {
    const m = new Map<string, Room>()
    data?.rooms.forEach(r => m.set(r.id, r))
    return m
  }, [data?.rooms])

  const positionMap = useMemo(() => {
    const m = new Map<string, Position>()
    data?.positions.forEach(p => m.set(p.id, p))
    return m
  }, [data?.positions])

  const overbookedRoomIds = useMemo(() => {
    if (!data) return new Set<string>()
    const counts = new Map<string, number>()
    data.assignments.forEach(a => counts.set(a.roomId, (counts.get(a.roomId) ?? 0) + 1))
    return new Set(data.rooms.filter(r => (counts.get(r.id) ?? 0) > r.bedCount).map(r => r.id))
  }, [data])

  const categoryOptions = useMemo(() =>
    [...new Set(data?.participants.map(p => p.participantCategoryName).filter((c): c is string => !!c) ?? [])].sort(),
    [data?.participants])

  const filteredParticipants = useMemo(() => {
    if (!data) return []
    return data.participants.filter(p =>
      (!filterCategory || p.participantCategoryName === filterCategory)
      // Eine inzwischen gelöschte Lagergruppe filtert nicht mehr
      && (!filterCamp || (filterCamp !== 'none' && !camps.has(filterCamp)) || (p.campGroupId ?? 'none') === filterCamp))
  }, [data, filterCategory, filterCamp, camps])

  const sections = useMemo((): ParticipantSection[] => {
    const byGroup = (people: Participant[]) => {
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
    if (tileMode === 'group') return [{ camp: undefined, count: filteredParticipants.length, groups: byGroup(filteredParticipants) }]
    return [...camps.values(), null]
      .map(camp => {
        const people = filteredParticipants.filter(p => (p.campGroupId ?? null) === (camp?.id ?? null))
        return { camp, count: people.length, groups: byGroup(people) }
      })
      .filter(s => s.count > 0)
  }, [filteredParticipants, camps, tileMode])

  const roomsByPosition = useMemo(() => {
    if (!data) return []
    const posMap = new Map<string | null, Room[]>()
    posMap.set(null, [])
    data.positions.forEach(p => posMap.set(p.id, []))
    data.rooms.forEach(r => {
      const key = r.positionId ?? null
      if (!posMap.has(key)) posMap.set(key, [])
      posMap.get(key)!.push(r)
    })
    const result: { position?: Position; rooms: Room[]; plots: Plot[] }[] = []
    data.positions.forEach(p => {
      const rooms = posMap.get(p.id) ?? []
      const own = plots.filter(x => x.position.id === p.id).sort((a, b) => a.shape.name.localeCompare(b.shape.name, uiLocale(), { numeric: true }))
      if (rooms.length > 0 || own.length > 0) result.push({ position: p, rooms, plots: own })
    })
    const unpositioned = posMap.get(null) ?? []
    if (unpositioned.length > 0) result.push({ position: undefined, rooms: unpositioned, plots: [] })
    return result
  }, [data, plots])

  const distinctGroups = useMemo(() =>
    [...new Set(data?.participants.map(p => p.assignedGroup).filter((g): g is string => !!g) ?? [])].sort(),
    [data?.participants])

  const tableOptions = useMemo(() => ({
    gruppe: [...new Set(data?.participants.map(p => p.assignedGroup).filter((g): g is string => !!g) ?? [])].sort(),
    lager:  data?.campGroups.map(c => c.name) ?? [],
    ticket: [...new Set(data?.participants.map(p => p.participantCategoryName).filter((t): t is string => !!t) ?? [])].sort(),
    raum:   [...new Set([...(data?.rooms.map(r => r.name) ?? []), ...plots.map(p => p.shape.name)])].filter(Boolean).sort((a, b) => a.localeCompare(b, uiLocale(), { numeric: true })),
    platz:  [...new Set(data?.positions.map(p => p.name) ?? [])].sort(),
  }), [data, plots])

  // Map view derived data
  const selectedPosition = useMemo(() =>
    data?.positions.find(p => p.id === selectedPosId) ?? data?.positions[0],
    [data?.positions, selectedPosId])

  const mapRooms = useMemo(() =>
    data?.rooms.filter(r => r.positionId === selectedPosition?.id && r.x != null && r.y != null) ?? [],
    [data?.rooms, selectedPosition?.id])

  const stagingRooms = useMemo(() =>
    data?.rooms.filter(r => r.positionId === selectedPosition?.id && (r.x == null || r.y == null)) ?? [],
    [data?.rooms, selectedPosition?.id])

  const handleGroupColorChange = (g: string, scheme: GroupScheme | null) => {
    setGroupColorOverrides(prev => {
      const next = { ...prev }
      if (scheme === null) delete next[g]
      else next[g] = scheme
      try { localStorage.setItem(`larp_dist_group_colors_${slug}`, JSON.stringify(next)) } catch { /* */ }
      return next
    })
  }

  // Table rows (sorted + filtered)
  const tableRows = useMemo(() => {
    if (!data) return []
    type Row = { p: Participant; a: Assignment | undefined; room: Room | undefined; areal: string | undefined; place: string | undefined; onMap: boolean; camp: CampGroup | undefined }
    let rows: Row[] = data.participants.map(p => {
      const a = assignmentByReg.get(p.id)
      const room = a ? roomMap.get(a.roomId) : undefined
      const marker = markerByReg.get(p.id)
      const positionId = room ? room.positionId : marker?.positionId
      const areal = positionId ? positionMap.get(positionId)?.name : undefined
      const plot = marker?.shapeId ? plotMap.get(plotKey(marker.positionId, marker.shapeId)) : undefined
      return { p, a, room, areal, place: room?.name ?? (plot ? plot.shape.name || plot.position.name : undefined), onMap: !!marker, camp: p.campGroupId ? camps.get(p.campGroupId) : undefined }
    })
    if (tableNameFilter) {
      const q = tableNameFilter.toLowerCase()
      rows = rows.filter(r => `${r.p.firstName} ${r.p.lastName}`.toLowerCase().includes(q))
    }
    const mf = tableMultiFilters
    if (mf.gruppe.length > 0) rows = rows.filter(r => r.p.assignedGroup != null && mf.gruppe.includes(r.p.assignedGroup))
    if (mf.lager.length > 0) rows = rows.filter(r => r.camp != null && mf.lager.includes(r.camp.name))
    if (mf.ticket.length > 0) rows = rows.filter(r => r.p.participantCategoryName != null && mf.ticket.includes(r.p.participantCategoryName))
    if (mf.raum.length > 0)   rows = rows.filter(r => r.place != null && mf.raum.includes(r.place))
    if (mf.platz.length > 0)  rows = rows.filter(r => r.areal != null && mf.platz.includes(r.areal))
    if (tableSortField) {
      rows = [...rows].sort((x, y) => {
        let a = '', b = ''
        switch (tableSortField) {
          case 'name':   a = `${x.p.lastName} ${x.p.firstName}`; b = `${y.p.lastName} ${y.p.firstName}`; break
          case 'gruppe': a = x.p.assignedGroup ?? ''; b = y.p.assignedGroup ?? ''; break
          case 'lager':  a = x.camp?.name ?? ''; b = y.camp?.name ?? ''; break
          case 'ticket': a = x.p.participantCategoryName ?? ''; b = y.p.participantCategoryName ?? ''; break
          case 'raum':   a = x.place ?? ''; b = y.place ?? ''; break
          case 'platz':  a = x.areal ?? ''; b = y.areal ?? ''; break
        }
        const cmp = a.localeCompare(b, uiLocale(), { numeric: true })
        return tableSortDir === 'asc' ? cmp : -cmp
      })
    }
    return rows
  }, [data, assignmentByReg, markerByReg, plotMap, camps, roomMap, positionMap, tableNameFilter, tableMultiFilters, tableSortField, tableSortDir])

  // Handlers
  const rememberForUndo = (registrationId: string) => {
    const prev = assignmentByReg.get(registrationId)
    undoStackRef.current.push({
      registrationId,
      prevRoomId: prev?.roomId ?? null,
      prevSlotIndex: prev?.slotIndex ?? 0,
      prevMarker: markerByReg.get(registrationId),
    })
    if (undoStackRef.current.length > 50) undoStackRef.current.shift()
    setCanUndo(true)
  }

  const doAssign = (registrationId: string, roomId: string | null, slotIndex: number, trackUndo = true) => {
    if (trackUndo) rememberForUndo(registrationId)
    qc.setQueryData<DistributionData>(['distribution', slug], old => {
      if (!old) return old
      const filtered = old.assignments.filter(a =>
        a.registrationId !== registrationId &&
        !(roomId && a.roomId === roomId && a.slotIndex === slotIndex)
      )
      if (roomId !== null) filtered.push({ id: `opt-${Date.now()}`, roomId, registrationId, slotIndex })
      return { ...old, assignments: filtered, markers: old.markers.filter(m => m.registrationId !== registrationId) }
    })
    assignMut.mutate({ registrationId, roomId, slotIndex })
  }

  // Frei auf den Lageplan legen oder dort verschieben; ein bisheriges Bett wird frei
  const doPlaceOnMap = (marker: MapMarker, trackUndo = true) => {
    if (trackUndo) rememberForUndo(marker.registrationId)
    qc.setQueryData<DistributionData>(['distribution', slug], old => old && {
      ...old,
      assignments: old.assignments.filter(a => a.registrationId !== marker.registrationId),
      markers: [...old.markers.filter(m => m.registrationId !== marker.registrationId), marker],
    })
    markerMut.mutate(marker)
  }

  const handleParticipantDrop = (roomId: string, slotIndex: number) => {
    if (!dragRegId) return
    const regId = dragRegId
    setDragRegId(null)
    doAssign(regId, roomId, slotIndex)
  }

  const handleUnassignDrop = () => {
    if (!dragRegId) return
    const regId = dragRegId
    setDragRegId(null)
    doAssign(regId, null, 0)
  }

  const handleDoubleClickUnassign = (regId: string) => {
    doAssign(regId, null, 0)
  }

  // Ein Klick auf ein Zimmer markiert es (Block- und Kartenansicht gemeinsam), ein zweiter hebt die Markierung auf
  const toggleSelectedRoom = (roomId: string) => {
    setSelectedRoomId(prev => prev === roomId ? null : roomId)
    setSelectedPlotKey(null)
    setAssignNotice(null)
  }

  // Kartenansicht: Klick auf ein Zimmer öffnet es rechts (neu geöffnete oben) und markiert es. Schon offene bleiben an
  // ihrem Platz, damit eine selbst gewählte Reihenfolge hält.
  const openRoom = (roomId: string) => {
    setOpenRoomIds(prev => prev.includes(roomId) ? prev : [roomId, ...prev])
    setSelectedRoomId(roomId)
    setSelectedPlotKey(null)
    setAssignNotice(null)
  }
  const closeRoom = (roomId: string) => {
    setOpenRoomIds(prev => prev.filter(id => id !== roomId))
    if (selectedRoomId === roomId) { setSelectedRoomId(null); setAssignNotice(null) }
  }
  const closeAllRooms = () => {
    setOpenRoomIds([])
    setSelectedRoomId(null)
    setAssignNotice(null)
  }
  const moveOpenRoom = (roomId: string, targetId: string, after: boolean) => {
    if (roomId === targetId) return
    setOpenRoomIds(prev => {
      const rest = prev.filter(id => id !== roomId)
      const i = rest.indexOf(targetId)
      if (i < 0 || !prev.includes(roomId)) return prev
      rest.splice(after ? i + 1 : i, 0, roomId)
      return rest
    })
  }

  const assignToFreeBed = (regId: string, roomId: string | null) => {
    const room = roomId ? roomMap.get(roomId) : undefined
    if (!room || !data) return
    const current = assignmentByReg.get(regId)
    if (current?.roomId === room.id) return
    const taken = new Set(data.assignments.filter(a => a.roomId === room.id).map(a => a.slotIndex))
    const free = Array.from({ length: room.bedCount }, (_, i) => i).find(i => !taken.has(i))
    if (free === undefined) {
      setAssignNotice({ text: t('admin.playerDistribution.roomFull', { room: room.name }) })
      return
    }
    setAssignNotice(null)
    doAssign(regId, room.id, free)
  }

  /** Auf einem gezeichneten Platz unterbringen; x/y = Ablagepunkt in Prozent, sonst die Mitte des Platzes */
  const placeOnPlot = (regId: string, plot: Plot, at?: { x: number; y: number }) => {
    if (!at && plot.people.includes(regId)) return
    const taken = plot.people.filter(id => id !== regId).length
    if (plot.shape.capacity && taken >= plot.shape.capacity) {
      setAssignNotice({ text: t('admin.playerDistribution.plotFull', { plot: plot.shape.name || plot.position.name }) })
      return
    }
    setAssignNotice(null)
    const doc = plans.get(plot.position.id)!
    const [cx, cy] = labelPoint(flatten(plot.shape)).at
    const clamp = (v: number) => Math.max(0, Math.min(100, v))
    doPlaceOnMap({
      registrationId: regId, positionId: plot.position.id, shapeId: plot.shape.id,
      x: clamp(at?.x ?? cx / doc.width * 100), y: clamp(at?.y ?? cy / doc.height * 100),
    })
  }
  const handleDropOnPlot = (plot: Plot) => {
    if (!dragRegId) return
    const regId = dragRegId
    setDragRegId(null)
    placeOnPlot(regId, plot)
  }
  const toggleSelectedPlot = (key: string) => {
    setSelectedPlotKey(prev => prev === key ? null : key)
    setSelectedRoomId(null)
    setAssignNotice(null)
  }

  // Klick auf eine Person in der Liste links: auf den markierten Platz bzw. ins erste freie Bett des markierten Zimmers
  const handleClickAssign = (regId: string) => selectedPlot ? placeOnPlot(regId, selectedPlot) : assignToFreeBed(regId, selectedRoomId)

  // Person auf ein Zimmer gezogen, ohne ein Bett zu treffen (Block oder Zimmer auf dem Lageplan)
  const handleDropOnRoom = (roomId: string) => {
    if (!dragRegId) return
    const regId = dragRegId
    setDragRegId(null)
    assignToFreeBed(regId, roomId)
  }

  const handleUndo = () => {
    const entry = undoStackRef.current.pop()
    if (!entry) return
    setCanUndo(undoStackRef.current.length > 0)
    if (entry.prevMarker) doPlaceOnMap(entry.prevMarker, false)
    else doAssign(entry.registrationId, entry.prevRoomId, entry.prevSlotIndex, false)
  }

  /** Platz unter der Maus; liegen mehrere übereinander (Zimmer in einer Hütte), der kleinste */
  const plotAt = (e: React.DragEvent): Plot | undefined => {
    const doc = selectedPosition && plans.get(selectedPosition.id)
    if (!doc || !mapImageRef.current) return undefined
    const rect = mapImageRef.current.getBoundingClientRect()
    const at: [number, number] = [(e.clientX - rect.left) / rect.width * doc.width, (e.clientY - rect.top) / rect.height * doc.height]
    return plots
      .filter(p => p.position.id === selectedPosition.id && pointInPolygon(at, flatten(p.shape)))
      .sort((a, b) => polygonArea(flatten(a.shape)) - polygonArea(flatten(b.shape)))[0]
  }

  const handleMapDrop = (e: React.DragEvent) => {
    e.preventDefault()
    setDragPlotKey(null)
    const roomId = e.dataTransfer.getData('application/x-room-id')
    const regId = isPersonDrag(e, dragRegId) ? dragRegId : null
    if ((!roomId && !regId) || !mapImageRef.current) return
    const rect = mapImageRef.current.getBoundingClientRect()
    const x = Math.max(0, Math.min(100, ((e.clientX - rect.left) / rect.width) * 100))
    const y = Math.max(0, Math.min(100, ((e.clientY - rect.top) / rect.height) * 100))
    if (regId) {
      setDragRegId(null)
      const plot = plotAt(e)
      if (plot) placeOnPlot(regId, plot, { x, y })
      else if (selectedPosition) doPlaceOnMap({ registrationId: regId, positionId: selectedPosition.id, x, y })
      return
    }
    updateRoomPosMut.mutate({ roomId, x, y })
    setDraggingRoomId(null)
  }

  const selectedPlan = selectedPosition && plans.get(selectedPosition.id)
  const mapOccupancy = new Map(plots.filter(p => p.position.id === selectedPosition?.id).map(p => [p.shape.id, p.people.length]))
  const highlighted = plotMap.get(dragPlotKey ?? '') ?? selectedPlot
  const highlightShapeId = highlighted && highlighted.position.id === selectedPosition?.id ? highlighted.shape.id : null

  const btnBase: React.CSSProperties = { padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, cursor: 'pointer', fontSize: 13, fontWeight: 500, fontFamily: 'inherit', color: 'var(--acf-e0e0e0,#e0e0e0)' }
  const toggleBtn = (active: boolean): React.CSSProperties => ({
    ...btnBase,
    background: active ? 'var(--ac-2a3a5a,#2a3a5a)' : 'var(--ac-232323,#232323)',
    color: active ? 'var(--acf-88aaff,#88aaff)' : 'var(--acf-e0e0e0,#e0e0e0)',
    borderColor: active ? 'var(--ac-3a5a9a,#3a5a9a)' : 'var(--ac-444444,#444444)',
  })
  const planUploadButton = (
    <button onClick={() => planFileRef.current?.click()} disabled={planMut.isPending} data-testid="plan-upload"
      style={{ padding: '8px 20px', background: '#4466ff', border: 0, borderRadius: 8, color: '#fff', cursor: 'pointer', opacity: planMut.isPending ? 0.6 : 1 }}>
      {planMut.isPending ? t('admin.playerDistribution.loading') : t('admin.playerDistribution.uploadPlan')}
    </button>
  )
  const planArea = selectedPosition ?? data?.positions[0]
  const drawPlanButton = (
    <button onClick={() => drawPlanMut.mutate(planArea?.id)} disabled={drawPlanMut.isPending} style={btnBase} data-testid="draw-plan">
      ✎ {t('admin.playerDistribution.drawPlan')}
    </button>
  )
  const planError = planMut.isError && (
    <p role="alert" style={{ margin: 0, fontSize: 13, color: 'var(--acf-ff8888,#ff8888)', overflowWrap: 'anywhere' }}>
      {/* Fehler vom Server haben eine Antwort, die eigene Prüfung bringt ihren Text mit */}
      {planMut.error instanceof UploadRejected ? planMut.error.message : uploadErrorText(planMut.error, t, t('admin.playerDistribution.uploadPlanFailed'))}
    </p>
  )
  const headerSelect = (active: boolean): React.CSSProperties => ({
    background: active ? 'var(--ac-1a2a1a,#1a2a1a)' : 'var(--ac-111111,#111111)',
    border: `1px solid ${active ? 'var(--ac-3a6a3a,#3a6a3a)' : 'var(--ac-2a2a2a,#2a2a2a)'}`,
    borderRadius: 6, padding: isMobile ? '7px 8px' : '3px 8px', fontSize: isMobile ? 16 : 12, maxWidth: 220,
    color: active ? 'var(--acf-88cc88,#88cc88)' : 'var(--acf-555555,#555555)', cursor: 'pointer', outline: 'none',
  })
  // Lagergruppe einer Person: nach der Gruppe oder von Hand (Vorrang)
  const campSelect = (p: Participant, large = false) => (
    <select value={p.campGroupManual ? p.campGroupId ?? '' : ''} disabled={campMut.isPending} data-camp-select={p.id}
      aria-label={t('admin.campGroups.of', { name: `${p.firstName} ${p.lastName}` })}
      onChange={e => campMut.mutate({ id: p.id, campGroupId: e.target.value || null })}
      style={{ background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 4, padding: large ? '7px 8px' : '2px 6px', fontSize: large ? 16 : 12, color: 'var(--acf-aaaaaa,#aaaaaa)', minWidth: 0, maxWidth: large ? '100%' : 200 }}>
      <option value="">{t('admin.campGroups.byGroup', {
        name: p.assignedGroup ? data?.campGroups.find(c => c.groups.some(g => groupKey(g) === groupKey(p.assignedGroup)))?.name ?? '—' : '—',
      })}</option>
      {data?.campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
    </select>
  )
  const viewBtn = (v: ViewMode): React.CSSProperties => toggleBtn(view === v)

  if (isLoading) return <div style={{ padding: 40, color: 'var(--acf-666666,#666666)' }}>{t('admin.playerDistribution.loading')}</div>
  if (!data) return <div style={{ padding: 40, color: 'var(--acf-e05a5a,#e05a5a)' }}>{t('admin.playerDistribution.notFound')}</div>

  const totalBeds = data.rooms.reduce((s, r) => s + r.bedCount, 0)
  const assignedCount = data.assignments.length
  const visibleCount = filteredParticipants.length

  const commonRoomBlockProps = {
    assignments: data.assignments,
    participantMap,
    dragRegId,
    draggingRoomId,
    layoutEdit,
    onParticipantDrop: handleParticipantDrop,
    onParticipantDropOnRoom: handleDropOnRoom,
    onParticipantDragStart: (id: string) => setDragRegId(id),
    onParticipantDragEnd: () => { setDragRegId(null); setDragPlotKey(null) },
    onRoomDragStart: (id: string) => setDraggingRoomId(id),
    onRoomDragEnd: () => setDraggingRoomId(null),
    onParticipantDoubleClick: handleDoubleClickUnassign,
    onParticipantRemove: handleDoubleClickUnassign,
    searchTerm: participantSearch,
  }

  const roomBlockOverbooked = (roomId: string) => overbookedRoomIds.has(roomId)
  const selectedRoom = selectedRoomId ? roomMap.get(selectedRoomId) : undefined
  const openRooms = openRoomIds.map(id => roomMap.get(id)).filter((r): r is Room => !!r)
  const participantListProps = {
    sections,
    placedIds,
    dragRegId,
    layoutEdit: false,
    onDragStart: (id: string) => setDragRegId(id),
    onDragEnd: () => { setDragRegId(null); setDragPlotKey(null) },
    onUnassignDrop: handleUnassignDrop,
    totalCount: visibleCount,
    searchTerm: participantSearch,
    targetRoom: selectedPlot ? { name: selectedPlot.shape.name || selectedPlot.position.name } : selectedRoom,
    targetHint: selectedPlot ? t('admin.playerDistribution.clickToPlot', { plot: selectedPlot.shape.name || selectedPlot.position.name }) : undefined,
    onParticipantClick: handleClickAssign,
  }
  const plotBlockProps = {
    participantMap,
    dragRegId,
    searchTerm: participantSearch,
    onSelect: toggleSelectedPlot,
    onDrop: handleDropOnPlot,
    onPersonDragStart: (id: string) => setDragRegId(id),
    onPersonDragEnd: () => { setDragRegId(null); setDragPlotKey(null) },
    onRemove: (id: string) => doAssign(id, null, 0),
  }
  const searchInput = (
    <input
      placeholder={t('admin.playerDistribution.searchParticipants')}
      value={participantSearch}
      onChange={e => setParticipantSearch(e.target.value)}
      style={{
        background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 6,
        padding: isMobile ? '8px 10px' : '4px 10px', fontSize: isMobile ? 16 : 12, color: 'var(--acf-cccccc,#cccccc)', outline: 'none', width: isMobile ? '100%' : 180,
        borderColor: participantSearch ? SEARCH_COLOR : 'var(--at-border)',
      }}
    />
  )

  return (
  <TileCtx.Provider value={tileContext}>
    <div style={isMobile
      ? { display: 'flex', flexDirection: 'column', minHeight: '100%' }
      : { height: 'calc(100vh - 56px)', display: 'flex', flexDirection: 'column', overflow: 'hidden' }}>

      {/* Header */}
      <div style={{ padding: '10px 16px', background: 'var(--ac-111111,#111111)', borderBottom: '1px solid var(--ac-222222,#222222)', display: 'flex', alignItems: 'center', gap: 10, flexShrink: 0, flexWrap: 'wrap' }}>
        <Link to="/admin/distribution" style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>← {t('admin.playerDistribution.backToDistribution')}</Link>
        <div className="max-md:hidden" style={{ width: 2, height: 24, background: 'var(--ac-555555,#555555)', borderRadius: 1, flexShrink: 0 }} />
        <Link to={`/admin/tickets/${slug}`} style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>{t('admin.playerDistribution.ticketQuota')}</Link>
        <div className="max-md:hidden" style={{ width: 2, height: 24, background: 'var(--ac-555555,#555555)', borderRadius: 1, flexShrink: 0 }} />
        <span className="max-md:basis-full" style={{ fontSize: 15, color: 'var(--acf-dddddd,#dddddd)', fontWeight: 600 }}>{t('admin.playerDistribution.title')}</span>
        <span style={{ color: 'var(--acf-444444,#444444)', fontSize: 12 }}>
          {data.rooms.length === 0
            ? t('admin.playerDistribution.participantsCount', { count: visibleCount })
            : visibleCount !== data.participants.length
            ? t('admin.playerDistribution.statsLabelFiltered', { assigned: assignedCount, totalBeds, visible: visibleCount, total: data.participants.length })
            : t('admin.playerDistribution.statsLabel', { assigned: assignedCount, totalBeds, visible: visibleCount })}
          {data.markers.length > 0 && ` · ${t('admin.playerDistribution.statsOnMap', { count: data.markers.length })}`}
        </span>
        {categoryOptions.length > 1 && (
          <select
            value={filterCategory}
            onChange={e => setFilterCategory(e.target.value)}
            style={headerSelect(!!filterCategory)}
          >
            <option value="">{t('admin.playerDistribution.allCategories')}</option>
            {categoryOptions.map(c => <option key={c} value={c}>{c}</option>)}
          </select>
        )}
        {camps.size > 0 && (
          <>
            <select value={filterCamp} onChange={e => setFilterCamp(e.target.value)} aria-label={t('admin.campGroups.title')} style={headerSelect(!!filterCamp)}>
              <option value="">{t('admin.campGroups.all')}</option>
              {data.campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
              <option value="none">{t('admin.campGroups.without')}</option>
            </select>
            <select value={tileMode} onChange={e => changeTileMode(e.target.value as TileMode)} aria-label={t('admin.playerDistribution.tiles')} title={t('admin.playerDistribution.tiles')} style={headerSelect(false)}>
              {TILE_MODES.map(m => <option key={m} value={m}>{t(`admin.playerDistribution.tileMode.${m}`)}</option>)}
            </select>
          </>
        )}
        <div style={{ marginLeft: 'auto', display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
          {view === 'map' && !isMobile && (
            <button
              onClick={() => { setLayoutEdit(v => !v); setDragRegId(null); setDraggingRoomId(null) }}
              style={{ ...btnBase, background: layoutEdit ? 'var(--ac-2a1a00,#2a1a00)' : 'var(--ac-1a1a1a,#1a1a1a)', color: layoutEdit ? 'var(--acf-ffaa44,#ffaa44)' : 'var(--acf-666666,#666666)', borderColor: layoutEdit ? 'var(--ac-4a3a00,#4a3a00)' : 'var(--ac-333333,#333333)' }}>
              {layoutEdit ? t('admin.playerDistribution.layoutOn') : t('admin.playerDistribution.layoutOff')}
            </button>
          )}
          <button
            onClick={handleUndo}
            disabled={!canUndo}
            style={{ ...btnBase, background: 'var(--ac-1a1a1a,#1a1a1a)', color: canUndo ? 'var(--acf-aaaaaa,#aaaaaa)' : 'var(--acf-333333,#333333)', borderColor: canUndo ? 'var(--ac-333333,#333333)' : 'var(--ac-222222,#222222)' }}
            title={t('admin.playerDistribution.undoTooltip')}>
            {t('admin.playerDistribution.undo')}
          </button>
          <button onClick={() => setView('graphic')} style={viewBtn('graphic')}>{t('admin.playerDistribution.viewBlocks')}</button>
          <button onClick={() => setView('map')} style={viewBtn('map')}>{t('admin.playerDistribution.viewMap')}</button>
          <button onClick={() => setView('table')} style={viewBtn('table')}>{t('admin.playerDistribution.viewTable')}</button>
          <span className="max-md:hidden" style={{ width: 1, height: 20, background: 'var(--ac-2a2a2a,#2a2a2a)' }} />
          <button onClick={() => setShowGroups(true)} style={btnBase}>{t('admin.playerDistribution.groups')}</button>
          <button onClick={() => setShowPositions(true)} style={btnBase}>{t('admin.playerDistribution.areas')}</button>
          <button onClick={() => setShowRooms(true)} style={btnBase}>{t('admin.playerDistribution.rooms')}</button>
        </div>
      </div>

      {/* ── Location: Neues auffällig, reine Abweichungen (z. B. bewusst behalten) nur dezent ── */}
      {locationDiff?.hasChanges && (() => {
        const added = locationDiff.items.filter(isNewItem).length, changed = locationDiff.items.length - added
        return (
          <div data-testid="location-banner" style={{ background: added ? 'var(--ac-1a1500,#1a1500)' : 'var(--ac-111111,#111111)', borderBottom: `1px solid ${added ? 'var(--ac-3a3000,#3a3000)' : 'var(--ac-222222,#222222)'}`, padding: '8px 16px', display: 'flex', alignItems: 'center', gap: 12, flexShrink: 0, flexWrap: 'wrap' }}>
            <span style={{ color: added ? 'var(--acf-ffcc44,#ffcc44)' : 'var(--acf-888888,#888888)', fontSize: 13 }}>
              {[added && t('admin.locationSync.bannerNew', { count: added }), changed && t('admin.locationSync.bannerChanged', { count: changed })].filter(Boolean).join(' · ')}
            </span>
            <button onClick={() => setShowSyncDialog(true)}
              style={{ padding: isMobile ? '8px 14px' : '3px 12px', background: added ? '#4466ff' : 'var(--ac-232323,#232323)', border: `1px solid ${added ? '#4466ff' : 'var(--ac-444444,#444444)'}`, borderRadius: 6, color: added ? '#ffffff' : 'var(--acf-cccccc,#cccccc)', fontSize: 12, cursor: 'pointer' }}>
              {t('admin.locationSync.bannerOpen')}
            </button>
          </div>
        )
      })()}

      {/* ── Table view ── */}
      {view === 'table' && (() => {
        const toggleSort = (f: TableField) => {
          if (tableSortField === f) setTableSortDir(d => d === 'asc' ? 'desc' : 'asc')
          else { setTableSortField(f); setTableSortDir('asc') }
        }
        const thSort = (f: TableField, label: string) => (
          <th key={f} onClick={() => toggleSort(f)}
            style={{ textAlign: 'left', padding: '6px 12px', fontWeight: 400, cursor: 'pointer', userSelect: 'none',
              color: tableSortField === f ? 'var(--acf-88aaff,#88aaff)' : 'var(--acf-555555,#555555)' }}>
            {label}{tableSortField === f ? (tableSortDir === 'asc' ? ' ↑' : ' ↓') : ''}
          </th>
        )
        const setMF = (k: keyof typeof tableMultiFilters) => (v: string[]) =>
          setTableMultiFilters(prev => ({ ...prev, [k]: v }))
        const nameInp: React.CSSProperties = {
          width: '100%', background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 4,
          padding: '2px 6px', color: 'var(--acf-aaaaaa,#aaaaaa)', fontSize: 11, outline: 'none', boxSizing: 'border-box',
        }
        if (isMobile) {
          const filterLabel: React.CSSProperties = { fontSize: 11, color: 'var(--acf-666666,#666666)', marginBottom: 3, display: 'block' }
          const ctl: React.CSSProperties = { background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 4, padding: '8px 10px', color: 'var(--acf-cccccc,#cccccc)', fontSize: 16, outline: 'none' }
          const filterCell = (k: keyof typeof tableMultiFilters, label: string, right: boolean) => (
            <div style={{ minWidth: 0 }}>
              <span style={filterLabel}>{label}</span>
              <MultiSelectFilter options={tableOptions[k]} selected={tableMultiFilters[k]} onChange={setMF(k)} alignRight={right} large />
            </div>
          )
          return (
            <div style={{ padding: 12, display: 'flex', flexDirection: 'column', gap: 10 }}>
              <input style={{ ...ctl, width: '100%' }} value={tableNameFilter} placeholder={t('admin.playerDistribution.filterPlaceholder')}
                aria-label={t('admin.playerDistribution.colName')} onChange={e => setTableNameFilter(e.target.value)} />
              <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0,1fr) minmax(0,1fr)', gap: 8 }}>
                {filterCell('gruppe', t('admin.playerDistribution.colGroup'), false)}
                {camps.size > 0 && filterCell('lager', t('admin.campGroups.one'), true)}
                {filterCell('ticket', t('admin.playerDistribution.colTicket'), camps.size === 0)}
                {filterCell('raum', t('admin.playerDistribution.colRoom'), camps.size > 0)}
                {filterCell('platz', t('admin.playerDistribution.colArea'), camps.size === 0)}
              </div>
              {/* Sortierung als Auswahl statt Spaltenköpfen */}
              <div style={{ display: 'flex', gap: 8 }}>
                <select value={tableSortField ?? ''} aria-label={t('admin.playerDistribution.sortBy')}
                  onChange={e => { setTableSortField((e.target.value || null) as TableField | null); setTableSortDir('asc') }}
                  style={{ ...ctl, flex: 1, minWidth: 0 }}>
                  <option value="">{t('admin.playerDistribution.sortNone')}</option>
                  <option value="name">{t('admin.playerDistribution.colName')}</option>
                  <option value="gruppe">{t('admin.playerDistribution.colGroup')}</option>
                  {camps.size > 0 && <option value="lager">{t('admin.campGroups.one')}</option>}
                  <option value="ticket">{t('admin.playerDistribution.colTicket')}</option>
                  <option value="raum">{t('admin.playerDistribution.colRoom')}</option>
                  <option value="platz">{t('admin.playerDistribution.colArea')}</option>
                </select>
                <button onClick={() => setTableSortDir(d => d === 'asc' ? 'desc' : 'asc')} disabled={!tableSortField}
                  aria-label={tableSortDir === 'asc' ? t('admin.playerDistribution.sortAsc') : t('admin.playerDistribution.sortDesc')}
                  style={{ ...ctl, width: 44, cursor: 'pointer', opacity: tableSortField ? 1 : 0.4 }}>
                  {tableSortDir === 'asc' ? '↑' : '↓'}
                </button>
              </div>
              <div style={{ fontSize: 11, color: 'var(--acf-555555,#555555)' }}>{t('admin.playerDistribution.tableCount', { count: tableRows.length })}</div>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                {tableRows.map(({ p, place, areal, onMap, camp }) => {
                  const scheme = p.assignedGroup ? groupScheme(p.assignedGroup, groupColorOverrides) : null
                  return (
                    <div key={p.id} style={{ background: 'var(--ac-161616,#161616)', border: '1px solid var(--ac-222222,#222222)', borderRadius: 8, padding: '8px 10px', display: 'flex', flexDirection: 'column', gap: 4 }}>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <span style={{ flex: 1, minWidth: 0, color: 'var(--acf-dddddd,#dddddd)', fontSize: 14, fontWeight: 600, overflowWrap: 'anywhere' }}>{p.firstName} {p.lastName}</span>
                        {p.assignedGroup && scheme && (
                          <span style={{ display: 'inline-flex', alignItems: 'center', gap: 5, minWidth: 0, maxWidth: '45%' }}>
                            <span style={{ width: 18, height: 18, flexShrink: 0, background: scheme.bg, borderRadius: 4, display: 'inline-flex', alignItems: 'center', justifyContent: 'center', color: scheme.text, fontSize: 9, fontWeight: 700 }}>
                              {groupInitials(p.assignedGroup)}
                            </span>
                            <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', fontSize: 12, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{p.assignedGroup}</span>
                          </span>
                        )}
                      </div>
                      <div style={{ display: 'flex', flexWrap: 'wrap', columnGap: 10, rowGap: 2, fontSize: 12 }}>
                        <span style={{ color: place ? 'var(--acf-cccccc,#cccccc)' : 'var(--acf-555555,#555555)', fontWeight: place ? 600 : 400 }}>{place ?? (onMap ? t('admin.playerDistribution.onMap') : t('admin.playerDistribution.unassigned'))}{areal ? <span style={{ color: 'var(--acf-777777,#777777)' }}> · {areal}</span> : null}</span>
                        <span style={{ color: 'var(--acf-666666,#666666)' }}>{p.participantCategoryName ?? '—'}</span>
                      </div>
                      {camps.size > 0 && (
                        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                          {camp && <CampBadge camp={camp} size={26} />}
                          {campSelect(p, true)}
                        </div>
                      )}
                    </div>
                  )
                })}
              </div>
            </div>
          )
        }
        return (
        <div style={{ flex: 1, overflowY: 'auto', padding: 20 }}>
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 13 }}>
            <thead>
              <tr style={{ borderBottom: '1px solid var(--ac-222222,#222222)' }}>
                {thSort('name',   t('admin.playerDistribution.colName'))}
                {thSort('gruppe', t('admin.playerDistribution.colGroup'))}
                {camps.size > 0 && thSort('lager', t('admin.campGroups.one'))}
                {thSort('ticket', t('admin.playerDistribution.colTicket'))}
                {thSort('raum',   t('admin.playerDistribution.colRoom'))}
                {thSort('platz',  t('admin.playerDistribution.colArea'))}
              </tr>
              <tr>
                <th style={{ padding: '4px 8px' }}>
                  <input style={nameInp} value={tableNameFilter} placeholder={t('admin.playerDistribution.filterPlaceholder')}
                    onChange={e => setTableNameFilter(e.target.value)} />
                </th>
                <th style={{ padding: '4px 8px' }}>
                  <MultiSelectFilter options={tableOptions.gruppe} selected={tableMultiFilters.gruppe} onChange={setMF('gruppe')} />
                </th>
                {camps.size > 0 && (
                  <th style={{ padding: '4px 8px' }}>
                    <MultiSelectFilter options={tableOptions.lager} selected={tableMultiFilters.lager} onChange={setMF('lager')} />
                  </th>
                )}
                <th style={{ padding: '4px 8px' }}>
                  <MultiSelectFilter options={tableOptions.ticket} selected={tableMultiFilters.ticket} onChange={setMF('ticket')} />
                </th>
                <th style={{ padding: '4px 8px' }}>
                  <MultiSelectFilter options={tableOptions.raum} selected={tableMultiFilters.raum} onChange={setMF('raum')} />
                </th>
                <th style={{ padding: '4px 8px' }}>
                  <MultiSelectFilter options={tableOptions.platz} selected={tableMultiFilters.platz} onChange={setMF('platz')} />
                </th>
              </tr>
            </thead>
            <tbody>
              {tableRows.map(({ p, place, areal, onMap, camp }) => {
                const scheme = p.assignedGroup ? groupScheme(p.assignedGroup, groupColorOverrides) : null
                return (
                  <tr key={p.id} style={{ borderBottom: '1px solid var(--ac-1a1a1a,#1a1a1a)' }}>
                    <td style={{ padding: '7px 12px', color: 'var(--acf-cccccc,#cccccc)' }}>{p.firstName} {p.lastName}</td>
                    <td style={{ padding: '7px 12px' }}>
                      {p.assignedGroup && scheme
                        ? <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                            <span style={{ width: 18, height: 18, background: scheme.bg, borderRadius: 4, display: 'inline-flex', alignItems: 'center', justifyContent: 'center', color: scheme.text, fontSize: 9, fontWeight: 700 }}>
                              {groupInitials(p.assignedGroup)}
                            </span>
                            <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{p.assignedGroup}</span>
                          </span>
                        : <span style={{ color: 'var(--acf-444444,#444444)' }}>—</span>}
                    </td>
                    {camps.size > 0 && (
                      <td style={{ padding: '7px 12px' }}>
                        <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                          {camp ? <CampBadge camp={camp} size={20} /> : <span style={{ width: 20 }} />}
                          {campSelect(p)}
                        </span>
                      </td>
                    )}
                    <td style={{ padding: '7px 12px', color: 'var(--acf-666666,#666666)' }}>{p.participantCategoryName ?? '—'}</td>
                    <td style={{ padding: '7px 12px', color: place || onMap ? 'var(--acf-cccccc,#cccccc)' : 'var(--at-muted)' }}>{place ?? (onMap ? t('admin.playerDistribution.onMap') : '—')}</td>
                    <td style={{ padding: '7px 12px', color: areal ? 'var(--acf-aaaaaa,#aaaaaa)' : 'var(--at-muted)' }}>{areal ?? '—'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
        )
      })()}

      {/* ── Graphic (blocks) view ── */}
      {/* Handy: Umschalter Teilnehmer/Zimmer, bleibt beim Scrollen oben stehen */}
      {view === 'graphic' && isMobile && <div ref={paneTopRef} aria-hidden="true" />}
      {view === 'graphic' && isMobile && (
        <div role="tablist" style={{ position: 'sticky', top: 0, zIndex: 20, display: 'flex', gap: 6, padding: '8px 12px', background: 'var(--ac-111111,#111111)', borderBottom: '1px solid var(--ac-222222,#222222)' }}>
          {(['participants', 'rooms'] as const).map(pane => (
            <button key={pane} role="tab" aria-selected={mobilePane === pane} onClick={() => switchPane(pane)}
              style={{ ...toggleBtn(mobilePane === pane), flex: 1, padding: '9px 8px' }}>
              {pane === 'participants'
                ? t('admin.playerDistribution.mobileParticipants', { count: visibleCount })
                : data.rooms.length === 0 && plots.length > 0
                ? t('admin.playerDistribution.mobilePlots', { count: plots.length })
                : t('admin.playerDistribution.mobileRooms', { assigned: assignedCount, totalBeds })}
            </button>
          ))}
        </div>
      )}
      {view === 'graphic' && (
        <div style={isMobile ? { display: 'flex', flexDirection: 'column' } : { flex: 1, display: 'flex', overflow: 'hidden' }}>
          {(!isMobile || mobilePane === 'participants') && (
            <ParticipantListPanel {...participantListProps} fullWidth={isMobile}
              hint={isMobile ? t('admin.playerDistribution.mobilePickRoomFirst') : null} />
          )}
          {(!isMobile || mobilePane === 'rooms') && (
          <div style={isMobile
            ? { padding: 12, display: 'flex', flexDirection: 'column', gap: 20 }
            : { flex: 1, overflowY: 'auto', padding: 20, display: 'flex', flexDirection: 'column', gap: 24 }}
            onClick={() => { setSelectedRoomId(null); setSelectedPlotKey(null); setAssignNotice(null) }}>
            {data.rooms.length + plots.length > 0 && (
              <div style={{ display: 'flex', justifyContent: isMobile ? 'stretch' : 'flex-end', marginBottom: isMobile ? 0 : -12, flexDirection: isMobile ? 'column' : 'row', gap: 8 }} onClick={e => e.stopPropagation()}>
                {searchInput}
                {isMobile && !selectedRoom && !selectedPlot && (
                  <p style={{ margin: 0, fontSize: 12, lineHeight: 1.4, color: 'var(--acf-888888,#888888)' }}>{t('admin.playerDistribution.mobileAssignHint')}</p>
                )}
              </div>
            )}
            {data.rooms.length + plots.length === 0 && (
              <div style={{ color: 'var(--acf-444444,#444444)', fontSize: 14, paddingTop: 40, textAlign: 'center' }}>
                <p>{t('admin.playerDistribution.noRoomsYet')}</p>
                <button onClick={() => setShowRooms(true)} style={{ padding: '8px 20px', background: '#4466ff', border: 0, borderRadius: 8, color: '#fff', cursor: 'pointer', marginTop: 8 }}>
                  {t('admin.playerDistribution.createRooms')}
                </button>
                {/* Der Lageplan ist ein Werkzeug für den Computer */}
                {!isMobile && (
                  <div style={{ marginTop: 28, display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 10 }}>
                    <p style={{ margin: 0, maxWidth: 460, lineHeight: 1.5, color: 'var(--acf-888888,#888888)' }}>{t('admin.playerDistribution.planInstead')}</p>
                    {data.positions.some(p => p.backgroundImageUrl)
                      ? <button onClick={() => setView('map')} style={btnBase}>{t('admin.playerDistribution.toMap')}</button>
                      : planUploadButton}
                    {planError}
                    {drawPlanButton}
                  </div>
                )}
              </div>
            )}
            {roomsByPosition.map(({ position, rooms, plots: areaPlots }) => (
              <div key={position?.id ?? '__none__'}>
                <h3 style={{ margin: '0 0 10px', fontSize: 12, color: 'var(--acf-888888,#888888)', fontWeight: 600, textTransform: 'uppercase', letterSpacing: '0.06em' }}>
                  {position?.name ?? t('admin.playerDistribution.noArea')}
                </h3>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>
                  {rooms.map(r => (
                    <RoomBlock key={r.id} room={r} {...commonRoomBlockProps} overbooked={roomBlockOverbooked(r.id)}
                      selected={selectedRoomId === r.id} onSelect={toggleSelectedRoom} />
                  ))}
                  {areaPlots.map(p => <PlotBlock key={p.key} plot={p} {...plotBlockProps} selected={selectedPlotKey === p.key} />)}
                </div>
              </div>
            ))}
          </div>
          )}
        </div>
      )}

      {/* Handy: Leiste zum markierten Zimmer — wechselt zwischen Zimmern und Teilnehmern, zeigt die Belegung */}
      {view === 'graphic' && isMobile && (selectedRoom || selectedPlot) && (() => {
        const used = selectedPlot ? selectedPlot.people.length : data.assignments.filter(a => a.roomId === selectedRoom!.id).length
        const beds = selectedPlot ? selectedPlot.shape.capacity : selectedRoom!.bedCount
        const name = selectedPlot ? selectedPlot.shape.name || selectedPlot.position.name : selectedRoom!.name
        return (
          <div style={{ position: 'sticky', bottom: 0, zIndex: 20, marginTop: 'auto', display: 'flex', alignItems: 'center', gap: 8, padding: '10px 12px', background: 'var(--ac-0d1a33,#0d1a33)', borderTop: `2px solid ${SELECTED_COLOR}` }}>
            <div style={{ flex: 1, minWidth: 0 }}>
              <div style={{ color: 'var(--acf-dddddd,#dddddd)', fontSize: 14, fontWeight: 600, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{name}</div>
              <div style={{ color: beds && used >= beds ? 'var(--acf-e05a5a,#e05a5a)' : 'var(--acf-9db4ff,#9db4ff)', fontSize: 12 }}>
                {!beds ? t('admin.playerDistribution.mobilePeople', { count: used })
                  : t(selectedPlot ? 'admin.playerDistribution.mobilePlaces' : 'admin.playerDistribution.mobileOccupancy', { used, beds })}
              </div>
            </div>
            <button onClick={() => switchPane(mobilePane === 'rooms' ? 'participants' : 'rooms')}
              style={{ ...btnBase, background: '#4466ff', borderColor: '#4466ff', color: '#fff', padding: '9px 14px' }}>
              {mobilePane === 'rooms' ? t('admin.playerDistribution.mobileAddPeople') : t('admin.playerDistribution.mobileDone')}
            </button>
            <button onClick={() => { setSelectedRoomId(null); setSelectedPlotKey(null); setAssignNotice(null) }}
              aria-label={t('admin.playerDistribution.mobileUnselect')} title={t('admin.playerDistribution.mobileUnselect')}
              style={{ ...btnBase, padding: '9px 12px' }}>×</button>
          </div>
        )
      })()}

      {/* Platz oder Zimmer voll usw.: fest im Fenster, damit es auch bei gescrollter Liste zu sehen ist (Handy: über der Leiste) */}
      {assignNotice && (
        <div role="alert" data-testid="assign-notice"
          style={{ position: 'fixed', left: '50%', bottom: isMobile ? 84 : 28, transform: 'translateX(-50%)', zIndex: 90, boxSizing: 'border-box', width: 'max-content', maxWidth: 'min(520px, calc(100vw - 24px))',
            display: 'flex', alignItems: 'center', gap: 12, padding: '10px 10px 10px 16px', borderRadius: 8, fontSize: 14, fontWeight: 600, lineHeight: 1.4,
            color: 'var(--acf-ffb0b0,#ffb0b0)', background: 'var(--ac-2a1010,#2a1010)', border: '1px solid var(--ac-e05a5a,#e05a5a)', boxShadow: '0 6px 24px rgba(0,0,0,0.5)' }}>
          <span style={{ minWidth: 0, overflowWrap: 'anywhere' }}>{assignNotice.text}</span>
          <button type="button" onClick={() => setAssignNotice(null)} aria-label={t('admin.playerDistribution.close')} title={t('admin.playerDistribution.close')}
            style={{ flexShrink: 0, width: isMobile ? 40 : 28, height: isMobile ? 40 : 28, padding: 0, background: 'none', border: 0, color: 'inherit', fontSize: 18, lineHeight: 1, cursor: 'pointer' }}>×</button>
        </div>
      )}

      {/* Handy: Lageplan ist ein Desktop-Werkzeug */}
      {view === 'map' && isMobile && (
        <div style={{ padding: '32px 20px', textAlign: 'center', color: 'var(--acf-888888,#888888)', display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 14 }}>
          <span style={{ fontSize: 32 }} aria-hidden="true">🗺</span>
          <p style={{ margin: 0, fontSize: 14, lineHeight: 1.5, maxWidth: 320 }}>{t('admin.playerDistribution.mapDesktopOnly')}</p>
          <button onClick={() => setView('graphic')} style={{ ...btnBase, background: '#4466ff', borderColor: '#4466ff', color: '#fff', padding: '9px 18px' }}>
            {t('admin.playerDistribution.toBlocks')}
          </button>
        </div>
      )}

      {/* ── Map view ── */}
      {view === 'map' && !isMobile && (
        <div style={{ flex: 1, display: 'flex', overflow: 'hidden' }}>
          {/* Left: participant list (hidden in layout-edit mode for more map space) */}
          {!layoutEdit && (
            <ParticipantListPanel {...participantListProps} hint={t('admin.playerDistribution.mapDragHint')} />
          )}

          {/* Right: position tabs + map canvas */}
          <div style={{ flex: 1, display: 'flex', flexDirection: 'column', overflow: 'hidden' }}>

            {/* Position tabs + search */}
            <div style={{ display: 'flex', gap: 4, padding: '8px 12px', borderBottom: '1px solid var(--ac-1a1a1a,#1a1a1a)', flexShrink: 0, overflowX: 'auto', alignItems: 'center' }}>
              {data.positions.map(p => (
                <button key={p.id}
                  onClick={() => setSelectedPosId(p.id)}
                  style={{
                    padding: '5px 14px', border: 0, borderRadius: 6, cursor: 'pointer', fontSize: 13, whiteSpace: 'nowrap',
                    background: selectedPosition?.id === p.id ? '#4466ff' : 'var(--ac-1a1a1a,#1a1a1a)',
                    color: selectedPosition?.id === p.id ? '#fff' : 'var(--acf-666666,#666666)',
                  }}>
                  {p.name}
                  {p.backgroundImageUrl && <span style={{ marginLeft: 4, opacity: 0.6 }}>🖼</span>}
                </button>
              ))}
              <div style={{ marginLeft: 'auto', flexShrink: 0, display: 'flex', gap: 6, alignItems: 'center' }}>
                {selectedPlan && (
                  <>
                    <button onClick={() => setMapZoom(z => Math.max(0.5, z / 1.25))} style={btnBase} aria-label={t('admin.sitePlan.zoomOut')} title={t('admin.sitePlan.zoomOut')}>−</button>
                    <button onClick={() => setMapZoom(1)} style={{ ...btnBase, minWidth: 66 }} title={t('admin.playerDistribution.zoomReset')}>{Math.round(mapZoom * 100)} %</button>
                    <button onClick={() => setMapZoom(z => Math.min(5, z * 1.25))} style={btnBase} aria-label={t('admin.sitePlan.zoomIn')} title={t('admin.sitePlan.zoomIn')}>+</button>
                  </>
                )}
                {selectedPosition && drawPlanButton}
                {searchInput}
              </div>
            </div>

            {/* Map canvas + staging */}
            <div style={{ flex: 1, display: 'flex', overflow: 'hidden' }}>

              {/* Map area — outer div has no overflow so the overlay isn't clipped */}
              <div style={{ flex: 1, position: 'relative' }}>
                {/* Scrollable map content */}
                <div
                  style={{ position: 'absolute', inset: 0, overflow: 'auto' }}
                  onDragOver={(e) => {
                    const person = isPersonDrag(e, dragRegId)
                    if (person || e.dataTransfer.types.includes('application/x-room-id')) e.preventDefault()
                    if (person) setDragPlotKey(plotAt(e)?.key ?? null)
                  }}
                  onDragLeave={(e) => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDragPlotKey(null) }}
                  onDrop={handleMapDrop}
                  onClick={() => { setSelectedRoomId(null); setSelectedPlotKey(null); setAssignNotice(null) }}
                >
                  {!selectedPosition ? (
                    <div style={{ padding: 40, color: 'var(--acf-888888,#888888)', display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 14, textAlign: 'center' }}>
                      <p style={{ margin: 0, maxWidth: 460, lineHeight: 1.5 }}>{t('admin.playerDistribution.planIntro')}</p>
                      {planUploadButton}
                      {planError}
                      {drawPlanButton}
                      <button onClick={() => setShowPositions(true)} style={btnBase}>{t('admin.playerDistribution.createAreas')}</button>
                    </div>
                  ) : selectedPosition.backgroundImageUrl || selectedPlan ? (
                    <div ref={mapImageRef} data-testid="map" style={{ position: 'relative', display: 'inline-block' }}>
                      {selectedPlan ? (
                        <svg viewBox={`0 0 ${selectedPlan.width} ${selectedPlan.height}`} role="img" aria-label={selectedPosition.name}
                          style={{ display: 'block', width: PLAN_WIDTH * mapZoom, height: PLAN_WIDTH * mapZoom * selectedPlan.height / selectedPlan.width, userSelect: 'none' }}>
                          <rect width={selectedPlan.width} height={selectedPlan.height} fill="#f4f1e8" />
                          {selectedPosition.backgroundImageUrl && <PlanImage doc={selectedPlan} href={selectedPosition.backgroundImageUrl} />}
                          <PlanLayer doc={selectedPlan} camps={camps} px={selectedPlan.width / (PLAN_WIDTH * mapZoom)}
                            occupancy={mapOccupancy} interactive={takesPeople} highlightId={highlightShapeId}
                            onShapeClick={(e, s) => { e.stopPropagation(); toggleSelectedPlot(plotKey(selectedPosition.id, s.id)) }} />
                        </svg>
                      ) : (
                      <img
                        src={selectedPosition.backgroundImageUrl}
                        alt={selectedPosition.name}
                        style={{ display: 'block', userSelect: 'none', maxWidth: 1150, height: 'auto' }}
                        draggable={false}
                      />
                      )}
                      {selectedPlan && plots.filter(p => p.position.id === selectedPosition.id && p.people.length > 0).map(p => (
                        <PlotPeople key={p.key} plot={p} doc={selectedPlan} participantMap={participantMap} searchTerm={participantSearch} />
                      ))}
                      {mapRooms.map(r => (
                        // Jeder Block ist eine eigene Stapelebene (transform): der Block unter der Maus muss als Ganzes nach oben,
                        // sonst liegt sein Hover-Fenster unter den Nachbarblöcken.
                        <div key={r.id}
                          onMouseEnter={() => setHoveredMapRoomId(r.id)}
                          onMouseLeave={() => setHoveredMapRoomId(prev => prev === r.id ? null : prev)}
                          style={{ position: 'absolute', left: `${r.x}%`, top: `${r.y}%`, transform: 'translate(-50%, -50%)', zIndex: draggingRoomId === r.id ? 10 : hoveredMapRoomId === r.id ? 20 : selectedRoomId === r.id ? 15 : 1 }}>
                          <div style={{ position: 'relative' }}>
                            <MiniMapRoomBlock
                              room={r}
                              assignments={data.assignments}
                              participantMap={participantMap}
                              searchTerm={participantSearch}
                              selected={selectedRoomId === r.id}
                              onDragStart={() => setDraggingRoomId(r.id)}
                              onDragEnd={() => setDraggingRoomId(null)}
                              onSelect={openRoom}
                              dragRegId={dragRegId}
                              onParticipantDropOnRoom={handleDropOnRoom}
                            />
                            <button
                              onClick={e => { e.stopPropagation(); clearRoomPosMut.mutate(r.id) }}
                              title={t('admin.playerDistribution.removeFromMap')}
                              style={{ position: 'absolute', top: -7, right: -7, width: 16, height: 16, background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-555555,#555555)', borderRadius: '50%', color: 'var(--acf-999999,#999999)', fontSize: 9, cursor: 'pointer', display: 'flex', alignItems: 'center', justifyContent: 'center', lineHeight: 1 }}>
                              ✕
                            </button>
                          </div>
                        </div>
                      ))}
                      {data.markers.filter(m => m.positionId === selectedPosition.id && !plotOf(m)).map(m => {
                        const person = participantMap.get(m.registrationId)
                        return person && (
                          <MapPerson key={m.registrationId} participant={person} marker={m}
                            dragging={dragRegId === m.registrationId} draggable={!layoutEdit} searchTerm={participantSearch}
                            onDragStart={() => setDragRegId(m.registrationId)}
                            onDragEnd={() => { setDragRegId(null); setDragPlotKey(null) }}
                            onRemove={() => doAssign(m.registrationId, null, 0)} />
                        )
                      })}
                    </div>
                  ) : (
                    <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', height: '100%', gap: 12, color: 'var(--acf-444444,#444444)' }}>
                      <p style={{ fontSize: 14 }}>{t('admin.playerDistribution.noBackgroundImage', { name: selectedPosition.name })}</p>
                      {planUploadButton}
                      {planError}
                      {drawPlanButton}
                    </div>
                  )}
                </div>

                {/* Geöffnete Zimmer: rechts über der Karte untereinander, eigener Scrollbereich. Neu geöffnete kommen nach oben,
                    umsortieren per Griff ⠿. */}
                {(openRooms.length > 0 || selectedPlot) && (
                  <div
                    data-testid="open-rooms"
                    onClick={e => e.stopPropagation()}
                    style={{
                      position: 'absolute', top: 12, right: 12, bottom: 12, zIndex: 50,
                      display: 'flex', flexDirection: 'column', alignItems: 'flex-end', pointerEvents: 'none',
                    }}>
                    <div data-testid="open-rooms-scroll" style={{
                      pointerEvents: 'auto', maxHeight: '100%', overflowY: 'auto', overscrollBehavior: 'contain',
                      background: 'rgba(13,13,13,0.96)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 12,
                      boxShadow: '0 8px 32px rgba(0,0,0,0.85)', backdropFilter: 'blur(4px)',
                      padding: '8px 10px 10px', display: 'flex', flexDirection: 'column', gap: 10,
                    }}>
                      {selectedPlot && <PlotBlock plot={selectedPlot} {...plotBlockProps} selected onSelect={() => {}} onClose={() => setSelectedPlotKey(null)} />}
                      {openRooms.length > 0 && (
                      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 16, position: 'sticky', top: -8, zIndex: 3, background: 'rgb(13,13,13)', margin: '-8px -10px 0', padding: '8px 10px 6px' }}>
                        <span style={{ fontSize: 11, color: 'var(--acf-666666,#666666)', textTransform: 'uppercase', letterSpacing: '0.07em' }}>
                          {t('admin.playerDistribution.openRooms', { count: openRooms.length })}
                        </span>
                        {openRooms.length > 1 && (
                          <button onClick={closeAllRooms}
                            style={{ background: 'none', border: 0, color: 'var(--acf-777777,#777777)', fontSize: 11, cursor: 'pointer', padding: 0 }}>
                            {t('admin.playerDistribution.closeAll')}
                          </button>
                        )}
                      </div>
                      )}
                      {openRooms.map(room => {
                        const dropHere = openDrop?.id === room.id && dragOpenRoomId !== room.id
                        return (
                          <div key={room.id}
                            data-open-room={room.id}
                            onDragOver={e => {
                              if (!e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)) return
                              e.preventDefault()
                              const r = e.currentTarget.getBoundingClientRect()
                              setOpenDrop({ id: room.id, after: e.clientY > r.top + r.height / 2 })
                            }}
                            onDragLeave={() => setOpenDrop(prev => prev?.id === room.id ? null : prev)}
                            onDrop={e => {
                              if (!e.dataTransfer.types.includes(OPEN_ROOM_DRAG_TYPE)) return
                              e.preventDefault()
                              const id = e.dataTransfer.getData(OPEN_ROOM_DRAG_TYPE)
                              const r = e.currentTarget.getBoundingClientRect()
                              if (id) moveOpenRoom(id, room.id, e.clientY > r.top + r.height / 2)
                              setOpenDrop(null); setDragOpenRoomId(null)
                            }}
                            style={{
                              opacity: dragOpenRoomId === room.id ? 0.4 : 1,
                              borderTop: `2px solid ${dropHere && !openDrop?.after ? SELECTED_COLOR : 'transparent'}`,
                              borderBottom: `2px solid ${dropHere && openDrop?.after ? SELECTED_COLOR : 'transparent'}`,
                            }}>
                            <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 6 }}>
                              <span
                                draggable
                                data-open-room-handle={room.id}
                                onDragStart={e => {
                                  e.dataTransfer.setData(OPEN_ROOM_DRAG_TYPE, room.id)
                                  e.dataTransfer.effectAllowed = 'move'
                                  setDragOpenRoomId(room.id)
                                }}
                                onDragEnd={() => { setDragOpenRoomId(null); setOpenDrop(null) }}
                                title={t('admin.playerDistribution.reorderRoom')}
                                style={{ cursor: 'grab', color: 'var(--acf-666666,#666666)', fontSize: 15, lineHeight: 1, userSelect: 'none' }}>
                                ⠿
                              </span>
                              <span style={{ flex: 1, fontSize: 11, color: selectedRoomId === room.id ? 'var(--acf-88aaff,#88aaff)' : 'var(--acf-888888,#888888)', textTransform: 'uppercase', letterSpacing: '0.07em', fontWeight: 600 }}>
                                {room.name}
                              </span>
                              <button
                                onClick={() => closeRoom(room.id)}
                                title={t('admin.playerDistribution.closeRoom')}
                                aria-label={t('admin.playerDistribution.closeRoom')}
                                style={{ background: 'none', border: 0, color: 'var(--acf-666666,#666666)', fontSize: 18, lineHeight: 1, cursor: 'pointer', padding: 0 }}>
                                ×
                              </button>
                            </div>
                            <RoomBlock
                              room={room}
                              {...commonRoomBlockProps}
                              layoutEdit={false}
                              mapDraggable={false}
                              overbooked={roomBlockOverbooked(room.id)}
                              selected={selectedRoomId === room.id}
                              onSelect={toggleSelectedRoom}
                            />
                          </div>
                        )
                      })}
                    </div>
                  </div>
                )}
              </div>

              {/* Staging area */}
              {selectedPosition && data.rooms.length > 0 && (
                <div
                  onDragOver={(e) => { if (e.dataTransfer.types.includes('application/x-room-id')) e.preventDefault() }}
                  onDrop={(e) => {
                    e.preventDefault()
                    const roomId = e.dataTransfer.getData('application/x-room-id')
                    if (roomId) { clearRoomPosMut.mutate(roomId); setDraggingRoomId(null) }
                  }}
                  style={{ width: 210, borderLeft: '1px solid var(--ac-1a1a1a,#1a1a1a)', overflowY: 'auto', padding: 12, background: 'var(--ac-0d0d0d,#0d0d0d)', flexShrink: 0 }}>
                  <p style={{ fontSize: 11, color: 'var(--acf-444444,#444444)', margin: '0 0 10px', textTransform: 'uppercase', letterSpacing: '0.07em' }}>
                    {t('admin.playerDistribution.notInArea')}
                  </p>
                  {stagingRooms.length === 0
                    ? <p style={{ fontSize: 12, color: 'var(--at-muted)' }}>{t('admin.playerDistribution.allRoomsPlaced')}</p>
                    : stagingRooms.map(r => (
                        <div key={r.id} style={{ marginBottom: 10 }}>
                          <RoomBlock room={r} {...commonRoomBlockProps} compact mapDraggable layoutEdit={false} overbooked={roomBlockOverbooked(r.id)}
                            selected={selectedRoomId === r.id} onSelect={toggleSelectedRoom} />
                        </div>
                      ))
                  }
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      <input ref={planFileRef} type="file" accept="image/*" style={{ display: 'none' }} data-testid="plan-file"
        onChange={e => {
          const file = e.target.files?.[0]
          // Gewähltes Areal ohne Bild, sonst das erste ohne Bild, sonst ein neues
          const target = selectedPosition && !selectedPosition.backgroundImageUrl ? selectedPosition : data.positions.find(p => !p.backgroundImageUrl)
          if (file) planMut.mutate({ file, positionId: target?.id })
          e.target.value = ''
        }} />

      {/* ── Modals ── */}
      {showGroups && (
        <GroupsModal
          slug={slug!}
          groups={distinctGroups}
          overrides={groupColorOverrides}
          onChange={handleGroupColorChange}
          onClose={() => setShowGroups(false)}
        />
      )}
      {showPositions && (
        <ManagePositionsModal slug={slug!} positions={data.positions} canPushToLocation={!!locationDiff?.locationName && !!(perms?.isAdmin || perms?.canEditLocations)}
          onClose={() => { setShowPositions(false); refreshDiff() }} />
      )}
      {showRooms && (
        <ManageRoomsModal slug={slug!} rooms={data.rooms} positions={data.positions} onClose={() => { setShowRooms(false); refreshDiff() }} />
      )}

      {showSyncDialog && <LocationPullDialog slug={slug!} onClose={() => setShowSyncDialog(false)} />}
    </div>
  </TileCtx.Provider>
  )
}
