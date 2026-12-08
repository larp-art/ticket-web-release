/** Fehlertext aus der Antwort des Servers ({ error: "…" }). Alles andere, z. B. die HTML-Fehlerseite eines Proxys, gibt undefined. */
export function bodyErrorText(body: unknown): string | undefined {
  const error = body && typeof body === 'object' ? (body as { error?: unknown }).error : undefined
  return typeof error === 'string' && error.trim() && !/<[a-z!/][^>]*>/i.test(error) ? error : undefined
}

/** Wie bodyErrorText, für Fehler von apiClient. */
export function errorText(err: unknown): string | undefined {
  return bodyErrorText((err as { response?: { data?: unknown } } | null | undefined)?.response?.data)
}
