import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import LanguageDetector from 'i18next-browser-languagedetector'
import de from './locales/de.json'
import en from './locales/en.json'

export const SUPPORTED_LANGUAGES = [
  { code: 'de', label: 'Deutsch' },
  { code: 'en', label: 'English' },
] as const

i18n
  .use(LanguageDetector)
  .use(initReactI18next)
  .init({
    resources: { de: { translation: de }, en: { translation: en } },
    fallbackLng: 'de',
    supportedLngs: SUPPORTED_LANGUAGES.map(l => l.code),
    interpolation: { escapeValue: false },
    detection: {
      // Bewusst OHNE 'navigator': die Browser-/OS-Spracheinstellung soll NICHT automatisch
      // Englisch aktivieren — Deutsch ist die echte Standardsprache für alle Labels
      // (fallbackLng oben), Englisch nur nach expliziter Wahl über den Sprachumschalter
      // (schreibt in localStorage, bleibt danach über Sessions hinweg erhalten).
      order: ['localStorage'],
      caches: ['localStorage'],
      lookupLocalStorage: 'larpart-language',
    },
  })

export default i18n
