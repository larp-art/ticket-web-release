import { FONT_FILES } from './fontFiles'

/** Schrift ist im eigenen Build enthalten (sonst nur als hochgeladene Datei nutzbar) */
export function hasFontFiles(family: string): boolean {
  return Object.prototype.hasOwnProperty.call(FONT_FILES, family)
}

/**
 * Lädt die gewünschten Schnitte eingebauter Schriften aus dem eigenen Build (je Schnitt einmal, danach aus dem
 * Modul-Cache). Schnitte, die das Paket nicht hat, fallen weg; hat es keinen davon, kommen alle vorhandenen.
 * Unbekannte Namen (etwa frühere Google-Schriften in einer gespeicherten Liste) bleiben ohne Datei, der Browser
 * nimmt dann die Ersatzschrift.
 */
export function loadFonts(fonts: { family: string; weights: number[] }[]): void {
  for (const font of fonts) {
    const byWeight = FONT_FILES[font.family]
    if (!byWeight) continue
    const wanted = font.weights.filter(w => byWeight[w])
    for (const weight of wanted.length > 0 ? wanted : Object.keys(byWeight).map(Number)) {
      void byWeight[weight]().catch(() => {})
    }
  }
}
