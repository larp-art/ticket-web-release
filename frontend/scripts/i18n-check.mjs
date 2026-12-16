// Prüft die Übersetzungen der Oberfläche (npm run i18n:check). Endet mit Code 1 und einer lesbaren Liste, wenn etwas fehlt:
//
//   1. de.json und en.json haben dieselben Schlüssel
//   2. je Schlüssel dieselben {{Platzhalter}}
//   3. jeder im Code fest verwendete Schlüssel (t('…'), i18nKey="…", Schlüssel-Zeichenketten) steht in de.json;
//      Mehrzahl-Endungen (_one/_other …) und zusammengesetzte Schlüssel (`a.b.${x}`) werden über ihren Anfang geprüft
//   4. kein fester Text im Code: JSX-Text, die Attribute placeholder/title/alt/aria-label mit Buchstaben und
//      Zeichenketten mit deutschen Umlauten – außer den Einträgen in scripts/i18n-allow.json (Pfad + Text + Grund)
//
// Ohne zusätzliche Pakete: nutzt die TypeScript-Compiler-API (typescript ist ohnehin devDependency).

import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { createRequire } from 'node:module'

const here = path.dirname(fileURLToPath(import.meta.url))
const root = path.resolve(here, '..')
const srcDir = path.join(root, 'src')
const localesDir = path.join(srcDir, 'i18n', 'locales')
const ts = createRequire(import.meta.url)('typescript')

const readJson = file => JSON.parse(fs.readFileSync(file, 'utf8'))

/** { a: { b: "x", c: ["y"] } } → { "a.b": "x", "a.c.0": "y" } (wie flattenTexts in src/i18n/overrides.ts) */
export function flatten(tree, prefix = '', into = {}) {
  if (Array.isArray(tree)) tree.forEach((v, i) => flatten(v, `${prefix}.${i}`, into))
  else if (tree && typeof tree === 'object') for (const [k, v] of Object.entries(tree)) flatten(v, prefix ? `${prefix}.${k}` : k, into)
  else into[prefix] = tree
  return into
}

