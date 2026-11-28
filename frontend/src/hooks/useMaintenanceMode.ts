import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'

export type MaintenanceMode = 'off' | 'medium' | 'on'

export function useMaintenanceMode() {
  const { data } = useQuery({
    queryKey: ['maintenance-mode'],
    queryFn: () => apiClient.get<{ mode: MaintenanceMode }>('/settings/maintenance').then(r => r.data),
    staleTime: 30_000,
  })
  return data?.mode ?? 'off'
}
