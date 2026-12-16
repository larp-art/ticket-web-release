// Tests für die Übersetzungs-Bausteine der Oberfläche (npm test → node --experimental-strip-types --test scripts/).
// Ohne zusätzliche Pakete: node:test, die TypeScript-Dateien lädt Node selbst (Typen werden entfernt).

import test from 'node:test'
import assert from 'node:assert/strict'
import { register } from 'node:module'

// Die Quelltexte importieren ohne Dateiendung ('./languages'); Node braucht sie. Nur für relative Pfade nachreichen.
register('data:text/javascript,' + encodeURIComponent(`
  export async function resolve(specifier, context, next) {
    try { return await next(specifier, context) }
    catch (error) {
      if (!specifier.startsWith('.') || /\\.[cm]?[jt]sx?$/.test(specifier)) throw error
      return next(specifier + '.ts', context)
    }
  }
`))

const { flattenTexts, mergeTexts } = await import('../src/i18n/overrides.ts')

// ---------- flattenTexts ----------

test('flattenTexts: Baum wird flach, Listen bekommen ihre Position als Schlüsselteil', () => {
  assert.deepEqual(
    flattenTexts({ a: { b: 'x', c: ['y', 'z'] }, d: 'w' }),
    { 'a.b': 'x', 'a.c.0': 'y', 'a.c.1': 'z', d: 'w' })
})

test('flattenTexts: anderes als Text (Zahl, null) wird ausgelassen', () => {
  assert.deepEqual(flattenTexts({ a: 1, b: null, c: { d: 'x' } }), { 'c.d': 'x' })
})

// ---------- mergeTexts ----------

const base = () => ({
  public: {
    registration: {
      title: 'Anmeldung',
      months: ['Januar', 'Februar', 'März'],
      sections: { ticket: 'Ticket', agb: 'Einverständnis' },
    },
  },
})

test('mergeTexts: ein angepasster Text ersetzt nur diesen, der Rest bleibt', () => {
  const merged = mergeTexts(base(), { 'public.registration.title': 'Jetzt anmelden' })
  assert.equal(merged.public.registration.title, 'Jetzt anmelden')
  assert.deepEqual(merged.public.registration.sections, { ticket: 'Ticket', agb: 'Einverständnis' })
})

test('mergeTexts: Liste bleibt eine Liste, wenn ein Element angepasst wird (public.registration.months)', () => {
  const merged = mergeTexts(base(), { 'public.registration.months.1': 'Feber' })
  const months = merged.public.registration.months
  assert.ok(Array.isArray(months), 'months muss eine Liste bleiben')
  assert.deepEqual(months, ['Januar', 'Feber', 'März'])
})

test('mergeTexts: eine Anpassung ersetzt keinen Zweig durch einen Text', () => {
  const merged = mergeTexts(base(), { 'public.registration': 'kaputt', 'public.registration.months': 'kaputt', 'public.registration.sections': 'kaputt' })
  assert.deepEqual(merged, base())
})

test('mergeTexts: eine Anpassung unterhalb eines Texts wird übersprungen', () => {
  const merged = mergeTexts(base(), { 'public.registration.title.sub': 'kaputt' })
  assert.equal(merged.public.registration.title, 'Anmeldung')
})

test('mergeTexts: leere Anpassung wird ignoriert', () => {
  const merged = mergeTexts(base(), { 'public.registration.title': '' })
  assert.equal(merged.public.registration.title, 'Anmeldung')
})

test('mergeTexts: unbekannte Schlüssel werden angelegt (Texte eigener Sprachen), auch als Liste', () => {
  const merged = mergeTexts({}, { 'public.registration.title': 'Inscription', 'public.registration.months.0': 'janvier', 'public.registration.months.1': 'février' })
  assert.equal(merged.public.registration.title, 'Inscription')
  assert.deepEqual(merged.public.registration.months, ['janvier', 'février'])
})

test('mergeTexts: die mitgelieferten Texte bleiben unverändert', () => {
  const original = base()
  mergeTexts(original, { 'public.registration.title': 'Neu', 'public.registration.months.0': 'Jänner' })
  assert.deepEqual(original, base())
})

test('flattenTexts und mergeTexts passen zusammen: flach und zurück ergibt denselben Baum', () => {
  assert.deepEqual(mergeTexts({}, flattenTexts(base())), base())
})

// ---------- localize ----------
// Lädt ohne Browser: localStorage fehlt (wird abgefangen), die Inhaltsübersetzungen holt fetch – hier ein Ersatz.

const dictionary = { fr: { 'Großes Zelt': 'Grande tente' }, en: { 'Nur Deutsch': 'German only' } }
const asked = []
globalThis.fetch = async (url, init) => {
  const language = decodeURIComponent(String(url).split('/').pop())
  const { sources } = JSON.parse(init.body)
  asked.push({ language, sources })
  const found = Object.fromEntries(sources.filter(s => dictionary[language]?.[s]).map(s => [s, dictionary[language][s]]))
  return { ok: true, json: async () => found }
}
const arrived = () => new Promise(resolve => setTimeout(resolve, 80))   // content.ts sammelt Anfragen 25 ms lang

const { localize } = await import('../src/utils/localize.ts')

test('localize: Deutsch nimmt den deutschen Text und fragt nichts an', async () => {
  assert.equal(localize('de', 'Hallo', 'Hello'), 'Hallo')
  await arrived()
  assert.equal(asked.length, 0)
})

test('localize: Englisch nimmt das eigene Feld; fehlt es, bleibt der deutsche Text', () => {
  assert.equal(localize('en', 'Hallo', 'Hello'), 'Hello')
  assert.equal(localize('en-GB', 'Hallo', 'Hello'), 'Hello')
  assert.equal(localize('en', 'Hallo', '  '), 'Hallo')
  assert.equal(localize('en', 'Hallo', null), 'Hallo')
})

test('localize: Englisch ohne eigenes Feld kommt aus den Inhaltsübersetzungen, sobald sie da sind', async () => {
  assert.equal(localize('en', 'Nur Deutsch', ''), 'Nur Deutsch')
  await arrived()
  assert.equal(localize('en', 'Nur Deutsch', ''), 'German only')
})

test('localize: weitere Sprache aus den Inhaltsübersetzungen, sonst Englisch vor Deutsch', async () => {
  // Vor der Antwort des Servers: Englisch, wenn vorhanden
  assert.equal(localize('fr', 'Großes Zelt', 'Large tent'), 'Large tent')
  assert.equal(localize('fr', 'Ohne Übersetzung', 'No translation'), 'No translation')
  assert.equal(localize('fr', 'Nur deutsch gepflegt', null), 'Nur deutsch gepflegt')
  await arrived()
  assert.equal(localize('fr', 'Großes Zelt', 'Large tent'), 'Grande tente')
  assert.equal(localize('fr', 'Ohne Übersetzung', 'No translation'), 'No translation')
  assert.equal(localize('fr', 'Nur deutsch gepflegt', null), 'Nur deutsch gepflegt')
})

test('localize: ohne deutschen Text bleibt der englische, ohne beides undefined', () => {
  assert.equal(localize('de', null, 'Hello'), 'Hello')
  assert.equal(localize('fr', undefined, 'Hello'), 'Hello')
  assert.equal(localize('de', null, null), undefined)
})
