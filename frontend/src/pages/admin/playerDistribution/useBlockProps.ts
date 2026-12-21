import { useTranslation } from 'react-i18next'
import { useDistribution } from './DistributionContext'
import type { ParticipantListProps } from './ParticipantListPanel'
import type { PlotBlockProps } from './PlotBlock'
import type { RoomBlockProps } from './RoomBlock'
import type { Plot } from './types'

/** Gemeinsame Props für Zimmer, Plätze und Teilnehmerliste; Block- und Kartenansicht nutzen dieselben */
export function useBlockProps() {
  const { t } = useTranslation()
  const {
    data, participantMap, placedIds, dragRegId, setDragRegId, endPersonDrag, draggingRoomId, setDraggingRoomId, layoutEdit,
    searchTerm, selectedRoom, selectedPlot, selectedRoomId, detailAvailable, plannerMut, filter,
    doAssign, assignToFreeBed, placeOnPlot, toggleSelectedPlot,
  } = useDistribution()

  // Ablegen einer gezogenen Person: Das Ziehen endet, dann kommt sie an ihr Ziel
  const dropDragged = (act: (regId: string) => void) => {
    if (!dragRegId) return
    const regId = dragRegId
    setDragRegId(null)
    act(regId)
  }
  const unassign = (regId: string) => doAssign(regId, null, 0)

  // Klick auf eine Person in der Liste links: auf den markierten Platz bzw. ins erste freie Bett des markierten Zimmers
  const handleClickAssign = (regId: string) => selectedPlot ? placeOnPlot(regId, selectedPlot) : assignToFreeBed(regId, selectedRoomId)

  const roomBlockProps = {
    assignments: data.assignments,
    participantMap,
    dragRegId,
    draggingRoomId,
    layoutEdit,
    onParticipantDrop: (roomId: string, slotIndex: number) => dropDragged(regId => doAssign(regId, roomId, slotIndex)),
    // Person auf ein Zimmer gezogen, ohne ein Bett zu treffen (Block oder Zimmer auf dem Lageplan)
    onParticipantDropOnRoom: (roomId: string) => dropDragged(regId => assignToFreeBed(regId, roomId)),
    onParticipantDragStart: (id: string) => setDragRegId(id),
    onParticipantDragEnd: endPersonDrag,
    onRoomDragStart: (id: string) => setDraggingRoomId(id),
    onRoomDragEnd: () => setDraggingRoomId(null),
    onParticipantDoubleClick: unassign,
    onParticipantRemove: unassign,
    searchTerm,
  } satisfies Omit<RoomBlockProps, 'room'>

  const participantListProps = {
    sections: filter.sections,
    placedIds,
    dragRegId,
    layoutEdit: false,
    onDragStart: (id: string) => setDragRegId(id),
    onDragEnd: endPersonDrag,
    onUnassignDrop: () => dropDragged(unassign),
    totalCount: filter.visibleCount,
    searchTerm,
    targetRoom: selectedPlot ? { name: selectedPlot.shape.name || selectedPlot.position.name } : selectedRoom,
    targetHint: selectedPlot ? t('admin.playerDistribution.clickToPlot', { plot: selectedPlot.shape.name || selectedPlot.position.name }) : undefined,
    onParticipantClick: handleClickAssign,
  } satisfies ParticipantListProps

  const plotBlockProps = {
    participantMap,
    planners: detailAvailable ? new Set(data.markers.filter(m => m.groupPlanner && m.shapeId).map(m => m.registrationId)) : undefined,
    onTogglePlanner: (id: string, on: boolean) => plannerMut.mutate({ registrationId: id, groupPlanner: on }),
    dragRegId,
    searchTerm,
    onSelect: toggleSelectedPlot,
    onDrop: (plot: Plot) => dropDragged(regId => placeOnPlot(regId, plot)),
    onPersonDragStart: (id: string) => setDragRegId(id),
    onPersonDragEnd: endPersonDrag,
    onRemove: unassign,
  } satisfies Omit<PlotBlockProps, 'plot' | 'selected'>

  return { roomBlockProps, participantListProps, plotBlockProps }
}
