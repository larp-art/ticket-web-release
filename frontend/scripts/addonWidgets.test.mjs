// Tests für die Addon-Widgets (Katalog widgets.json, Adresse und Höhe eines Widgets, Blöcke über die ganze Breite): npm test.

import test from 'node:test'
import assert from 'node:assert/strict'

const { addonBasePath, parseCatalog, widgetSrc, widgetHeight, parseWidgetOptions } = await import('../src/utils/addonWidgets.ts')
const { splitFullWidth } = await import('../src/types/blocks.ts')
const { blockTexts } = await import('../src/utils/pageTexts.ts')

test('addonBasePath: kebab-case des Plugin-Keys', () => {
  assert.equal(addonBasePath('Shop'), '/shop')
  assert.equal(addonBasePath('PnpDisplay'), '/pnp-display')
  assert.equal(addonBasePath('ExchangeHub'), '/exchange-hub')
})

const catalog = () => parseCatalog('Shop', '/api/shop', {
  title: 'Onlineshop',
  widgets: [{
    id: 'highlights', title: 'Highlight-Gruppe', description: 'Produkte einer Gruppe', path: 'app/widgets/highlights',
    params: [
      { key: 'group', label: 'Gruppe', type: 'select', required: true, optionsUrl: '/api/shop/widgets/options/groups', emptyLabel: 'Gruppe wählen' },
      { key: 'limit', label: 'Anzahl', type: 'number', default: 6, min: 1, max: 12 },
      { key: 'prices', label: 'Preise', type: 'boolean', default: true },
      { key: 'title', label: 'Titel', type: 'text' },
    ],
  }],
})

test('parseCatalog: Katalog mit Widgets und Parametern, Vorgaben als Text', () => {
  const c = catalog()
  assert.equal(c.addon, 'Shop')
  assert.equal(c.basePath, '/api/shop')
  assert.equal(c.title, 'Onlineshop')
  assert.deepEqual(c.widgets.map(w => w.id), ['highlights'])
  assert.deepEqual(c.widgets[0].params.map(p => `${p.key}:${p.type}:${p.default ?? ''}`), ['group:select:', 'limit:number:6', 'prices:boolean:true', 'title:text:'])
  assert.equal(c.widgets[0].params[0].required, true)
  // Ohne Titel gilt der Plugin-Key
  assert.equal(parseCatalog('Shop', '/shop', { widgets: [{ id: 'a', title: 'A', path: 'w/a' }] }).title, 'Shop')
})

test('parseCatalog: kein Katalog', () => {
  assert.equal(parseCatalog('Shop', '/shop', null), null)
  assert.equal(parseCatalog('Shop', '/shop', '<!doctype html>'), null)
  assert.equal(parseCatalog('Shop', '/shop', { widgets: 'x' }), null)
  assert.equal(parseCatalog('Shop', '/shop', { widgets: [] }), null)
  // Nur Admin-Kacheln (larp-art-base): hier kein Widget-Katalog
  assert.equal(parseCatalog('Shop', '/shop', { adminLinks: [{ id: 'a', title: 'A', path: 'x' }] }), null)
})

test('parseCatalog: Widgets mit Pfaden, die den Addon-Pfad verlassen könnten, entfallen', () => {
  const paths = ['/admin', '../admin', 'a/../../b', 'https://fremd.example/x', '//fremd.example/x', 'a\\b', '', 5]
  const c = parseCatalog('Shop', '/api/shop', {
    widgets: [...paths.map((path, i) => ({ id: `w${i}`, title: 'X', path })), { id: 'ok', title: 'Gut', path: 'app/widgets/ok' }, null, { title: 'ohne id', path: 'a' }],
  })
  assert.deepEqual(c.widgets.map(w => w.id), ['ok'])
})

