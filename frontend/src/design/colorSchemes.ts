import type { DesignSettings } from './DesignSettingsProvider'

// Farbfelder des Design-Moduls (DesignSettings) und ihre Code-Standardwerte — exakt wie in index.css @theme.
export const DESIGN_COLOR_DEFAULTS = {
  colorBg: '#f5f0eb',
  colorSurface: '#ffffff',
  colorSurface2: '#ede8e0',
  colorBorder: '#ddd5c8',
  colorContent: '#1c1814',
  colorHeading: '#1c1814',
  colorMuted: '#6b6152',
  colorNavBg: '#0d0d0d',
  colorNavText: '#e8e4dc',
  colorNavBorder: '#2a2a2a',
  colorNavAccent: '#88aaff',
  colorPrimary: '#c8282d',
  colorSecondary: '#b8780a',
}

export type DesignColorKey = keyof typeof DESIGN_COLOR_DEFAULTS
export const DESIGN_COLOR_KEYS = Object.keys(DESIGN_COLOR_DEFAULTS) as DesignColorKey[]

export interface ColorScheme {
  id: string
  name: string
  /** null = Code-Standard (alle Farbfelder leer) */
  colors: Record<DesignColorKey, string> | null
}

// Fertige Farbschemata für die öffentliche Seite, angelehnt an verbreitete Paletten. Jedes Schema ist geprüft
// (WCAG AA): Fließtext ≥ 7:1, gedämpfter Text, Links, Sekundärfarbe und weiße Schrift auf Knöpfen ≥ 4,5:1 auf allen
// Flächen, Navigationsschrift ≥ 7:1. Übernehmen füllt die Farbfelder des Design-Moduls; Feinschliff dort.
const scheme = (id: string, name: string, c: [string, string, string, string, string, string, string, string, string, string, string, string, string]): ColorScheme => ({
  id, name,
  colors: {
    colorBg: c[0], colorSurface: c[1], colorSurface2: c[2], colorBorder: c[3], colorContent: c[4], colorHeading: c[5], colorMuted: c[6],
    colorNavBg: c[7], colorNavText: c[8], colorNavBorder: c[9], colorNavAccent: c[10], colorPrimary: c[11], colorSecondary: c[12],
  },
})

//                         Seite      Fläche     Fläche 2   Rahmen     Text       Überschr.  gedämpft   Nav        Nav-Text   Nav-Rahmen Nav-Akzent Primär     Sekundär
export const COLOR_SCHEMES: ColorScheme[] = [
  { id: 'pergament', name: 'Pergament', colors: null },
  scheme('klar', 'Klar',           ['#f6f8fa', '#ffffff', '#eef1f4', '#d0d7de', '#1f2328', '#1f2328', '#59636e', '#1f2328', '#f0f3f6', '#32383f', '#79c0ff', '#0969da', '#8250df']),
  scheme('nordlicht', 'Nordlicht', ['#eceff4', '#ffffff', '#e5e9f0', '#d8dee9', '#2e3440', '#2e3440', '#4c566a', '#2e3440', '#eceff4', '#434c5e', '#88c0d0', '#496b99', '#a3505a']),
  scheme('sand', 'Sand',           ['#fdf6e3', '#fffbf0', '#eee8d5', '#ddd3b5', '#073642', '#073642', '#53676d', '#073642', '#eee8d5', '#0f4a58', '#7fc7c0', '#1a6698', '#a8460f']),
  scheme('salbei', 'Salbei',       ['#f2f4ec', '#fbfcf7', '#e6ebdd', '#cfd8c4', '#232c25', '#2d4a35', '#55634f', '#2d353b', '#e6dfc8', '#3d484d', '#a7c080', '#3b6b47', '#966414']),
  scheme('rose', 'Rosé',           ['#faf4ed', '#fffaf3', '#f2e9e1', '#dfd4cf', '#46405f', '#46405f', '#635e7c', '#232136', '#e0def4', '#393552', '#ea9a97', '#a3506a', '#286983']),
  scheme('burgund', 'Burgund',     ['#f7f3ee', '#fffdf9', '#efe6dc', '#dccfc0', '#2a1d1f', '#5a1a2c', '#6a5a58', '#2b1a20', '#f1e6dc', '#45282f', '#e0b560', '#7b1e3a', '#8c6216']),
  scheme('meer', 'Meer',           ['#eff6f6', '#ffffff', '#e0eeee', '#c6dcdc', '#14282d', '#0d4a52', '#4c6266', '#0b2a33', '#e6f2f2', '#174450', '#5fd0c4', '#0f6e78', '#b4472a']),
  scheme('lavendel', 'Lavendel',   ['#f6f4fa', '#ffffff', '#ece8f4', '#d9d2e8', '#221c33', '#3d2d66', '#5e5875', '#231c35', '#ece8f6', '#3a3052', '#c4a8ff', '#6b4fa3', '#a35a1f']),
]

/** Tatsächlich wirksame Farben (gespeicherter Wert oder Code-Standard; Überschrift fällt auf Fließtext zurück). */
export function effectiveColors(s: DesignSettings | undefined): Record<DesignColorKey, string> {
  const out = {} as Record<DesignColorKey, string>
  for (const k of DESIGN_COLOR_KEYS) out[k] = ((s?.[k] as string | null | undefined) || DESIGN_COLOR_DEFAULTS[k]).toLowerCase()
  if (!s?.colorHeading) out.colorHeading = out.colorContent
  return out
}

export function schemeColors(sc: ColorScheme): Record<DesignColorKey, string> {
  return sc.colors ?? { ...DESIGN_COLOR_DEFAULTS }
}

export function isActiveScheme(sc: ColorScheme, s: DesignSettings | undefined): boolean {
  const eff = effectiveColors(s), c = schemeColors(sc)
  return DESIGN_COLOR_KEYS.every(k => eff[k] === c[k].toLowerCase())
}
