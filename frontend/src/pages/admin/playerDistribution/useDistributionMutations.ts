import { useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { flatten, labelPoint } from '../../../utils/sitePlan/geometry'
import { uploadProblem } from '../../../utils/uploadCheck'
import { UploadRejected } from './helpers'
import type { DistributionSource } from './useDistributionData'
import type { AssignNotice, DistributionData, MapMarker, Plot } from './types'

type UndoEntry = { registrationId: string; prevRoomId: string | null; prevSlotIndex: number; prevMarker?: MapMarker }

/** Änderungen der Seite: Zuweisen (sofort sichtbar, mit Rückgängig), Lageplan, Pläne, Lagergruppen, Location-Hinweis */
export function useDistributionMutations({ slug, source, setAssignNotice, onPlanUploaded }: {
  slug: string | undefined
  source: DistributionSource
  setAssignNotice: (notice: AssignNotice | null) => void
  /** Grundriss hochgeladen: dieses Areal auf der Karte zeigen */
  onPlanUploaded: (positionId: string) => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { data, assignmentByReg, markerByReg, roomMap, plans } = source

  // Undo stack
  const undoStackRef = useRef<UndoEntry[]>([])
  const [canUndo, setCanUndo] = useState(false)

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

  const plannerMut = useMutation({
    mutationFn: ({ registrationId, groupPlanner }: { registrationId: string; groupPlanner: boolean }) =>
      apiClient.put(`/events/${slug}/distribution/registrations/${registrationId}/group-planner`, { groupPlanner }),
    onMutate: ({ registrationId, groupPlanner }) => qc.setQueryData<DistributionData>(['distribution', slug], old => old && {
      ...old, markers: old.markers.map(m => m.registrationId === registrationId ? { ...m, groupPlanner } : m),
    }),
    onError: (err: unknown) => {
      const res = (err as { response?: { status?: number; data?: { error?: string } } })?.response
      setAssignNotice({ text: res?.status === 409 ? t('admin.playerDistribution.groupPlannerLimit') : res?.data?.error ?? t('admin.playerDistribution.groupPlannerFailed') })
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
    onSuccess: id => onPlanUploaded(id),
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

  const refreshDiff = () => qc.invalidateQueries({ queryKey: ['location-diff', slug] })
  // Hinweis auf Neuerungen ausblenden; wieder einblenden geht nur im Location-Modul (dort steht die Veranstaltung)
  const hideNewsMut = useMutation({
    mutationFn: () => apiClient.post(`/events/${slug}/distribution/location-news/hide`),
    onSuccess: refreshDiff,
  })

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
    qc.setQueryData<DistributionData>(['distribution', slug], old => {
      if (!old) return old
      // Gruppenplaner bleibt nur auf derselben Fläche (wie auf dem Server)
      const prev = old.markers.find(m => m.registrationId === marker.registrationId)
      const groupPlanner = !!prev?.groupPlanner && prev.positionId === marker.positionId && (prev.shapeId ?? null) === (marker.shapeId ?? null)
      return {
        ...old,
        assignments: old.assignments.filter(a => a.registrationId !== marker.registrationId),
        markers: [...old.markers.filter(m => m.registrationId !== marker.registrationId), { ...marker, groupPlanner }],
      }
    })
    markerMut.mutate(marker)
  }

  const undo = () => {
    const entry = undoStackRef.current.pop()
    if (!entry) return
    setCanUndo(undoStackRef.current.length > 0)
    if (entry.prevMarker) doPlaceOnMap(entry.prevMarker, false)
    else doAssign(entry.registrationId, entry.prevRoomId, entry.prevSlotIndex, false)
  }

  /** Ins erste freie Bett des Zimmers; ist keines frei, nur ein Hinweis */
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

  return {
    plannerMut, planMut, drawPlanMut, campMut, hideNewsMut, updateRoomPosMut, clearRoomPosMut, planFileRef,
    refreshDiff, canUndo, undo, doAssign, doPlaceOnMap, assignToFreeBed, placeOnPlot,
  }
}

export type DistributionMutations = ReturnType<typeof useDistributionMutations>
