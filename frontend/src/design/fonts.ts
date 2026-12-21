// Freie Schriften (SIL Open Font License) fürs Design-Modul (Settings -> Design). Sie liegen als
// @fontsource-Pakete im eigenen Build (fontFiles.ts, erzeugt von scripts/fonts-generate.mjs), der
// Browser lädt nichts von Google. Im Admin lässt sich die Liste je Kategorie aus dieser Auswahl
// ergänzen oder kürzen und um eigene Schriftdateien erweitern (siehe DesignSettings.headingFonts/
// bodyFonts in DesignSettingsProvider.tsx); diese Konstanten sind der eingebaute Startzustand.
// Neue Schrift: hier eintragen, `npm install @fontsource/<name>`, scripts/fonts-generate.mjs ausführen.
// Ohne Importe, damit scripts/fonts-generate.mjs die Datei direkt laden kann.
export interface FontOption {
  family: string
  weights: number[]
  category: 'heading' | 'body'
  // Gesetzt = eigene hochgeladene Datei (uploads/fonts/, siehe DesignController.UploadFont)
  // statt einer mitgelieferten Schrift; weights ist dann bedeutungslos (die Datei liefert genau
  // einen Schnitt). uploadedFileUrl wird aus uploadedFileName abgeleitet, siehe unten.
  uploadedFileName?: string | null
  uploadedFileUrl?: string | null
}

export const HEADING_FONTS: FontOption[] = [
  { family: 'Cinzel', weights: [400, 600, 700], category: 'heading' },
  { family: 'Playfair Display', weights: [400, 600, 700], category: 'heading' },
  { family: 'Cormorant Garamond', weights: [400, 600, 700], category: 'heading' },
  { family: 'EB Garamond', weights: [400, 600, 700], category: 'heading' },
  { family: 'Marcellus', weights: [400], category: 'heading' },
  { family: 'Spectral', weights: [400, 600, 700], category: 'heading' },
  { family: 'Merriweather', weights: [400, 700], category: 'heading' },
  { family: 'Crimson Text', weights: [400, 600, 700], category: 'heading' },
  { family: 'Bitter', weights: [400, 600, 700], category: 'heading' },
  { family: 'Libre Baskerville', weights: [400, 700], category: 'heading' },
  { family: 'Lora', weights: [400, 600, 700], category: 'heading' },
  { family: 'PT Serif', weights: [400, 700], category: 'heading' },
  { family: 'Vollkorn', weights: [400, 600, 700], category: 'heading' },
  { family: 'Alegreya', weights: [400, 600, 700], category: 'heading' },
  { family: 'Cardo', weights: [400, 700], category: 'heading' },
  { family: 'Philosopher', weights: [400, 700], category: 'heading' },
  { family: 'Cinzel Decorative', weights: [400, 700], category: 'heading' },
  { family: 'IM Fell English', weights: [400], category: 'heading' },
  { family: 'UnifrakturMaguntia', weights: [400], category: 'heading' },
  { family: 'MedievalSharp', weights: [400], category: 'heading' },
  { family: 'Almendra', weights: [400, 700], category: 'heading' },
  { family: 'Bree Serif', weights: [400], category: 'heading' },
]

export const BODY_FONTS: FontOption[] = [
  { family: 'Inter', weights: [400, 500, 600], category: 'body' },
  { family: 'Roboto', weights: [400, 500, 700], category: 'body' },
  { family: 'Open Sans', weights: [400, 600, 700], category: 'body' },
  { family: 'Lato', weights: [400, 700], category: 'body' },
  { family: 'Nunito Sans', weights: [400, 600, 700], category: 'body' },
  { family: 'Source Sans 3', weights: [400, 600, 700], category: 'body' },
  { family: 'Work Sans', weights: [400, 500, 600], category: 'body' },
  { family: 'Mulish', weights: [400, 600, 700], category: 'body' },
  { family: 'Rubik', weights: [400, 500, 700], category: 'body' },
  { family: 'Karla', weights: [400, 600, 700], category: 'body' },
  { family: 'Manrope', weights: [400, 600, 700], category: 'body' },
  { family: 'Public Sans', weights: [400, 600, 700], category: 'body' },
  { family: 'Barlow', weights: [400, 600, 700], category: 'body' },
  { family: 'Noto Sans', weights: [400, 600, 700], category: 'body' },
  { family: 'PT Sans', weights: [400, 700], category: 'body' },
  { family: 'Assistant', weights: [400, 600, 700], category: 'body' },
  { family: 'Figtree', weights: [400, 600, 700], category: 'body' },
  { family: 'Hanken Grotesk', weights: [400, 600, 700], category: 'body' },
  { family: 'DM Sans', weights: [400, 600, 700], category: 'body' },
]

