// Farbschemata des Admin-Bereichs (src/admin-themes.json) und die Rollen-Palette der festen Admin-Farben.
//
// Admin-Seiten nutzen benannte Rollen statt fester Farben: Flächen und Rahmen var(--ac-<name>) bzw. Tailwind bg-ac-<name>,
// border-ac-<name>; Schrift var(--ac-fg-<name>) bzw. text-fg-<name>. Die Palette in admin-themes.json legt je Rolle den
// Grundwert im dunklen Design fest. Dieses Skript schreibt src/admin-colors.css: die Tailwind-Farben (@theme inline), die
// Grundwerte (:root, gilt auch ohne Theme), je Theme die Variablen --at-* und die umgerechneten Rollen (läuft vor dev und build).
//
// Umrechnung: Bezug ist die dunkle Kachel #141414. Eine Farbe mit Kontrast r zu ihr bekommt Kontrast r^γ zur Kachelfarbe
// des Themes — bei hellen Themes in die Gegenrichtung (Leuchtdichte gespiegelt, #141414 wird zur hellen Kachel), bei
// dunklen in dieselbe. Ein Paar aus Grund und Schrift, das im dunklen Design lesbar war, bleibt damit lesbar. γ ist so
// gewählt, dass Weiß Weiß bleibt (dunkel) bzw. Schwarz fast Schwarz wird (hell, mit 0,9 etwas weicher).
// Farbton und Buntheit bleiben (OKLCH), Werte außerhalb von sRGB werden in der Buntheit gekürzt. Neutrale Grautöne
// bekommen die Tönung des Themes (zwischen Kachel- und Schriftfarbe), außer bei tint: false.
// Schrift (fg-) bekommt mindestens 5,3:1 zur Kachel; blasser Nebentext, der schon im dunklen Design zu schwach war,
// wird dabei kräftiger, die Abstufung bleibt erhalten.
//
// Aufruf: node scripts/admin-colors.mjs [--check]   (--check: nur prüfen, ob die Datei aktuell ist und die Quellen nur
// bekannte Rollen und keine festen --ac-<hex> mehr verwenden)
import { readFileSync, writeFileSync, readdirSync, statSync, existsSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = join(dirname(fileURLToPath(import.meta.url)), '..', 'src')
const out = join(root, 'admin-colors.css')
const TILE = luminance([0x14 / 255, 0x14 / 255, 0x14 / 255]) + 0.05
const GAMMA = 0.9

function walk(dir, files = []) {
  for (const name of readdirSync(dir)) {
    const p = join(dir, name)
    if (statSync(p).isDirectory()) walk(p, files)
    else if (/\.(tsx?|css)$/.test(name) && p !== out) files.push(p)
  }
  return files
}

function lin(c) { return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4 }
function gam(c) { return c <= 0.0031308 ? 12.92 * c : 1.055 * c ** (1 / 2.4) - 0.055 }
function luminance([r, g, b]) { return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b) }

function toOklch([r, g, b]) {
  const [R, G, B] = [lin(r), lin(g), lin(b)]
  const l = Math.cbrt(0.4122214708 * R + 0.5363325363 * G + 0.0514459929 * B)
  const m = Math.cbrt(0.2119034982 * R + 0.6806995451 * G + 0.1073969566 * B)
  const s = Math.cbrt(0.0883024619 * R + 0.2817188376 * G + 0.6299787005 * B)
  const L = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s
  const a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s
  const bb = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s
  return [L, Math.hypot(a, bb), Math.atan2(bb, a)]
}

// OKLCH -> lineares sRGB (ungeklemmt)
function fromOklch(L, C, h) {
  const a = C * Math.cos(h), b = C * Math.sin(h)
  const l = (L + 0.3963377774 * a + 0.2158037573 * b) ** 3
  const m = (L - 0.1055613458 * a - 0.0638541728 * b) ** 3
  const s = (L - 0.0894841775 * a - 1.2914855480 * b) ** 3
  return [
    4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
    -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
    -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s,
  ]
}
const inGamut = rgb => rgb.every(c => c >= -1e-4 && c <= 1 + 1e-4)

