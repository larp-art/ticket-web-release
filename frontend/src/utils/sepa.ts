// SEPA-Zeichensatz für Kontoinhaber und Verwendungszweck, wie im Server (LarpArt.Application.Sepa): a–z A–Z 0–9
// / - ? : ( ) . , ' + und Leerzeichen. Banking-Apps lehnen andere Zeichen ab oder ersetzen sie selbst.

const ALLOWED = /^[A-Za-z0-9/\-?:().,'+ ]$/
const PLACEHOLDER = /(\{\{[a-z]+\}\})/

const REPLACEMENTS: Record<string, string> = {
  'ä': 'ae', 'ö': 'oe', 'ü': 'ue', 'Ä': 'Ae', 'Ö': 'Oe', 'Ü': 'Ue', 'ß': 'ss', 'ẞ': 'SS',
  'æ': 'ae', 'Æ': 'Ae', 'œ': 'oe', 'Œ': 'Oe', 'ø': 'o', 'Ø': 'O', 'đ': 'd', 'Đ': 'D', 'ł': 'l', 'Ł': 'L',
  '&': '+', '_': '-', '–': '-', '—': '-', '‐': '-', '‑': '-', '−': '-',
  '‘': "'", '’': "'", '‚': "'", '´': "'", '`': "'", '"': "'", '„': "'", '“': "'", '”': "'", '«': "'", '»': "'", '‹': "'", '›': "'",
}

function replacement(c: string): string {
  if (REPLACEMENTS[c] !== undefined) return REPLACEMENTS[c]
  // Buchstabe mit Akzent: Grundbuchstabe, wenn er im Zeichensatz liegt
  const basic = c.normalize('NFD').replace(/[\u0300-\u036f]/g, '')
  return basic.length > 0 && Array.from(basic).every(b => ALLOWED.test(b)) ? basic : ' '
}

/** Text nur mit erlaubten Zeichen: ä → ae, ß → ss, é → e, & → +, – → -, Rest wird zum Leerzeichen, Leerzeichen zusammengefasst. */
export function sepaClean(value: string | null | undefined): string {
  return map(value ?? '').replace(/ {2,}/g, ' ').trim()
}

function map(value: string): string {
  return Array.from(value).map(c => (ALLOWED.test(c) ? c : replacement(c))).join('')
}

/** Nicht erlaubte Zeichen, je einmal; Platzhalter wie {{vorname}} auf Wunsch außen vor (die bereinigt der Versand). */
export function sepaInvalidChars(value: string | null | undefined, ignorePlaceholders = false): string[] {
  let text = value ?? ''
  if (ignorePlaceholders) text = text.split(PLACEHOLDER).map((part, i) => (i % 2 === 1 ? ' ' : part)).join('')
  const result: string[] = []
  for (const c of Array.from(text)) {
    if (ALLOWED.test(c) || /\s/.test(c)) continue
    if (!result.includes(c)) result.push(c)
  }
  return result
}

/** Wie sepaClean, Platzhalter bleiben stehen (Knopf „Zeichen ersetzen“ in der Vorlage). */
export function sepaCleanTemplate(value: string): string {
  return value.split(PLACEHOLDER).map((part, i) => (i % 2 === 1 ? part : map(part))).join('').replace(/ {2,}/g, ' ').trim()
}
