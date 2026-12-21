// Erzeugt src/design/fontFiles.ts aus HEADING_FONTS/BODY_FONTS (src/design/fonts.ts) und den installierten
// @fontsource-Paketen: je Schrift und Schnitt ein Lader für die Zeichensätze latin und latin-ext. Die Schriften liegen
// damit im eigenen Build, der Browser lädt nichts von Google.
//   node --experimental-strip-types scripts/fonts-generate.mjs           Datei neu schreiben
//   node --experimental-strip-types scripts/fonts-generate.mjs --check   nur prüfen (Abbruch, wenn veraltet)
// Neue Schrift: in fonts.ts eintragen, `npm install @fontsource/<name>`, dieses Skript ausführen.
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { ALL_FONTS } from '../src/design/fonts.ts'

const root = join(dirname(fileURLToPath(import.meta.url)), '..')
const target = join(root, 'src/design/fontFiles.ts')
const SUBSETS = ['latin', 'latin-ext']

export const packageOf = (family) => family.toLowerCase().replace(/\s+/g, '-')

export function generate() {
  const lines = [
    '// ERZEUGT von scripts/fonts-generate.mjs, nicht von Hand ändern.',
    '// Je Schrift und Schnitt die CSS-Dateien der @fontsource-Pakete (Zeichensätze latin und latin-ext). Vite legt die',
    '// Schriftdateien in den eigenen Build; geladen wird eine Schrift erst, wenn sie gebraucht wird.',
    '',
    'export const FONT_FILES: Record<string, Record<number, () => Promise<unknown>>> = {',
  ]
  const problems = []
  for (const font of ALL_FONTS) {
    const pkg = packageOf(font.family)
    const dir = join(root, 'node_modules/@fontsource', pkg)
    if (!existsSync(dir)) { problems.push(`${font.family}: Paket @fontsource/${pkg} fehlt`); continue }
    const license = JSON.parse(readFileSync(join(dir, 'package.json'), 'utf8')).license
    if (!['OFL-1.1', 'Apache-2.0'].includes(license)) problems.push(`${font.family}: Lizenz ${license} ist nicht frei freigegeben`)
    lines.push(`  '${font.family}': {`)
    for (const weight of font.weights) {
      const files = SUBSETS.map(s => `${s}-${weight}.css`).filter(f => existsSync(join(dir, f)))
      if (files.length === 0) { problems.push(`${font.family}: Schnitt ${weight} fehlt`); continue }
      lines.push(`    ${weight}: () => Promise.all([${files.map(f => `import('@fontsource/${pkg}/${f}')`).join(', ')}]),`)
    }
    lines.push('  },')
  }
  lines.push('}', '')
  return { text: lines.join('\n'), problems }
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const { text, problems } = generate()
  if (problems.length > 0) {
    console.error(problems.join('\n'))
    process.exit(1)
  }
  if (process.argv.includes('--check')) {
    const current = existsSync(target) ? readFileSync(target, 'utf8').replace(/\r\n/g, '\n') : ''
    if (current !== text) {
      console.error('src/design/fontFiles.ts ist veraltet: node --experimental-strip-types scripts/fonts-generate.mjs')
      process.exit(1)
    }
    console.log(`fontFiles.ts aktuell (${ALL_FONTS.length} Schriften).`)
  } else {
    writeFileSync(target, text)
    console.log(`src/design/fontFiles.ts geschrieben (${ALL_FONTS.length} Schriften).`)
  }
}
