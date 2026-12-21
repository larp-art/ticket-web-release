import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'

export interface FeatureFlag {
  key: string
  name: string
  description: string
  enabled: boolean
}

// "Addons" im Admin-UI — siehe Kommentar in FeatureFlagService (Backend), warum das im
// Code FeatureFlag statt Addon heißt.
export function useFeatureFlags() {
  return useQuery({
    queryKey: ['feature-flags'],
    queryFn: () => apiClient.get<FeatureFlag[]>('/settings/feature-flags').then(r => r.data),
    staleTime: 60_000,
  })
}

// Bis die Liste geladen ist, gilt whileLoading als Zustand — verhindert, dass UI-Elemente
// kurz aufblitzen und wieder verschwinden. Muss zum jeweiligen Backend-Default passen
// (die meisten Addons sind default an, einzelne aber bewusst default aus).
export function useFeatureFlag(key: string, whileLoading = true): boolean {
  const { data } = useFeatureFlags()
  return data?.find(f => f.key === key)?.enabled ?? whileLoading
}
