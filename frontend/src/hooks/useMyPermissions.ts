import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import { useAuth } from '../context/AuthContext'

// Eigene Rechte aus der Rollen-Matrix (GET /permissions); für Admin ist alles true.
export interface MyPermissions {
  isAdmin: boolean
  canViewAll: boolean
  canAccessOrga?: boolean
  canManageInfomails?: boolean
  canSeeDashboard?: boolean
}

export function useMyPermissions() {
  const { token } = useAuth()
  return useQuery({
    queryKey: ['my-permissions'],
    queryFn: () => apiClient.get<MyPermissions>('/permissions').then(r => r.data),
    enabled: !!token,
    staleTime: 60_000,
  })
}
