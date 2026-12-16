import { apiClient } from './client'

/** Stand der Online-Zahlung (Stripe). Die Geheimnisse selbst kommen nie vom Server, nur ob sie gesetzt sind. */
export interface StripeSettings {
  enabled: boolean
  /** Die Lizenz dieser Instanz schaltet Stripe frei (ohne Lizenzschlüssel immer). Sonst sind neue Zahlungen aus. */
  licensed: boolean
  hasSecretKey: boolean
  /** Anfang und Ende des Schlüssels zum Wiedererkennen, z. B. "sk_test_…abcd" */
  keyHint?: string | null
  liveMode: boolean
  hasWebhookSecret: boolean
  /** Wert stammt aus der Server-Konfiguration, nicht aus diesen Einstellungen */
  secretKeyFromConfig: boolean
  webhookSecretFromConfig: boolean
  webhookUrl: string
  webhookEvents: string[]
}

export interface StripeSettingsUpdate {
  enabled: boolean
  /** leer = unverändert */
  secretKey?: string
  webhookSecret?: string
  clearSecretKey?: boolean
  clearWebhookSecret?: boolean
}

export interface StripeTestResult {
  ok: boolean
  accountName?: string | null
  liveMode?: boolean | null
  chargesEnabled?: boolean | null
  error?: string | null
}

export const stripeSettingsApi = {
  get: () => apiClient.get<StripeSettings>('/settings/stripe').then(r => r.data),
  save: (update: StripeSettingsUpdate) => apiClient.put<StripeSettings>('/settings/stripe', update).then(r => r.data),
  /** Ohne Schlüssel wird der gespeicherte getestet, sonst der eingegebene (ohne ihn zu speichern). */
  test: (secretKey?: string) => apiClient.post<StripeTestResult>('/settings/stripe/test', { secretKey: secretKey || null }).then(r => r.data),
  /** Für den Event-Editor: Ist die Online-Zahlung eingerichtet und eingeschaltet? */
  available: () => apiClient.get<{ available: boolean }>('/settings/stripe/available').then(r => r.data),
}
