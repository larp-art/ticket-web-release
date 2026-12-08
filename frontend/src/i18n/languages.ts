import { useSyncExternalStore } from 'react'

// Die Sprachen der Instanz. Deutsch und Englisch sind mitgeliefert (locales/de.json, en.json); weitere legt ein Admin unter
// Einstellungen → Sprachen & Texte an, ihre Texte kommen vom Server (siehe overrides.ts). Die Liste wird beim Start vom
// Server geholt und im Browser gemerkt, damit der nächste Seitenaufruf sofort in der richtigen Sprache beginnt.
//
// Eine weitere Sprache mitliefern: locales/<code>.json anlegen, in BUNDLED_LANGUAGES und in config.ts (resources)
// eintragen – und im Server unter Localization/Texts/<code>/ (siehe LarpArt.Localization.Languages).

export interface Language {
  code: string
  name: string
  builtIn: boolean
  /** Wo ein Text gesucht wird, der in dieser Sprache fehlt */
  fallbacks: string[]
}

export interface LanguageSetup {
  default: string
  languages: Language[]
}

export const BUNDLED_LANGUAGES: Language[] = [
  { code: 'de', name: 'Deutsch', builtIn: true, fallbacks: [] },
  { code: 'en', name: 'English', builtIn: true, fallbacks: ['de'] },
]

/** Sprache der Oberfläche, bevor der Server geantwortet hat und nichts gemerkt ist */
export const FALLBACK_LANGUAGE = 'de'

export const LANGUAGE_STORAGE_KEY = 'larpart-language'
const SETUP_STORAGE_KEY = 'larpart-languages'

function readStoredSetup(): LanguageSetup {
  try {
    const stored = JSON.parse(localStorage.getItem(SETUP_STORAGE_KEY) ?? 'null') as LanguageSetup | null
    if (stored && Array.isArray(stored.languages) && stored.languages.length > 0 && typeof stored.default === 'string') return stored
  } catch { /* unlesbar: Vorgabe */ }
  return { default: FALLBACK_LANGUAGE, languages: BUNDLED_LANGUAGES }
}

let setup: LanguageSetup = readStoredSetup()
const listeners = new Set<() => void>()

export function getLanguageSetup(): LanguageSetup {
  return setup
}

export function setLanguageSetup(next: LanguageSetup) {
  setup = next
  try { localStorage.setItem(SETUP_STORAGE_KEY, JSON.stringify(next)) } catch { /* privater Modus */ }
  listeners.forEach(l => l())
}

export function isActiveLanguage(code: string | null | undefined): code is string {
  return !!code && setup.languages.some(l => l.code === code)
}

export function findLanguage(code: string): Language | undefined {
  return setup.languages.find(l => l.code === code)
}

/** Sprachen für den Umschalter und die Einstellungen; aktualisiert sich, sobald der Server die Liste liefert. */
export function useLanguages(): LanguageSetup {
  return useSyncExternalStore(
    cb => { listeners.add(cb); return () => { listeners.delete(cb) } },
    () => setup,
  )
}

/** Sprachcode für Intl und toLocale…: Englisch britisch (Tag vor Monat, 24 Stunden), wie der Server. */
export function localeOf(language: string): string {
  return language === 'en' ? 'en-GB' : language
}
