import { useSyncExternalStore } from 'react'
import i18n from 'i18next'
import { FALLBACK_LANGUAGE } from './languages'

// Übersetzungen selbst gepflegter Inhalte (Ticketarten, Feldnamen, Auswahlmöglichkeiten, Beschreibungen …), gesucht über
// den Ausgangstext. Die Oberfläche fragt nur nach Texten, die sie gerade zeigt (POST /api/texts/content/{sprache}); bis
// die Antwort da ist, steht der Ausgangstext. In der Standardsprache der Inhalte (Deutsch) wird nie gefragt.
//
//   const tc = useContentText()
//   <span>{tc(ticketType.name)}</span>

const known = new Map<string, Map<string, string | null>>()   // Sprache → Ausgangstext → Übersetzung (null = keine)
const waiting = new Map<string, Set<string>>()
const listeners = new Set<() => void>()
let version = 0
let timer: ReturnType<typeof setTimeout> | undefined

const BATCH = 200

function cacheOf(language: string) {
  let cache = known.get(language)
  if (!cache) known.set(language, cache = new Map())
  return cache
}

async function flush() {
  timer = undefined
  const jobs = [...waiting.entries()]
  waiting.clear()
  for (const [language, set] of jobs) {
    const sources = [...set]
    for (let i = 0; i < sources.length; i += BATCH) {
      const part = sources.slice(i, i + BATCH)
      const cache = cacheOf(language)
      try {
        const response = await fetch(`/api/texts/content/${encodeURIComponent(language)}`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', 'X-Language': language },
          body: JSON.stringify({ sources: part }),
        })
        const found = response.ok ? await response.json() as Record<string, string> : {}
        for (const source of part) cache.set(source, found[source] ?? null)
      } catch {
        // Nicht erreichbar: beim nächsten Anzeigen noch einmal versuchen
        for (const source of part) cache.delete(source)
        continue
      }
    }
  }
  version++
  listeners.forEach(l => l())
}

/** Übersetzung eines Inhalts in der Sprache; solange keine bekannt ist, der Ausgangstext. Fordert Unbekanntes nach. */
export function translateContent(source: string, language: string = i18n.language): string {
  if (!source || !source.trim() || language === FALLBACK_LANGUAGE) return source
  const hit = cacheOf(language).get(source)
  if (hit !== undefined) return hit ?? source
  let set = waiting.get(language)
  if (!set) waiting.set(language, set = new Set())
  set.add(source)
  timer ??= setTimeout(() => { void flush() }, 25)
  return source
}

/** Nach dem Speichern von Übersetzungen: alles neu holen. */
export function forgetContentTranslations() {
  known.clear()
  version++
  listeners.forEach(l => l())
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => { listeners.delete(listener) }
}

/**
 * Liefert tc(text): den selbst gepflegten Inhalt in der Sprache der Oberfläche. Die Komponente zeichnet neu, sobald
 * Übersetzungen eintreffen oder die Sprache wechselt. null/undefined bleiben, wie sie sind.
 */
export function useContentText() {
  useSyncExternalStore(subscribe, () => version)
  const language = useSyncExternalStore(
    cb => { i18n.on('languageChanged', cb); return () => i18n.off('languageChanged', cb) },
    () => i18n.language,
  )
  function tc(source: string): string
  function tc(source: string | null | undefined): string | null | undefined
  function tc(source: string | null | undefined) {
    return source ? translateContent(source, language) : source
  }
  return tc
}
