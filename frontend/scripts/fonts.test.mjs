// Schriften kommen aus dem eigenen Build (@fontsource), nie von Google Fonts.
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync, readdirSync, statSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { generate } from './fonts-generate.mjs'

const root = join(dirname(fileURLToPath(import.meta.url)), '..')
const GOOGLE_FONTS = /fonts\.(googleapis|gstatic)\.com/

function filesUnder(dir) {
  return readdirSync(dir).flatMap(name => {
    const path = join(dir, name)
    return statSync(path).isDirectory() ? filesUnder(path) : [path]
  })
}

test('fontFiles.ts passt zur Schriftliste, jede Schrift ist installiert und frei lizenziert', () => {
  const { text, problems } = generate()
  assert.deepEqual(problems, [])
  const current = readFileSync(join(root, 'src/design/fontFiles.ts'), 'utf8').replace(/\r\n/g, '\n')
  assert.equal(current, text, 'veraltet: node --experimental-strip-types scripts/fonts-generate.mjs')
})

test('weder index.html noch der Quellcode laden etwas von Google Fonts', () => {
  const sources = [join(root, 'index.html'), ...filesUnder(join(root, 'src')).filter(f => /\.(tsx?|css|html)$/.test(f))]
  const hits = sources.filter(f => GOOGLE_FONTS.test(readFileSync(f, 'utf8')))
  assert.deepEqual(hits, [])
})

test('die CSP von nginx erlaubt Google Fonts nicht', () => {
  const template = readFileSync(join(root, '../nginx/nginx.conf.template'), 'utf8')
  assert.equal(GOOGLE_FONTS.test(template), false)
})
