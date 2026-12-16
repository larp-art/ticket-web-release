import { createContext, useContext, useState } from 'react'
import { type GroupScheme, contrastText, groupColor } from '../../../utils/groupColors'
import type { CampGroup } from '../../../types/campGroups'
import { hasCrest } from '../../../components/CampBadge'
import type { Participant } from './types'

// Darstellung der Kacheln: Wappen der Lagergruppe (Bild oder Symbol, sonst Initialen der Person), nur ihre Farbe, oder wie
// bisher eine Farbe je Gruppe. Merkt sich der Browser.
export const TILE_MODES = ['crest', 'camp', 'group'] as const
export type TileMode = typeof TILE_MODES[number]
const TILE_MODE_KEY = 'larp_dist_tile_mode'

const NEUTRAL: GroupScheme = { bg: '#444444', text: '#ffffff' }

interface TileContext { mode: TileMode; camps: Map<string, CampGroup>; overrides: Record<string, GroupScheme> }
export const TileCtx = createContext<TileContext>({ mode: 'group', camps: new Map(), overrides: {} })

export function useTileContext() {
  return useContext(TileCtx)
}

export function groupScheme(group: string | undefined, overrides: Record<string, GroupScheme>): GroupScheme {
  return group ? overrides[group] ?? { bg: groupColor(group), text: '#fff' } : NEUTRAL
}

/** Farben einer Person und, wenn gewünscht und vorhanden, das Wappen ihrer Lagergruppe */
export function useTile(p: Pick<Participant, 'assignedGroup' | 'campGroupId'>): GroupScheme & { camp?: CampGroup; crest: boolean } {
  const { mode, camps, overrides } = useContext(TileCtx)
  const camp = p.campGroupId ? camps.get(p.campGroupId) : undefined
  if (mode === 'group') return { ...groupScheme(p.assignedGroup, overrides), camp, crest: false }
  if (!camp) return { ...NEUTRAL, crest: false }
  return { bg: camp.color, text: contrastText(camp.color), camp, crest: mode === 'crest' && hasCrest(camp) }
}

/** Gewählte Darstellung der Kacheln, im Browser gemerkt */
export function useTileChoice(): [TileMode, (mode: TileMode) => void] {
  const [tileChoice, setTileChoice] = useState<TileMode>(() => {
    try { return TILE_MODES.find(m => m === localStorage.getItem(TILE_MODE_KEY)) ?? 'crest' } catch { return 'crest' }
  })
  const changeTileMode = (mode: TileMode) => {
    setTileChoice(mode)
    try { localStorage.setItem(TILE_MODE_KEY, mode) } catch { /* */ }
  }
  return [tileChoice, changeTileMode]
}

/** Eigene Farben je Gruppe, im Browser je Veranstaltung gemerkt */
export function useGroupColorOverrides(slug: string | undefined): [Record<string, GroupScheme>, (group: string, scheme: GroupScheme | null) => void] {
  const [overrides, setOverrides] = useState<Record<string, GroupScheme>>(() => {
    try {
      const raw = localStorage.getItem(`larp_dist_group_colors_${slug}`)
      return raw ? JSON.parse(raw) : {}
    } catch { return {} }
  })
  const change = (g: string, scheme: GroupScheme | null) => {
    setOverrides(prev => {
      const next = { ...prev }
      if (scheme === null) delete next[g]
      else next[g] = scheme
      try { localStorage.setItem(`larp_dist_group_colors_${slug}`, JSON.stringify(next)) } catch { /* */ }
      return next
    })
  }
  return [overrides, change]
}
