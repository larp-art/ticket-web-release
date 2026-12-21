// Tests für „Form beibehalten“ im Plan-Editor (Griffe am Rahmen wie bei einem Textfeld): npm test.

import test from 'node:test'
import assert from 'node:assert/strict'
import { register } from 'node:module'

// Die Geometrie importiert ohne Dateiendung (wie im Vite-Build): hier „.ts“ ergänzen
register('data:text/javascript,' + encodeURIComponent(`
export async function resolve(spec, ctx, next) {
  try { return await next(spec, ctx) }
  catch (e) { if (spec.startsWith('.') && !/\\.[a-z]+$/i.test(spec)) return next(spec + '.ts', ctx); throw e }
}`))

const { localFrame, resizeByHandle, rotateShape, framePoint } = await import('../src/utils/sitePlan/geometry.ts')

const shape = (points, angle = 0) => ({ id: 'a', kind: 'pitch', name: '', points, curved: false, angle, assignable: false, distances: false, keepShape: true })
const rect = shape([[0, 0], [100, 0], [100, 50], [0, 50]])
const near = (a, b) => a.forEach((p, i) => p.forEach((v, k) => assert.ok(Math.abs(v - b[i][k]) < 0.02, `${JSON.stringify(a)} ≠ ${JSON.stringify(b)}`)))

test('Kantenmitte verschiebt nur diese Kante parallel', () => {
  const r = resizeByHandle(rect, localFrame(rect), [1, 0], [140, 999])
  assert.deepEqual(r.points, [[0, 0], [140, 0], [140, 50], [0, 50]])
  const top = resizeByHandle(rect, localFrame(rect), [0, -1], [-5, -30])
  assert.deepEqual(top.points, [[0, -30], [100, -30], [100, 50], [0, 50]])
})

test('Ecke ändert Länge und Breite, die gegenüberliegende Ecke bleibt', () => {
  const r = resizeByHandle(rect, localFrame(rect), [-1, -1], [-20, 10])
  assert.deepEqual(r.points, [[-20, 10], [100, 10], [100, 50], [-20, 50]])
})

test('Umschalt an der Ecke hält das Seitenverhältnis', () => {
  const r = resizeByHandle(rect, localFrame(rect), [1, 1], [150, 60], true)
  assert.deepEqual(r.points, [[0, 0], [150, 0], [150, 75], [0, 75]])
})

test('Die Silhouette bleibt: ein L-Umriss wird nur gestreckt', () => {
  const l = shape([[0, 0], [100, 0], [100, 20], [40, 20], [40, 60], [0, 60]])
  const r = resizeByHandle(l, localFrame(l), [1, 0], [200, 0])
  assert.deepEqual(r.points, [[0, 0], [200, 0], [200, 20], [80, 20], [80, 60], [0, 60]])
})

test('Nicht kleiner als das Minimum, nicht umklappen', () => {
  const r = resizeByHandle(rect, localFrame(rect), [1, 0], [-50, 0], false, 5)
  assert.deepEqual(r.points, [[0, 0], [5, 0], [5, 50], [0, 50]])
})

test('Gedrehte Form: Griffe folgen der Drehung, Kanten bleiben parallel', () => {
  const turned = rotateShape(rect, 30, [50, 25])
  const f = localFrame(turned)
  // Rechte Kantenmitte 40 Einheiten weiter nach außen ziehen
  const handle = framePoint(f, turned.angle, [1, 0])
  const out = [handle[0] + 40 * Math.cos(Math.PI / 6), handle[1] + 40 * Math.sin(Math.PI / 6)]
  const r = resizeByHandle(turned, f, [1, 0], out)
  near(rotateShape(r, -30, [50, 25]).points, [[0, 0], [140, 0], [140, 50], [0, 50]])
})