// Farbe mit Farbton h, höchstens Buntheit C und genau der Leuchtdichte Y
function withLuminance(Y, C, h) {
  let lo = 0, hi = 1, rgb = [0, 0, 0]
  for (let i = 0; i < 40; i++) {
    const L = (lo + hi) / 2
    let c = C
    rgb = fromOklch(L, c, h)
    for (let j = 0; j < 30 && !inGamut(rgb); j++) { c *= 0.9; rgb = fromOklch(L, c, h) }
    if (!inGamut(rgb)) rgb = fromOklch(L, 0, h)
    const y = 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2]
    if (y < Y) lo = L; else hi = L
  }
  return rgb.map(c => Math.round(Math.min(1, Math.max(0, gam(Math.min(1, Math.max(0, c))))) * 255))
}

const TEXT_MIN = 5.3, TEXT_FREE = 8
const hexRgb = hex => [0, 2, 4].map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
const toHex = rgb => '#' + rgb.map(v => v.toString(16).padStart(2, '0')).join('')
const oklab = rgb => { const [L, C, h] = toOklch(rgb); return [L, C * Math.cos(h), C * Math.sin(h)] }

// Theme-Parameter: Kachelfarbe (surface), hell/dunkel und Tönung für neutrale Grautöne
function themeParams(theme) {
  const surface = hexRgb((theme.mapSurface ?? theme.vars.surface).slice(1))
  const Ys = luminance(surface) + 0.05
  const maxR = 1.05 / TILE                              // Kontrast Weiß zur dunklen Kachel
  // Dunkel: hellste Farbe (Weiß) bleibt Weiß; Hell: dunkelste wird fast Schwarz, der Exponent 0,9 nimmt ihm etwas Härte
  const gamma = theme.light ? GAMMA * Math.log(Ys / 0.05) / Math.log(1.05 / 0.05) : Math.log(1.05 / Ys) / Math.log(maxR)
  const tint = theme.tint === false ? null : { s: oklab(surface), t: oklab(hexRgb(theme.vars.text.slice(1))), Ls: toOklch(surface)[0], Lt: toOklch(hexRgb(theme.vars.text.slice(1)))[0] }
  return { light: theme.light, Ys, gamma, tint }
}

export function mapColor(hex, text, P) {
  const rgb = hexRgb(hex)
  const alpha = hex.length === 8 ? hex.slice(6) : ''
  const r = (luminance(rgb) + 0.05) / TILE               // Kontrast zur dunklen Kachel (>1 heller, <1 dunkler)
  let c = r ** P.gamma
  // nur Farben, die auf der dunklen Kachel überhaupt sichtbar waren (r ≥ 1,5), sind echte Schrift
  // auf getönten hellen Kacheln (dunkler als Weiß) etwas mehr, damit es auch auf den noch dunkleren Flächen daneben reicht
  const min = P.light ? TEXT_MIN * 1.05 / P.Ys : TEXT_MIN
  if (text && r >= 1.5 && c < TEXT_FREE) c = min + (c - 1) * (TEXT_FREE - min) / (TEXT_FREE - 1)
  // dunkles Theme ohne Tönung mit Bezug #141414: unveränderte Farben exakt beibehalten (keine Rundungsabweichung)
  if (!P.light && !P.tint && Math.abs(c - r) < 1e-9 && Math.abs(P.Ys - TILE) < 1e-9) return '#' + hex
  const Y = Math.min(1, Math.max(0, P.light ? P.Ys / c - 0.05 : P.Ys * c - 0.05))
  let [, C, h] = toOklch(rgb)
  if (P.tint && C < 0.03) {
    // neutrale Grautöne bekommen die Tönung des Themes: zwischen Kachel- und Schriftfarbe je nach Helligkeit
    const L = withLuminanceL(Y)
    const k = Math.min(1, Math.max(0, (L - P.tint.Ls) / ((P.tint.Lt - P.tint.Ls) || 1)))
    const a = P.tint.s[1] + (P.tint.t[1] - P.tint.s[1]) * k, b = P.tint.s[2] + (P.tint.t[2] - P.tint.s[2]) * k
    C = Math.hypot(a, b); h = Math.atan2(b, a)
  }
  return toHex(withLuminance(Y, C, h)) + alpha
}
// OKLab-Helligkeit eines Graus mit Leuchtdichte Y
function withLuminanceL(Y) { return Math.cbrt(Y) }

export function lightOf(hex, text = false) {
  return mapColor(hex, text, themeParams({ light: true, tint: false, vars: { surface: '#ffffff', text: '#000000' } }))
}

