import i18n from 'i18next'
import { localeOf } from '../i18n/languages'

// Beträge zum Anzeigen: deutsch 1.234,50, englisch 1,234.50. Nicht für Eingabefelder, Links (z. B. PayPal) oder Daten an den Server.

/** Betrag mit zwei Nachkommastellen, ohne Währung (für Texte, in denen das € schon steht) */
export function amount(value: number, lang = i18n.language || 'de'): string {
  // toFixed rundet wie bisher, "+ 0" macht aus -0 eine 0
  return (Number(value.toFixed(2)) + 0).toLocaleString(localeOf(lang), { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

/** Betrag mit € (geschütztes Leerzeichen, damit beides zusammenbleibt) */
export const euro = (value: number, lang?: string) => `${amount(value, lang)}\u00a0€`
