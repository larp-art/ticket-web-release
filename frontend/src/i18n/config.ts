import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import de from './locales/de.json'
import en from './locales/en.json'
import {
  BUNDLED_LANGUAGES, FALLBACK_LANGUAGE, LANGUAGE_STORAGE_KEY,
  findLanguage, getLanguageSetup, isActiveLanguage, setLanguageSetup, type LanguageSetup,
} from './languages'
import { applyOverrides, rememberBundled, type FlatTexts } from './overrides'

// Sprache der Oberfläche:
//  1. was die Person über den Sprachumschalter gewählt hat (localStorage),
//  2. sonst die Standardsprache der Instanz (Einstellungen → Sprachen & Texte).
// Bewusst NICHT die Browser-/Systemsprache: Die Instanz legt fest, in welcher Sprache sie Besucher begrüßt.
//
// Texte: mitgeliefert (locales/*.json), darüber die angepassten Texte der Instanz vom Server (overrides.ts).
// Dem Server wird die Sprache mit jeder Anfrage mitgeteilt (Kopfzeile X-Language, siehe api/client.ts), damit Meldungen
// und E-Mails dieselbe Sprache sprechen.

/** @deprecated Sprachen kommen vom Server: useLanguages() aus ./languages */
export const SUPPORTED_LANGUAGES = BUNDLED_LANGUAGES

const bundled: Record<string, unknown> = { de, en }
for (const [code, texts] of Object.entries(bundled)) rememberBundled(code, texts)

function storedLanguage(): string | null {
  try { return localStorage.getItem(LANGUAGE_STORAGE_KEY) } catch { return null }
}

function initialLanguage(): string {
  const stored = storedLanguage()
  if (isActiveLanguage(stored)) return stored
  const setup = getLanguageSetup()
  return isActiveLanguage(setup.default) ? setup.default : FALLBACK_LANGUAGE
}

function fallbacksOf(code: string): string[] {
  const own = findLanguage(code)?.fallbacks ?? []
  return [...new Set([...own, FALLBACK_LANGUAGE])].filter(c => c !== code)
}

i18n
  .use(initReactI18next)
  .init({
    resources: { de: { translation: de }, en: { translation: en } },
    lng: initialLanguage(),
    // Fehlt ein Text in der Sprache: ihre Rückfallsprachen, zuletzt Deutsch (dort steht jeder Text)
    fallbackLng: code => fallbacksOf(code ?? FALLBACK_LANGUAGE),
    interpolation: { escapeValue: false },
    // Neu geladene Texte (Anpassungen, eigene Sprachen) sofort zeigen
    react: { bindI18nStore: 'added removed' },
  })

document.documentElement.lang = i18n.language
i18n.on('languageChanged', lng => { document.documentElement.lang = lng })

/** Sprache wählen und merken (Sprachumschalter). */
export function chooseLanguage(code: string) {
  try { localStorage.setItem(LANGUAGE_STORAGE_KEY, code) } catch { /* privater Modus */ }
  void i18n.changeLanguage(code)
  // Angemeldet: die Wahl am Konto merken, damit auch Nachrichten ans Konto in dieser Sprache kommen
  let token: string | null = null
  try { token = localStorage.getItem('auth_token') } catch { /* privater Modus */ }
  if (token) {
    void fetch('/api/auth/language', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}`, 'X-Language': code },
      body: JSON.stringify({ language: code }),
    }).catch(() => { /* nur ein Merker: beim nächsten Anmelden wird die Sprache ohnehin übernommen */ })
  }
}

const loaded = new Map<string, Promise<void>>()

/** Holt die angepassten Texte einer Sprache und legt sie über die mitgelieferten. force: nach dem Speichern neu holen. */
export function loadOverrides(language: string, force = false): Promise<void> {
  if (!force && loaded.has(language)) return loaded.get(language)!
  const run = fetch(`/api/texts/ui/${encodeURIComponent(language)}`, { headers: { 'X-Language': language } })
    .then(r => (r.ok ? r.json() : {}))
    .then((texts: FlatTexts) => {
      // Ohne Anpassungen und mit mitgelieferten Texten gibt es nichts zu tun
      if (Object.keys(texts).length > 0 || force || !(language in bundled)) applyOverrides(i18n, language, texts)
    })
    .catch(() => { loaded.delete(language) })
  loaded.set(language, run)
  return run
}

function loadWithFallbacks(language: string) {
  for (const code of [language, ...fallbacksOf(language)]) void loadOverrides(code)
}

/** Sprachen der Instanz vom Server holen; ohne eigene Wahl gilt danach die Standardsprache der Instanz. */
export async function loadLanguageSetup(): Promise<LanguageSetup> {
  try {
    const response = await fetch('/api/texts/languages')
    if (response.ok) setLanguageSetup(await response.json() as LanguageSetup)
  } catch { /* Server nicht erreichbar: gemerkte Liste gilt weiter */ }
  const setup = getLanguageSetup()
  const stored = storedLanguage()
  const wanted = isActiveLanguage(stored) ? stored : isActiveLanguage(setup.default) ? setup.default : FALLBACK_LANGUAGE
  if (wanted !== i18n.language) await i18n.changeLanguage(wanted)
  return setup
}

i18n.on('languageChanged', loadWithFallbacks)
loadWithFallbacks(i18n.language)
void loadLanguageSetup()

export default i18n