const config = JSON.parse(readFileSync(join(root, 'admin-themes.json'), 'utf8'))
const themes = config.themes
// [CSS-Variable, Tailwind-Farbe, Grundwert ohne #, Schrift?]
const roles = [
  ...Object.entries(config.palette.surface).map(([n, hex]) => [`--ac-${n}`, `ac-${n}`, hex.slice(1).toLowerCase(), false]),
  ...Object.entries(config.palette.text).map(([n, hex]) => [`--ac-fg-${n}`, `fg-${n}`, hex.slice(1).toLowerCase(), true]),
]
// Theme-Variablen --at-* (Grund, Kachel, Rahmen, Schrift, Akzent …) zusätzlich als Tailwind-Farben at-<name>
const themeVars = Object.keys(themes[0].vars)

const blocks = themes.map(t => {
  const vars = Object.entries(t.vars).map(([k, v]) => `  --at-${k}: ${v};`).join('\n')
  const P = themeParams(t)
  // --at-* zweimal: auf .admin-layout gegen die Grundwerte in index.css (gleiche Spezifität, später geladen), und am
  // <body> mit data-admin-theme, damit auch Fenster per Portal (components/ui/Modal) die Theme-Variablen haben
  return `.admin-layout[data-admin-theme="${t.id}"] {\n${vars}\n}\n` +
    `[data-admin-theme="${t.id}"] {\n${vars}\n${roles.map(([v, , hex, text]) => `  ${v}: ${mapColor(hex, text, P)};`).join('\n')}\n}\n`
})
const css = `/* Erzeugt von scripts/admin-colors.mjs aus src/admin-themes.json — nicht von Hand ändern.
   Rollen der festen Admin-Farben: Flächen/Rahmen var(--ac-<name>) bzw. bg-ac-<name>, border-ac-<name>; Schrift
   var(--ac-fg-<name>) bzw. text-fg-<name>; Theme-Variablen var(--at-<name>) bzw. bg-at-<name>. :root hält die Grundwerte
   (dunkles Design, auch ohne Theme), je Theme folgen die Variablen --at-* und die umgerechneten Rollen; "dark" hebt nur zu
   blasse Schrift an. data-admin-theme sitzt auf .admin-layout und, für Dialoge außerhalb davon (Portale), auch auf <body>. */
@theme inline {
${roles.map(([v, tw]) => `  --color-${tw}: var(${v});`).join('\n')}
${themeVars.map(k => `  --color-at-${k}: var(--at-${k});`).join('\n')}
}
:root {
${roles.map(([v, , hex]) => `  ${v}: #${hex};`).join('\n')}
}
${blocks.join('\n')}`

// Quellen prüfen: keine festen --ac-<hex> mehr, nur Rollen aus der Palette
function checkSources() {
  const known = new Set(roles.map(r => r[0]))
  const knownTw = new Set([...roles.map(r => r[1]), ...themeVars.map(k => `at-${k}`)])
  const problems = []
  for (const f of walk(root)) {
    const text = readFileSync(f, 'utf8')
    for (const m of text.matchAll(/--acf?-[0-9a-fA-F]{6}\b/g)) problems.push(`${f}: feste Farbe ${m[0]} statt Rolle`)
    for (const m of text.matchAll(/var\((--ac-[a-z][a-z-]*)\)/g)) if (!known.has(m[1])) problems.push(`${f}: unbekannte Rolle ${m[1]}`)
    for (const m of text.matchAll(/(?<![\w-])(?:[a-z-]+:)*!?(?:text|bg|border(?:-[trblxy])?|ring|ring-offset|fill|stroke|accent|caret|outline|decoration|divide|from|via|to)-((?:ac|fg|at)-[a-z][a-z0-9-]*[a-z0-9])(?:\/\d+)?!?(?![\w-])/g))
      if (!knownTw.has(m[1])) problems.push(`${f}: unbekannte Farbe ${m[1]}`)
  }
  return problems
}

if (process.argv.includes('--check')) {
  const current = existsSync(out) ? readFileSync(out, 'utf8').replace(/\r\n/g, '\n') : ''
  if (current !== css) { console.error('src/admin-colors.css ist veraltet: node scripts/admin-colors.mjs ausführen.'); process.exit(1) }
  const problems = checkSources()
  if (problems.length) { console.error(problems.join('\n')); process.exit(1) }
  console.log(`admin-colors.css aktuell (${roles.length} Rollen).`)
} else if ((existsSync(out) ? readFileSync(out, 'utf8').replace(/\r\n/g, '\n') : '') !== css) {
  writeFileSync(out, css)
  console.log(`admin-colors.css geschrieben (${roles.length} Rollen).`)
}