export const ALL_FONTS = [...HEADING_FONTS, ...BODY_FONTS]

export const DEFAULT_FONT_HEADING = 'Cinzel'
export const DEFAULT_FONT_BODY = 'Inter'

// Gewichte für Einträge ohne eigene Angabe (ältere gespeicherte Listen). Beim Laden zählen nur
// die Schnitte, die das @fontsource-Paket wirklich hat (loadFonts.ts).
export const CUSTOM_FONT_WEIGHTS = [400, 600, 700]

/** Eingebaute Schrift mit diesem Namen (für Einträge, die eine gespeicherte Liste nennt) */
export function builtInFont(family: string): FontOption | undefined {
  return ALL_FONTS.find(f => f.family.toLowerCase() === family.toLowerCase())
}

const FONT_FORMAT_BY_EXT: Record<string, string> = {
  '.woff2': 'woff2',
  '.woff': 'woff',
  '.ttf': 'truetype',
  '.otf': 'opentype',
}

export function uploadedFontUrl(fileName: string): string {
  return `/uploads/fonts/${fileName}`
}

// Erzeugt @font-face-Regeln für alle eigenen hochgeladenen Fonts in der Liste (eingebaute
// Schriften ohne uploadedFileName werden übersprungen, die lädt loadFonts.ts). Eine
// hochgeladene Datei liefert genau einen Schnitt.
export function fontFaceCssFor(fonts: { family: string; uploadedFileName?: string | null }[]): string {
  return fonts
    .filter((f): f is { family: string; uploadedFileName: string } => !!f.uploadedFileName)
    .map(f => {
      const ext = f.uploadedFileName.slice(f.uploadedFileName.lastIndexOf('.')).toLowerCase()
      const format = FONT_FORMAT_BY_EXT[ext] ?? 'woff2'
      return `@font-face { font-family: '${f.family}'; src: url('${uploadedFontUrl(f.uploadedFileName)}') format('${format}'); font-display: swap; }`
    })
    .join('\n')
}

export interface CustomFontEntry {
  family: string
  weights?: number[] | null
  // Gesetzt = eigene hochgeladene Datei statt einer eingebauten Schrift, siehe FontOption.
  uploadedFileName?: string | null
}

// Eigene Liste im Design-Modul komplett gesetzt (auch leer, z.B. wenn zuletzt alle Fonts einer
// Kategorie gelöscht wurden) -> die übernimmt vollständig; sonst der eingebaute Startzustand.
// null/undefined ("noch nie angefasst") ist von [] ("bewusst leer geräumt") zu unterscheiden.
export function resolveHeadingFonts(custom: CustomFontEntry[] | null | undefined): FontOption[] {
  if (!custom) return HEADING_FONTS
  return custom.map(f => ({
    family: f.family,
    weights: f.weights?.length ? f.weights : CUSTOM_FONT_WEIGHTS,
    category: 'heading' as const,
    uploadedFileName: f.uploadedFileName,
    uploadedFileUrl: f.uploadedFileName ? uploadedFontUrl(f.uploadedFileName) : null,
  }))
}

export function resolveBodyFonts(custom: CustomFontEntry[] | null | undefined): FontOption[] {
  if (!custom) return BODY_FONTS
  return custom.map(f => ({
    family: f.family,
    weights: f.weights?.length ? f.weights : CUSTOM_FONT_WEIGHTS,
    category: 'body' as const,
    uploadedFileName: f.uploadedFileName,
    uploadedFileUrl: f.uploadedFileName ? uploadedFontUrl(f.uploadedFileName) : null,
  }))
}
