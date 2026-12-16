import { useEffect, useState } from 'react'
import type { AssignNotice, ViewMode } from './types'

/** Markierung (Zimmer oder Platz), Hinweis, Ziehen und die in der Kartenansicht geöffneten Zimmer */
export function useBoardState(view: ViewMode) {
  const [selectedRoomId, setSelectedRoomId] = useState<string | null>(null)
  const [selectedPlotKey, setSelectedPlotKey] = useState<string | null>(null)
  const [dragPlotKey, setDragPlotKey] = useState<string | null>(null)
  const [dragRegId, setDragRegId] = useState<string | null>(null)
  const [draggingRoomId, setDraggingRoomId] = useState<string | null>(null)
  const [assignNotice, setAssignNotice] = useState<AssignNotice | null>(null)
  useEffect(() => {
    if (!assignNotice) return
    const timer = setTimeout(() => setAssignNotice(null), 8000)
    return () => clearTimeout(timer)
  }, [assignNotice])
  // Kartenansicht: rechts geöffnete Zimmer, oben das zuletzt geöffnete; Umsortieren per Ziehen am Griff
  const [openRoomIds, setOpenRoomIds] = useState<string[]>([])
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

  const clearSelection = () => { setSelectedRoomId(null); setSelectedPlotKey(null); setAssignNotice(null) }

  // Ein Klick auf ein Zimmer markiert es (Block- und Kartenansicht gemeinsam), ein zweiter hebt die Markierung auf
  const toggleSelectedRoom = (roomId: string) => {
    setSelectedRoomId(prev => prev === roomId ? null : roomId)
    setSelectedPlotKey(null)
    setAssignNotice(null)
  }
  const toggleSelectedPlot = (key: string) => {
    setSelectedPlotKey(prev => prev === key ? null : key)
    setSelectedRoomId(null)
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

  /** Ende eines Personen-Ziehens ohne Ablegen */
  const endPersonDrag = () => { setDragRegId(null); setDragPlotKey(null) }

  return {
    selectedRoomId, selectedPlotKey, setSelectedPlotKey, clearSelection, toggleSelectedRoom, toggleSelectedPlot,
    openRoomIds, openRoom, closeRoom, closeAllRooms, moveOpenRoom,
    dragRegId, setDragRegId, endPersonDrag, draggingRoomId, setDraggingRoomId, dragPlotKey, setDragPlotKey,
    assignNotice, setAssignNotice,
  }
}

export type BoardState = ReturnType<typeof useBoardState>
