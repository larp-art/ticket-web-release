import type { TFunction } from 'i18next'

export interface GroupScheme { bg: string; text: string }

const GROUP_PALETTE = [
  '#4466ff', '#e05a2b', '#2ba84a', '#9b30d9', '#d9a030',
  '#30a8d9', '#d93074', '#5aad30', '#d96030', '#308ad9',
]

// id: Schlüssel des Farbnamens (admin.groupsModal.colors.<id>), label: deutscher Name als Rückfallebene
export const GROUP_COLOR_PRESETS: Array<GroupScheme & { id: string; label: string }> = [
  { bg: '#4466ff', text: '#ffffff', id: 'blue', label: 'Blau' },
  { bg: '#e05a2b', text: '#ffffff', id: 'orange', label: 'Orange' },
  { bg: '#2ba84a', text: '#ffffff', id: 'green', label: 'Grün' },
  { bg: '#9b30d9', text: '#ffffff', id: 'violet', label: 'Violett' },
  { bg: '#d9a030', text: '#0d0800', id: 'gold', label: 'Gold' },
  { bg: '#30a8d9', text: '#ffffff', id: 'cyan', label: 'Cyan' },
  { bg: '#d93074', text: '#ffffff', id: 'pink', label: 'Pink' },
  { bg: '#c0392b', text: '#ffffff', id: 'red', label: 'Rot' },
  { bg: '#1e8449', text: '#ffffff', id: 'forest', label: 'Waldgrün' },
  { bg: '#2c3e50', text: '#a8c5da', id: 'night', label: 'Nacht' },
  { bg: '#884400', text: '#ffddaa', id: 'brown', label: 'Braun' },
  { bg: '#1a5276', text: '#aed6f1', id: 'ocean', label: 'Ozean' },
  { bg: '#7d3c98', text: '#f0c7ff', id: 'purple', label: 'Lila' },
  { bg: '#a93226', text: '#fadbd8', id: 'burgundy', label: 'Burgund' },
  { bg: '#148f77', text: '#ffffff', id: 'emerald', label: 'Smaragd' },
  { bg: '#212121', text: '#e0e0e0', id: 'charcoal', label: 'Anthrazit' },
]

/** Name einer Vorgabefarbe in der Sprache der Oberfläche */
export function presetLabel(preset: { id: string; label: string }, t: TFunction): string {
  return t(`admin.groupsModal.colors.${preset.id}`, { defaultValue: preset.label })
}

export function groupColor(group: string | undefined): string {
  if (!group) return '#444'
  let h = 0
  for (let i = 0; i < group.length; i++) h = (Math.imul(31, h) + group.charCodeAt(i)) | 0
  return GROUP_PALETTE[Math.abs(h) % GROUP_PALETTE.length]
}

export function groupInitials(group: string | undefined): string {
  if (!group) return '?'
  const words = group.trim().split(/\s+/)
  return words.length === 1
    ? words[0].slice(0, 2).toUpperCase()
    : words.map(w => w[0]).join('').toUpperCase().slice(0, 2)
}

/** Initialen einer Person: erster Buchstabe von Vor- und Nachname, ohne Namen "?" */
export function personInitials(firstName: string | null | undefined, lastName: string | null | undefined): string {
  return [firstName, lastName].map(n => [...(n ?? '').trim()][0] ?? '').join('').toUpperCase() || '?'
}

/** Vergleichsform eines Gruppennamens, wie PlayerGroup.Key auf dem Server (Leerzeichen, Groß-/Kleinschreibung) */
export function groupKey(name: string | null | undefined): string {
  return (name ?? '').trim().replace(/\s+/g, ' ').normalize('NFC').toLowerCase()
}

/** Schriftfarbe (hell oder dunkel) mit dem besseren Kontrast auf einer Farbe #rrggbb */
export function contrastText(hex: string): string {
  const [r, g, b] = [1, 3, 5]
    .map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
    .map(c => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4))
  const l = 0.2126 * r + 0.7152 * g + 0.0722 * b
  return (l + 0.05) / 0.05 > 1.05 / (l + 0.05) ? '#111111' : '#ffffff'
}
