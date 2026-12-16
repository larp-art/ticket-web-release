import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import type { CampGroup } from '../../../types/campGroups'
import { apiClient } from '../../../api/client'
import { locationDiffQuery } from '../../../components/locationSync/LocationPullDialog'
import { detailPlansQuery } from '../../../components/sitePlan/DetailOverlay'
import { useMyPermissions } from '../../../hooks/useMyPermissions'
import type { StoredSitePlan } from '../../../utils/sitePlan/types'
import { buildPlots, buildSections } from './derive'
import type { TileMode } from './tiles'
import type { Assignment, DistributionData, Participant, Position, Room } from './types'

/** Alles, was die Seite lädt, und die daraus abgeleiteten Nachschlagetabellen */
export function useDistributionData(slug: string | undefined) {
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

  // Detailpläne aus einem Addon (Zeltplaner): Umschalter auf der Karte und Gruppenplaner je Fläche
  const { data: detailPlans } = useQuery(detailPlansQuery(slug))
  const { data: locationDiff } = useQuery({ ...locationDiffQuery(slug), enabled: !!slug && !!data, staleTime: 30_000 })
  const { data: perms } = useMyPermissions()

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
  const plots = useMemo(() => buildPlots(data?.markers ?? [], data?.positions ?? [], plans), [data?.markers, data?.positions, plans])
  const plotMap = useMemo(() => new Map(plots.map(p => [p.key, p])), [plots])

  const camps = useMemo(() => new Map((data?.campGroups ?? []).map(c => [c.id, c])), [data?.campGroups])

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

  const distinctGroups = useMemo(() =>
    [...new Set(data?.participants.map(p => p.assignedGroup).filter((g): g is string => !!g) ?? [])].sort(),
    [data?.participants])

  return {
    data, isLoading, detailPlans, locationDiff, perms,
    participantMap, assignmentByReg, markerByReg, placedIds, plans, plots, plotMap, camps, roomMap, positionMap,
    overbookedRoomIds, categoryOptions, distinctGroups,
  }
}

export type DistributionSource = ReturnType<typeof useDistributionData>

/** Filter im Seitenkopf (Ticketart, Lagergruppe) und die danach gegliederte Teilnehmerliste */
export function useParticipantFilter(data: DistributionData | undefined, camps: Map<string, CampGroup>, tileMode: TileMode, initialCategory: string) {
  const [filterCategory, setFilterCategory] = useState(initialCategory)
  const [filterCamp, setFilterCamp] = useState('')

  const filteredParticipants = useMemo(() => {
    if (!data) return []
    return data.participants.filter(p =>
      (!filterCategory || p.participantCategoryName === filterCategory)
      // Eine inzwischen gelöschte Lagergruppe filtert nicht mehr
      && (!filterCamp || (filterCamp !== 'none' && !camps.has(filterCamp)) || (p.campGroupId ?? 'none') === filterCamp))
  }, [data, filterCategory, filterCamp, camps])

  const sections = useMemo(() => buildSections(filteredParticipants, camps, tileMode), [filteredParticipants, camps, tileMode])

  return { filterCategory, setFilterCategory, filterCamp, setFilterCamp, visibleCount: filteredParticipants.length, sections }
}

export type ParticipantFilter = ReturnType<typeof useParticipantFilter>