const PLURAL = ['_zero', '_one', '_two', '_few', '_many', '_other']
const placeholders = text => [...new Set((String(text).match(/\{\{\s*-?\s*[\w.]+/g) ?? []).map(m => m.replace(/[{\s-]/g, '')))].sort().join(', ')

// ---------- 1 + 2: Schlüssel und Platzhalter ----------

function checkLocales(de, en) {
  const problems = []
  for (const key of Object.keys(de)) if (!(key in en)) problems.push(`fehlt in en.json: ${key}`)
  for (const key of Object.keys(en)) if (!(key in de)) problems.push(`fehlt in de.json: ${key}`)
  for (const [key, value] of Object.entries(de)) {
    if (!(key in en)) continue
    if (typeof value !== 'string' || typeof en[key] !== 'string') { problems.push(`kein Text: ${key}`); continue }
    const a = placeholders(value), b = placeholders(en[key])
    if (a !== b) problems.push(`Platzhalter verschieden: ${key}  (de: ${a || '–'} | en: ${b || '–'})`)
  }
  return problems
}

// ---------- Quelltext ----------

function sourceFiles(dir = srcDir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name)
    if (entry.isDirectory()) { if (full !== localesDir) sourceFiles(full, out) }
    else if (/\.tsx?$/.test(entry.name) && !entry.name.endsWith('.d.ts')) out.push(full)
  }
  return out
}

const parse = file => ts.createSourceFile(file, fs.readFileSync(file, 'utf8'), ts.ScriptTarget.Latest, true,
  file.endsWith('x') ? ts.ScriptKind.TSX : ts.ScriptKind.TS)
const rel = file => path.relative(root, file).split(path.sep).join('/')
const lineOf = (sf, node) => sf.getLineAndCharacterOfPosition(node.getStart(sf)).line + 1
const isPlainString = node => ts.isStringLiteral(node) || ts.isNoSubstitutionTemplateLiteral(node)

// ---------- 3: verwendete Schlüssel ----------

function checkUsedKeys(files, de) {
  const keys = Object.keys(de)
  const keySet = new Set(keys)
  const namespaces = new Set(keys.map(k => k.split('.')[0]))
  // Sehen aus wie Schlüssel, sind aber keine: Andockstellen für Addons (ADDON_SLOTS in src/hooks/useAddonDock.tsx)
  const notKeys = new Set(['admin.settings.locations', 'admin.distribution.plan'])
  const known = key => keySet.has(key) || PLURAL.some(s => keySet.has(key + s)) || keys.some(k => k.startsWith(key + '.'))
  // `a.b.${x}.c`: Es muss einen Schlüssel geben, der so anfängt und so endet
  const knownPattern = (head, tail) => keys.some(k => k.startsWith(head) && (tail === '' || k.endsWith(tail) || PLURAL.some(s => k.endsWith(tail + s))))
  const isTranslate = text => /^(t|i18n\.t|i18next\.t)$/.test(text)
  const problems = []

  for (const file of files) {
    const sf = parse(file)
    const report = (node, text) => problems.push(`${rel(file)}:${lineOf(sf, node)}  ${text}`)

    // Abkürzungen wie  const tp = (key, o) => t(`admin.paymentsConfig.${key}`, o)  →  tp('x') meint admin.paymentsConfig.x
    const scoped = new Map()
    ;(function find(node) {
      if (ts.isVariableDeclaration(node) && ts.isIdentifier(node.name) && node.initializer && ts.isArrowFunction(node.initializer)) {
        const body = node.initializer.body
        if (ts.isCallExpression(body) && isTranslate(body.expression.getText(sf)) && body.arguments[0] && ts.isTemplateExpression(body.arguments[0])) {
          const template = body.arguments[0]
          const param = node.initializer.parameters[0]?.name.getText(sf)
          if (template.templateSpans.length === 1 && template.templateSpans[0].expression.getText(sf) === param && template.templateSpans[0].literal.text === '') {
            if (!scoped.has(node.name.text)) scoped.set(node.name.text, new Set())
            scoped.get(node.name.text).add(template.head.text)
          }
        }
      }
      ts.forEachChild(node, find)
    })(sf)

    const checkKeyArgument = (arg, prefixes) => {
      if (isPlainString(arg)) {
        if (arg.text === '') return
        if (!prefixes.some(p => known(p + arg.text))) report(arg, `Schlüssel fehlt in de.json: ${prefixes.length === 1 ? prefixes[0] : ''}${arg.text}`)
      } else if (ts.isTemplateExpression(arg)) {
        const head = arg.head.text, tail = arg.templateSpans[arg.templateSpans.length - 1].literal.text
        if (!prefixes.some(p => knownPattern(p + head, tail)))
          report(arg, `kein Schlüssel in de.json passt zu: ${prefixes.length === 1 ? prefixes[0] : ''}${head}\${…}${tail}`)
      } else if (ts.isConditionalExpression(arg)) {
        checkKeyArgument(arg.whenTrue, prefixes); checkKeyArgument(arg.whenFalse, prefixes)
      }
    }

    ;(function visit(node) {
      if (ts.isCallExpression(node) && node.arguments.length > 0) {
        const callee = node.expression.getText(sf)
        if (isTranslate(callee) || /^(i18n|i18next)\.exists$/.test(callee)) checkKeyArgument(node.arguments[0], [''])
        else if (scoped.has(callee)) checkKeyArgument(node.arguments[0], [...scoped.get(callee)])
      } else if (ts.isJsxAttribute(node) && node.name.getText(sf) === 'i18nKey' && node.initializer) {
        const value = ts.isJsxExpression(node.initializer) ? node.initializer.expression : node.initializer
        if (value) checkKeyArgument(value, [''])
      } else if (isPlainString(node) && /^[A-Za-z]\w*(\.\w+){2,}$/.test(node.text) && namespaces.has(node.text.split('.')[0])
        && !ts.isImportDeclaration(node.parent) && !notKeys.has(node.text) && !known(node.text)) {
        // Schlüssel, der als Zeichenkette weitergereicht wird (labelKey: 'admin.x.y')
        report(node, `Schlüssel fehlt in de.json: ${node.text}`)
      }
      ts.forEachChild(node, visit)
    })(sf)
  }
  return [...new Set(problems)]
}

// ---------- 4: feste Texte ----------

const TEXT_ATTRIBUTES = new Set(['placeholder', 'title', 'alt', 'aria-label'])
const hasLetters = text => /\p{L}{2,}/u.test(text)
const hasUmlaut = text => /[äöüÄÖÜß]/.test(text)
const squash = text => text.replace(/\s+/g, ' ').trim()

function templateText(node) {
  if (isPlainString(node)) return node.text
  if (ts.isTemplateExpression(node)) return node.head.text + node.templateSpans.map(s => '${}' + s.literal.text).join('')
  return null
}

function findHardcoded(files) {
  const found = []
  for (const file of files) {
    const sf = parse(file)
    const seen = new Set()
    const add = (node, kind, text) => { seen.add(node); found.push({ path: rel(file), line: lineOf(sf, node), kind, literal: squash(text) }) }
    ;(function visit(node) {
      if (ts.isJsxText(node)) {
        if (hasLetters(node.text)) add(node, 'JSX-Text', node.text)
      } else if (ts.isJsxAttribute(node) && node.initializer && TEXT_ATTRIBUTES.has(node.name.getText(sf))) {
        const value = ts.isJsxExpression(node.initializer) ? node.initializer.expression : node.initializer
        const text = value ? templateText(value) : null
        if (text !== null && hasLetters(text.replace(/\$\{\}/g, ''))) add(value, `Attribut ${node.name.getText(sf)}`, text)
      } else if ((isPlainString(node) || ts.isTemplateExpression(node)) && !seen.has(node)) {
        const text = templateText(node)
        if (hasUmlaut(text) && !ts.isImportDeclaration(node.parent)) add(node, 'Zeichenkette mit Umlaut', text)
      }
      ts.forEachChild(node, visit)
    })(sf)
  }
  return found
}

function checkHardcoded(files, allowFile) {
  const allow = fs.existsSync(allowFile) ? readJson(allowFile) : []
  const problems = []
  for (const [i, entry] of allow.entries())
    if (!entry.path || typeof entry.literal !== 'string' || !entry.reason?.trim()) problems.push(`i18n-allow.json: Eintrag ${i + 1} braucht path, literal und reason`)
  const allowed = new Map(allow.map(e => [`${e.path}\n${squash(e.literal ?? '')}`, e]))
  const used = new Set()
  for (const hit of findHardcoded(files)) {
    const key = `${hit.path}\n${hit.literal}`
    if (allowed.has(key)) used.add(key)
    else problems.push(`${hit.path}:${hit.line}  ${hit.kind}: ${JSON.stringify(hit.literal)}`)
  }
  for (const key of allowed.keys()) if (!used.has(key)) problems.push(`i18n-allow.json: Eintrag ohne Fundstelle (entfernen): ${key.replace('\n', '  ')}`)
  return problems
}

// ---------- Lauf ----------

function main() {
  const de = flatten(readJson(path.join(localesDir, 'de.json')))
  const en = flatten(readJson(path.join(localesDir, 'en.json')))
  const files = sourceFiles()
  const sections = [
    ['Schlüssel und Platzhalter (de.json / en.json)', checkLocales(de, en)],
    ['Im Code verwendete Schlüssel', checkUsedKeys(files, de)],
    ['Feste Texte im Code (übersetzen oder in scripts/i18n-allow.json begründen)', checkHardcoded(files, path.join(here, 'i18n-allow.json'))],
  ]
  let total = 0
  for (const [title, problems] of sections) {
    total += problems.length
    if (problems.length === 0) continue
    console.error(`\n✗ ${title}: ${problems.length}`)
    for (const problem of problems) console.error(`  ${problem}`)
  }
  if (total > 0) {
    console.error(`\ni18n-Prüfung: ${total} Fund(e).`)
    process.exit(1)
  }
  console.log(`i18n-Prüfung in Ordnung: ${Object.keys(de).length} Schlüssel, ${files.length} Dateien.`)
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main()
