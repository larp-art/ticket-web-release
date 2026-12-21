import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'

export type LicenseState = 'licensed' | 'checkFailing' | 'notLicensed'

export interface LicenseDetails {
  state: LicenseState
  keyConfigured: boolean
  // settings = im Admin-Bereich eingetragen (Vorrang), secret = secrets/Licensing__Key, none = kein Schlüssel
  keySource: 'settings' | 'secret' | 'none'
  keyHint: string | null
  secretKeyPresent: boolean
  // Schlüssel seit dem Start geändert: Addons und regelmäßige Prüfung folgen erst nach einem Neustart
  restartRecommended: boolean
  reason: string | null
  validUntil: string | null
  lastSuccessfulCheck: string | null
  lastFailedCheck: string | null
  domain: string | null
  servers: string[]
  addons: string[]
}

// Öffentlich, ohne Anmeldung (Hinweisstreifen auf jeder Seite): nur der Zustand, siehe LicensingController
export function useLicenseStatus() {
  const { data } = useQuery({
    queryKey: ['license-status'],
    queryFn: () => apiClient.get<{ state: LicenseState }>('/licensing/status').then(r => r.data),
    staleTime: 5 * 60_000,
  })
  return data?.state
}

// Nur Admins (Dashboard-Kachel, Einstellungen → Lizenz)
export function useLicenseDetails(enabled = true) {
  return useQuery({
    queryKey: ['license-details'],
    queryFn: () => apiClient.get<LicenseDetails>('/licensing/details').then(r => r.data),
    enabled,
    staleTime: 60_000,
  })
}