test('parseCatalog: Parameter mit unpassendem Namen, unbekannter Art oder fremder optionsUrl entfallen', () => {
  const c = parseCatalog('Shop', '/api/shop', {
    widgets: [{
      id: 'w', title: 'W', path: 'w',
      params: [
        { key: 'gut', label: 'Gut', type: 'text' },
        { key: 'mit leer', label: 'X', type: 'text' },
        { key: 'a&b', label: 'X', type: 'text' },
        { key: 'art', label: 'X', type: 'date' },
        { key: 'ohneLabel', type: 'text' },
        { key: 'fremd', label: 'X', type: 'select', optionsUrl: 'https://fremd.example/options' },
        { key: 'fremd2', label: 'X', type: 'select', optionsUrl: '//fremd.example/options' },
        { key: 'fremd3', label: 'X', type: 'select', optionsUrl: '/\\fremd.example/options' },
        { key: 'fest', label: 'Fest', type: 'select', options: [{ value: 'a', label: 'A' }, { value: 1, label: 'kaputt' }, null] },
        null,
      ],
    }],
  })
  assert.deepEqual(c.widgets[0].params.map(p => p.key), ['gut', 'fest'])
  assert.deepEqual(c.widgets[0].params[1].options, [{ value: 'a', label: 'A' }])
})

test('parseWidgetOptions: nur Einträge mit value und label', () => {
  assert.deepEqual(parseWidgetOptions([{ value: 'a', label: 'A', extra: 1 }, { value: 'b' }, 'x']), [{ value: 'a', label: 'A' }])
  assert.deepEqual(parseWidgetOptions({ value: 'a', label: 'A' }), [])
})

test('widgetSrc: Adresse aus Katalog und Parametern, nie aus dem Block', () => {
  const c = catalog()
  const w = c.widgets[0]
  assert.equal(widgetSrc(c, w, { group: 'winter' }), '/api/shop/app/widgets/highlights?group=winter&limit=6&prices=true')
  // Gespeicherter Wert vor Vorgabe, Sonderzeichen kodiert, unbekannte Parameter gehen nicht mit
  assert.equal(widgetSrc(c, w, { group: 'a&b=c', limit: '3', prices: 'false', title: 'Über uns', src: 'https://fremd.example', path: '../x' }),
    '/api/shop/app/widgets/highlights?group=a%26b%3Dc&limit=3&prices=false&title=%C3%9Cber+uns')
  // Kaputte Parameter: nur Vorgaben
  assert.equal(widgetSrc(c, w, null), '/api/shop/app/widgets/highlights?limit=6&prices=true')
  assert.equal(widgetSrc(c, w, { group: 5, limit: ['x'] }), '/api/shop/app/widgets/highlights?limit=6&prices=true')
  assert.equal(widgetSrc(c, w, { group: 'sale' }, true), '/api/shop/app/widgets/highlights?group=sale&limit=6&prices=true&fullWidth=1')
  const plain = parseCatalog('Shop', '/shop', { widgets: [{ id: 'a', title: 'A', path: 'widgets/a' }] })
  assert.equal(widgetSrc(plain, plain.widgets[0], { x: '1' }), '/shop/widgets/a')
})

test('widgetHeight: nur Höhenmeldungen, auf 40 bis 100000 px begrenzt', () => {
  assert.equal(widgetHeight({ type: 'larp-widget-height', height: 312.2 }), 313)
  assert.equal(widgetHeight({ type: 'larp-widget-height', height: 3 }), 40)
  assert.equal(widgetHeight({ type: 'larp-widget-height', height: 1e9 }), 100000)
  for (const message of [null, 'x', { type: 'other', height: 100 }, { type: 'larp-widget-height', height: '100' }, { type: 'larp-widget-height', height: NaN }, { type: 'larp-widget-height', height: Infinity }])
    assert.equal(widgetHeight(message), null)
})

test('splitFullWidth: Widgets über die ganze Breite teilen die Seite in Abschnitte', () => {
  const text = id => ({ id, type: 'richtext', width: 'full', border: false, content: '' })
  const widget = (id, fullWidth) => ({ id, type: 'addon-widget', width: 'full', border: false, addon: 'Shop', widget: 'highlights', fullWidth })
  const parts = splitFullWidth([text('a'), widget('w1', false), widget('w2', true), widget('w3', true), text('b')])
  assert.deepEqual(parts.map(p => 'full' in p ? `[${p.full.id}]` : p.blocks.map(b => b.id).join('+')), ['a+w1', '[w2]', '[w3]', 'b'])
  assert.deepEqual(splitFullWidth([]), [])
})

test('blockTexts: Parameter eines Addon-Widgets sind keine Texte der Seite', () => {
  const block = { type: 'addon-widget', heading: 'Unsere Highlights', addon: 'Shop', widget: 'highlights', params: { title: 'Winter', label: 'Neu', text: 'x', group: 'winter' } }
  assert.deepEqual(blockTexts(block).map(t => t.field), ['heading'])
})
