import { createContext, useContext } from 'react'
import type { BoardState } from './useBoardState'
import type { DistributionSource, ParticipantFilter } from './useDistributionData'
import type { DistributionMutations } from './useDistributionMutations'
import type { DistributionData, Plot, Position, Room, ViewMode } from './types'

// Gemeinsamer Stand der Ansichten (Kopf, Blöcke, Karte, Tabelle), damit sie keine langen Prop-Listen brauchen. Die
// kleinen Bausteine (Zimmer, Platz, Kachel) bekommen weiter Props, sie stehen in mehreren Ansichten unterschiedlich.
export type DistributionContextValue = Omit<DistributionSource, 'data' | 'isLoading'> & BoardState & DistributionMutations & {
  slug: string
  /** Geladen: Die Ansichten erscheinen erst danach */
  data: DistributionData
  /** Filter im Kopf und die danach gegliederte Teilnehmerliste */
  filter: ParticipantFilter
  view: ViewMode
  setView: (view: ViewMode) => void
  layoutEdit: boolean
  searchTerm: string
  setSearchTerm: (term: string) => void
  /** Areal der Kartenansicht: das gewählte, sonst das erste */
  selectedPosition: Position | undefined
  setSelectedPosId: (id: string) => void
  selectedRoom: Room | undefined
  selectedPlot: Plot | undefined
  /** Addon für Detailpläne vorhanden */
  detailAvailable: boolean
  detailView: boolean
  /** Stand des Detailplans im gewählten Areal, undefined = keiner */
  detailRevision: number | undefined
}

export const DistributionContext = createContext<DistributionContextValue | null>(null)

export function useDistribution(): DistributionContextValue {
  const ctx = useContext(DistributionContext)
  if (!ctx) throw new Error('useDistribution braucht <DistributionContext.Provider> (PlayerDistributionPage)')
  return ctx
}
