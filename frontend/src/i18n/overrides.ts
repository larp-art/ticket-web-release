import type { i18n as I18n } from 'i18next'

// Angepasste Texte der Instanz (Einstellungen → Sprachen & Texte) liegen über den mitgelieferten. Der Server liefert sie
// flach: { "public.registration.title": "…" }. Für eigene Sprachen sind das die Übersetzungen selbst.

export type FlatTexts = Record<string, string>
type Tree = { [key: string]: unknown }

/** { a: { b: "x", c: ["y"] } } → { "a.b": "x", "a.c.0": "y" } */
export function flattenTexts(tree: unknown, prefix = '', into: FlatTexts = {}): FlatTexts {
  if (typeof tree === 'string') into[prefix] = tree
  else if (Array.isArray(tree)) tree.forEach((v, i) => flattenTexts(v, `${prefix}.${i}`, into))
  else if (tree && typeof tree === 'object')
    for (const [k, v] of Object.entries(tree)) flattenTexts(v, prefix ? `${prefix}.${k}` : k, into)
  return into
}

function setPath(tree: Tree, key: string, value: string) {
  const parts = key.split('.')
  let node: Record<string, unknown> | unknown[] = tree
  for (let i = 0; i < parts.length - 1; i++) {
    const part = parts[i]
    let next = (node as Record<string, unknown>)[part]
    // Ein Text an der Stelle eines Zweigs (oder umgekehrt) passt nicht zur Oberfläche: Eintrag überspringen
    if (typeof next === 'string') return
    if (next === undefined || next === null) {
      next = /^\d+$/.test(parts[i + 1]) ? [] : {}
      ;(node as Record<string, unknown>)[part] = next
    }
    node = next as Record<string, unknown> | unknown[]
  }
  const last = parts[parts.length - 1]
  const existing = (node as Record<string, unknown>)[last]
  if (existing !== undefined && typeof existing !== 'string') return
  ;(node as Record<string, unknown>)[last] = value
}

/** Mitgelieferte Texte plus Anpassungen als neuer Baum; base bleibt unverändert. */
export function mergeTexts(base: unknown, overrides: FlatTexts): Tree {
  const tree = structuredClone((base ?? {}) as Tree)
  for (const [key, value] of Object.entries(overrides)) if (typeof value === 'string' && value !== '') setPath(tree, key, value)
  return tree
}

const pristine = new Map<string, unknown>()

/** Merkt die mitgelieferten Texte einer Sprache, bevor Anpassungen darüberliegen. */
export function rememberBundled(language: string, texts: unknown) {
  pristine.set(language, texts)
}

export function bundledTexts(language: string): unknown {
  return pristine.get(language)
}

/** Legt die Anpassungen einer Sprache über ihre mitgelieferten Texte (und entfernt frühere Anpassungen). */
export function applyOverrides(i18n: I18n, language: string, overrides: FlatTexts) {
  const merged = mergeTexts(pristine.get(language), overrides)
  if (i18n.hasResourceBundle(language, 'translation')) i18n.removeResourceBundle(language, 'translation')
  i18n.addResourceBundle(language, 'translation', merged, true, true)
}
