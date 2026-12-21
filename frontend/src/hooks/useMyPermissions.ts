import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import { useAuth } from '../context/AuthContext'

// Rechte je Ticketkategorie (CategoryPermDto): Status ändern, als bezahlt markieren und Bewerbungen verwalten können pro
// Rolle auf einzelne Kategorien beschränkt sein
export interface CategoryPerm {
  categoryId: string
  canView: boolean
  canConfirm: boolean
  canManageApplications: boolean
  canMarkPaid: boolean
  canCancel: boolean
  canCheckIn?: boolean
}

// Eigene Rechte aus der Rollen-Matrix (GET /permissions, UserPermissionsDto); für Admin ist alles true.
export interface MyPermissions {
  isAdmin: boolean
  canViewAll: boolean
  canManageAllRegistrations: boolean
  canManageAllApplications: boolean
  canManageAllPayments: boolean
  canManageDistribution: boolean
  ticketPermissions: CategoryPerm[]
  canAccessOrga?: boolean
  canManageInfomails?: boolean
  canSeeDashboard?: boolean
  canEditLocations?: boolean
  canEditPages?: boolean
  canEditPaymentRecipients?: boolean
  canCreateEvents?: boolean
  // Rollen für alle Veranstaltungen, Freigaben und Rollen, für die man Veranstaltungen anlegt: siehe useEventAccess
  globalRoles?: string[]
  eventAccess?: { eventId: string; slug: string; rights: number }[]
  eventOwnerRoles?: string[]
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

/**
 * Darf die Person das Dashboard (/admin) nicht sehen? Dann leitet RequireDashboard sie auf ihre Startseite weiter, und Links
 * dürfen nicht "Dashboard" heißen. Solange die Rechte nicht geladen sind: false.
 */
export function useNoDashboard(): boolean {
  const { data } = useMyPermissions()
  return !!data && !data.canSeeDashboard
}
