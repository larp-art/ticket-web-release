import { useMemo, useState } from 'react'
import { useParams, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { GroupsModal } from '../../../components/GroupsModal'
import { LocationPullDialog } from '../../../components/locationSync/LocationPullDialog'
import { useDetailView } from '../../../components/sitePlan/DetailOverlay'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { AssignNoticeBar } from './AssignNoticeBar'
import { PlanFileInput } from './controls'
import { DistributionContext, type DistributionContextValue } from './DistributionContext'
import { DistributionHeader } from './DistributionHeader'
import { GraphicView } from './GraphicView'
import { LocationBanners } from './LocationBanners'
import { ManagePositionsModal } from './ManagePositionsModal'
import { ManageRoomsModal } from './ManageRoomsModal'
import { MapView } from './MapView'
import { primaryBtn } from './styles'
import { TableView, useTableFilters } from './TableView'
import { TileCtx, useGroupColorOverrides, useTileChoice, type TileMode } from './tiles'
import type { DistributionDialog, MobilePane, ViewMode } from './types'
import { useBoardState } from './useBoardState'
import { useDistributionData, useParticipantFilter } from './useDistributionData'
import { useDistributionMutations } from './useDistributionMutations'

/** Spielerverteilung einer Veranstaltung: Teilnehmende auf Zimmer, Plätze und den Lageplan verteilen */
export default function PlayerDistributionPage() {
  const { t } = useTranslation()
  const { slug } = useParams<{ slug: string }>()
  const [searchParams] = useSearchParams()
  const isMobile = useIsMobile()

  // Der Plan-Editor führt mit ?view=map&area=… auf die Karte des Areals zurück
  const [view, setView] = useState<ViewMode>(() => searchParams.get('view') === 'map' ? 'map' : 'graphic')
  const [selectedPosId, setSelectedPosId] = useState<string | null>(() => searchParams.get('area'))
  // Handy, Blockansicht: Teilnehmer und Zimmer abwechselnd statt nebeneinander
  const [mobilePane, setMobilePane] = useState<MobilePane>('rooms')
  const [layoutEdit, setLayoutEdit] = useState(false)
  const [mapZoom, setMapZoom] = useState(1)
  const [searchTerm, setSearchTerm] = useState('')
  const [dialog, setDialog] = useState<DistributionDialog | null>(null)
  const [tileChoice, changeTileMode] = useTileChoice()
  const [groupColorOverrides, changeGroupColor] = useGroupColorOverrides(slug)
  const [detailView, setDetailView] = useDetailView()
  const tableFilters = useTableFilters()

  const source = useDistributionData(slug)
  const { data, isLoading, camps, plotMap, roomMap, detailPlans, locationDiff, perms } = source
  // Ohne Lagergruppen gibt es nur die Farben je Gruppe
  const tileMode: TileMode = camps.size === 0 ? 'group' : tileChoice
  const tileContext = useMemo(() => ({ mode: tileMode, camps, overrides: groupColorOverrides }), [tileMode, camps, groupColorOverrides])
  const filter = useParticipantFilter(data, camps, tileMode, searchParams.get('category') ?? '')
  const board = useBoardState(view)
  const mutations = useDistributionMutations({
    slug, source, setAssignNotice: board.setAssignNotice,
    onPlanUploaded: id => { setSelectedPosId(id); setView('map') },
  })

  // Kartenansicht: gewähltes Areal, sonst das erste
  const selectedPosition = useMemo(() =>
    data?.positions.find(p => p.id === selectedPosId) ?? data?.positions[0],
    [data?.positions, selectedPosId])

  if (isLoading) return <div className="p-[40px] text-fg-subtle">{t('admin.playerDistribution.loading')}</div>
  if (!data) return <div className="p-[40px] text-fg-danger-strong">{t('admin.playerDistribution.notFound')}</div>

  const ctx: DistributionContextValue = {
    ...source, ...board, ...mutations,
    slug: slug!, data, filter, view, setView, layoutEdit, searchTerm, setSearchTerm, selectedPosition, setSelectedPosId,
    selectedRoom: board.selectedRoomId ? roomMap.get(board.selectedRoomId) : undefined,
    selectedPlot: board.selectedPlotKey ? plotMap.get(board.selectedPlotKey) : undefined,
    detailAvailable: !!detailPlans?.available,
    detailView,
    detailRevision: selectedPosition ? detailPlans?.plans[selectedPosition.id] : undefined,
  }
  const closeAndRefresh = () => { setDialog(null); mutations.refreshDiff() }

  return (
  <TileCtx.Provider value={tileContext}>
  <DistributionContext.Provider value={ctx}>
    <div style={isMobile
      ? { display: 'flex', flexDirection: 'column', minHeight: '100%' }
      : { height: 'calc(100vh - 56px)', display: 'flex', flexDirection: 'column', overflow: 'hidden' }}>

      <DistributionHeader tileMode={tileMode} onTileMode={changeTileMode} onDetailView={setDetailView} onOpen={setDialog}
        onToggleLayoutEdit={() => { setLayoutEdit(v => !v); board.setDragRegId(null); board.setDraggingRoomId(null) }} />
      <LocationBanners onOpenSync={() => setDialog('sync')} />

      {view === 'table' && <TableView state={tableFilters} />}
      {view === 'graphic' && <GraphicView mobilePane={mobilePane} setMobilePane={setMobilePane} onCreateRooms={() => setDialog('rooms')} />}
      <AssignNoticeBar />

      {/* Handy: Lageplan ist ein Desktop-Werkzeug */}
      {view === 'map' && isMobile && (
        <div className="py-[32px] px-[20px] text-center text-fg-muted flex flex-col items-center gap-[14px]">
          <span className="text-[32px]" aria-hidden="true">🗺</span>
          <p className="m-0 text-[14px] leading-[1.5] max-w-[320px]">{t('admin.playerDistribution.mapDesktopOnly')}</p>
          <button onClick={() => setView('graphic')} style={{ ...primaryBtn, padding: '9px 18px' }}>
            {t('admin.playerDistribution.toBlocks')}
          </button>
        </div>
      )}
      {view === 'map' && !isMobile && <MapView mapZoom={mapZoom} setMapZoom={setMapZoom} onCreateAreas={() => setDialog('positions')} />}

      <PlanFileInput />

      {dialog === 'groups' && (
        <GroupsModal slug={slug!} groups={source.distinctGroups} overrides={groupColorOverrides} onChange={changeGroupColor}
          onClose={() => setDialog(null)} />
      )}
      {dialog === 'positions' && (
        <ManagePositionsModal slug={slug!} positions={data.positions} canPushToLocation={!!locationDiff?.locationName && !!(perms?.isAdmin || perms?.canEditLocations)}
          onClose={closeAndRefresh} />
      )}
      {dialog === 'rooms' && (
        <ManageRoomsModal slug={slug!} rooms={data.rooms} positions={data.positions} onClose={closeAndRefresh} />
      )}
      {dialog === 'sync' && <LocationPullDialog slug={slug!} onClose={() => setDialog(null)} />}
    </div>
  </DistributionContext.Provider>
  </TileCtx.Provider>
  )
}
