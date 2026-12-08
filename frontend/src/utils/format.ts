import i18n from 'i18next'
import { FALLBACK_LANGUAGE, localeOf } from '../i18n/languages'

// Datum, Zahlen und Sortierung in der Sprache der Oberfläche. Immer hierüber statt mit festem 'de-DE' oder ganz ohne
// Sprachangabe (dann gälte die Browsersprache und die Seite mischte zwei Sprachen). Beträge: siehe money.ts.

type DateInput = Date | string | number

const toDate = (value: DateInput) => (value instanceof Date ? value : new Date(value))

/** Sprachcode der Oberfläche für Intl und toLocale… (Englisch britisch: Tag vor Monat) */
export function uiLocale(): string {
  return localeOf(i18n.language || FALLBACK_LANGUAGE)
}

/** Datum ohne Uhrzeit, z. B. 24.12.2026 bzw. 24/12/2026 */
export function formatDate(value: DateInput, options?: Intl.DateTimeFormatOptions): string {
  return toDate(value).toLocaleDateString(uiLocale(), options)
}

/** Datum mit Uhrzeit */
export function formatDateTime(value: DateInput, options?: Intl.DateTimeFormatOptions): string {
  return toDate(value).toLocaleString(uiLocale(), options)
}

/** Nur die Uhrzeit */
export function formatTime(value: DateInput, options?: Intl.DateTimeFormatOptions): string {
  return toDate(value).toLocaleTimeString(uiLocale(), options)
}

/** Zahl mit dem Dezimal- und Tausendertrennzeichen der Sprache */
export function formatNumber(value: number, options?: Intl.NumberFormatOptions): string {
  return value.toLocaleString(uiLocale(), options)
}

/** Vergleich zum Sortieren von Texten nach den Regeln der Sprache */
export function compareText(a: string, b: string, options?: Intl.CollatorOptions): number {
  return a.localeCompare(b, uiLocale(), options)
}

/** Reiner Kalendertag "2026-06-12…" (Geburtsdatum, Berichtstag) ohne Verschiebung durch die Zeitzone: 12.06.2026 bzw. 12/06/2026 */
export function formatIsoDay(iso: string | null | undefined): string {
  if (!iso) return ''
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
  if (!y || !m || !d) return ''
  return new Date(y, m - 1, d).toLocaleDateString(uiLocale(), { day: '2-digit', month: '2-digit', year: 'numeric' })
}

/** Dateigröße mit Einheit (B, KB, MB) */
export function formatFileSize(bytes: number): string {
  if (bytes < 1024) return i18n.t('common.units.bytes', { value: formatNumber(bytes) })
  if (bytes < 1024 * 1024) return i18n.t('common.units.kb', { value: formatNumber(bytes / 1024, { maximumFractionDigits: 0 }) })
  return i18n.t('common.units.mb', { value: formatNumber(bytes / 1024 / 1024, { minimumFractionDigits: 1, maximumFractionDigits: 1 }) })
}
