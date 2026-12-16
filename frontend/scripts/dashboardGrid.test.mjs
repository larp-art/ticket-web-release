// Tests für das Raster der Dashboard-Kacheln (src/utils/dashboardGrid.ts).

import test from 'node:test'
import assert from 'node:assert/strict'

const {
  placeTiles, moveTile, compactRows, rowCount, cellAt, mergeHidden, orderByPositions, stepFrom, textColorFor, backgroundOf,
} = await import('../src/utils/dashboardGrid.ts')

const KEYS = ['events', 'tickets', 'pages', 'users', 'roles']

test('placeTiles: ohne Anordnung Zeile für Zeile in der Reihenfolge des Codes', () => {
  assert.deepEqual(placeTiles(KEYS, null, 4), {
    events: { x: 0, y: 0 }, tickets: { x: 1, y: 0 }, pages: { x: 2, y: 0 }, users: { x: 3, y: 0 }, roles: { x: 0, y: 1 },
  })
})

test('placeTiles: gespeicherte Plätze gelten, der Rest füllt die ersten freien Stellen', () => {
  const p = placeTiles(KEYS, { events: { x: 0, y: 0 }, tickets: { x: 7, y: 2 } }, 8)
  assert.deepEqual(p.tickets, { x: 7, y: 2 })
  assert.deepEqual(p.pages, { x: 1, y: 0 })
  assert.deepEqual(p.roles, { x: 3, y: 0 })
})

test('placeTiles: Platz außerhalb des Rasters oder doppelt wird neu vergeben', () => {
  const p = placeTiles(['a', 'b', 'c'], { a: { x: 9, y: 0 }, b: { x: 1, y: 0 }, c: { x: 1, y: 0 } }, 4)
  assert.deepEqual(p.b, { x: 1, y: 0 })
  assert.deepEqual(p.a, { x: 0, y: 0 })
  assert.deepEqual(p.c, { x: 2, y: 0 })
})

test('placeTiles: Handy-Raster ohne eigene Anordnung folgt der Reihenfolge des breiten', () => {
  const wide = { roles: { x: 0, y: 0 }, events: { x: 5, y: 0 }, tickets: { x: 0, y: 1 } }
  assert.deepEqual(orderByPositions(KEYS, wide), ['roles', 'events', 'tickets', 'pages', 'users'])
  const narrow = placeTiles(KEYS, null, 4, wide)
  assert.deepEqual(narrow.roles, { x: 0, y: 0 })
  assert.deepEqual(narrow.events, { x: 1, y: 0 })
  assert.deepEqual(narrow.users, { x: 0, y: 1 })
})

test('moveTile: auf freien Platz verschieben, auf belegtem tauschen', () => {
  const p = { a: { x: 0, y: 0 }, b: { x: 1, y: 0 } }
  assert.deepEqual(moveTile(p, 'a', { x: 3, y: 2 }), { a: { x: 3, y: 2 }, b: { x: 1, y: 0 } })
  assert.deepEqual(moveTile(p, 'a', { x: 1, y: 0 }), { a: { x: 1, y: 0 }, b: { x: 0, y: 0 } })
  assert.equal(moveTile(p, 'a', { x: 0, y: 0 }), p)
})

test('compactRows: leere Zeilen fallen weg, Lücken in der Zeile bleiben', () => {
  const p = compactRows({ a: { x: 3, y: 2 }, b: { x: 0, y: 5 }, c: { x: 1, y: 5 } })
  assert.deepEqual(p, { a: { x: 3, y: 0 }, b: { x: 0, y: 1 }, c: { x: 1, y: 1 } })
  assert.equal(rowCount(p), 2)
  assert.equal(rowCount({}), 0)
})

test('cellAt: Zeiger auf Platz, am Rand begrenzt', () => {
  const grid = { left: 100, top: 50, width: 8 * 100 + 7 * 16 }
  assert.deepEqual(cellAt({ x: 105, y: 55 }, grid, 8, 3, 110, 16), { x: 0, y: 0 })
  assert.deepEqual(cellAt({ x: 100 + 2 * 116 + 50, y: 50 + 126 + 60 }, grid, 8, 3, 110, 16), { x: 2, y: 1 })
  assert.deepEqual(cellAt({ x: 5000, y: 5000 }, grid, 8, 3, 110, 16), { x: 7, y: 2 })
  assert.deepEqual(cellAt({ x: 0, y: 0 }, grid, 8, 3, 110, 16), { x: 0, y: 0 })
})

test('stepFrom: Pfeiltasten bleiben im Raster', () => {
  assert.deepEqual(stepFrom({ x: 0, y: 0 }, 'left', 4, 3), { x: 0, y: 0 })
  assert.deepEqual(stepFrom({ x: 3, y: 0 }, 'right', 4, 3), { x: 3, y: 0 })
  assert.deepEqual(stepFrom({ x: 1, y: 1 }, 'down', 4, 3), { x: 1, y: 2 })
  assert.deepEqual(stepFrom({ x: 1, y: 2 }, 'down', 4, 3), { x: 1, y: 2 })
})

test('mergeHidden: unsichtbare Kacheln behalten ihren Platz, wenn er frei ist', () => {
  const visible = { a: { x: 0, y: 0 } }
  assert.deepEqual(mergeHidden(visible, { a: { x: 5, y: 5 }, b: { x: 1, y: 0 }, c: { x: 0, y: 0 } }),
    { a: { x: 0, y: 0 }, b: { x: 1, y: 0 } })
})

test('textColorFor: dunkle Schrift auf hellem, helle auf dunklem Grund', () => {
  assert.equal(textColorFor('#ffffff'), '#111111')
  assert.equal(textColorFor('#f3efe6'), '#111111')
  assert.equal(textColorFor('#1f2937'), '#ffffff')
  assert.equal(textColorFor('#2563eb'), '#ffffff')
})

test('backgroundOf: eigene Farbe vor der für alle, Ungültiges zählt nicht', () => {
  const layout = { tiles: { a: { background: '#112233' }, b: { background: 'red' } }, background: '#ffffff' }
  assert.equal(backgroundOf(layout, 'a'), '#112233')
  assert.equal(backgroundOf(layout, 'b'), '#ffffff')
  assert.equal(backgroundOf({}, 'a'), null)
  assert.equal(backgroundOf(null, 'a'), null)
})
