import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import { MAPS_OFF, type MapSettings } from '../utils/maps'

/** Kartendienste der Instanz; bis die Antwort da ist, gilt „alles aus“ (es wird nichts von fremden Servern geladen). */
export function useMapSettings(): MapSettings {
  const { data } = useQuery({
    queryKey: ['map-settings'],
    queryFn: () => apiClient.get<MapSettings>('/settings/maps').then(r => r.data),
    staleTime: 5 * 60_000,
  })
  return data ?? MAPS_OFF
}
