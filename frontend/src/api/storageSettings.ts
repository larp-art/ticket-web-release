import { apiClient } from './client'

export type StorageProvider = 'cloudflare' | 's3'

/** Bildspeicher der Galerien (Einstellungen → R2-Buckets). Die Schlüssel kommen nie vom Server, nur ob sie gesetzt sind und
 *  Anfang und Ende zum Wiedererkennen. Gespeicherte Werte sind null, wenn der Wert aus der Server-Konfiguration gilt. */
export interface StorageSettings {
  provider: StorageProvider | null
  accountId: string | null
  endpoint: string | null
  region: string | null
  publicBaseUrl: string | null
  forcePathStyle: boolean | null
  hasAccessKey: boolean
  accessKeyHint: string | null
  hasSecretKey: boolean
  /** Was ohne diese Einstellungen gälte (.env, Secret-Dateien) */
  server: {
    provider: StorageProvider
    accountId: string | null
    endpoint: string | null
    region: string | null
    publicBaseUrl: string | null
    hasAccessKey: boolean
    accessKeyHint: string | null
    hasSecretKey: boolean
  }
  /** Was gerade gilt */
  effective: {
    configured: boolean
    error: string | null
    provider: StorageProvider | null
    endpoint: string | null
    publicBaseUrl: string | null
    hasKeys: boolean
  }
  /** Buckets, die Galerien benutzen */
  buckets: { name: string; galleries: number; privateGalleries: number }[]
}

export interface StorageSettingsUpdate {
  provider?: StorageProvider | null
  accountId?: string | null
  endpoint?: string | null
  region?: string | null
  publicBaseUrl?: string | null
  forcePathStyle?: boolean | null
  /** leer = unverändert */
  accessKey?: string
  secretKey?: string
  clearAccessKey?: boolean
  clearSecretKey?: boolean
}

export interface StorageTestResult {
  ok: boolean
  error?: string | null
  buckets?: { name: string; ok: boolean; error?: string | null }[] | null
  /** ok null = keine öffentliche Galerie mit Bildern zum Prüfen */
  publicCheck?: { ok: boolean | null; url: string | null; error?: string | null } | null
}

export const storageSettingsApi = {
  get: () => apiClient.get<StorageSettings>('/settings/storage').then(r => r.data),
  save: (update: StorageSettingsUpdate) => apiClient.put<StorageSettings>('/settings/storage', update).then(r => r.data),
  /** Ohne Einstellungen wird der gespeicherte Stand getestet, sonst der eingegebene (ohne ihn zu speichern). */
  test: (settings?: StorageSettingsUpdate, bucket?: string) =>
    apiClient.post<StorageTestResult>('/settings/storage/test', { settings: settings ?? null, bucket: bucket || null }).then(r => r.data),
}
