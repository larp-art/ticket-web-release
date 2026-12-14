// Tests für die Texte einer Seite aus Blöcken (Übersetzer im Seiten-Editor, Anzeige): npm test.

import test from 'node:test'
import assert from 'node:assert/strict'

const { blockTexts, pageTexts, isBlankText, normalizeSource } = await import('../src/utils/pageTexts.ts')
const { portraitHubLinks, resolveClickAction } = await import('../src/types/blocks.ts')

const fields = block => blockTexts(block).map(t => `${t.list ? `${t.list}.${t.index}.` : ''}${t.field}${t.rich ? ' (rich)' : ''}`)

test('blockTexts: Überschrift und formatierter Text, Leeres fehlt', () => {
  assert.deepEqual(fields({ type: 'richtext', heading: 'Willkommen', content: '<p>Hallo</p>' }), ['heading', 'content (rich)'])
  assert.deepEqual(fields({ type: 'richtext', heading: '  ', content: '<p></p>' }), [])
})

test('blockTexts: Portrait mit Name als Zeile, Text formatiert; Shop-Text ist eine Zeile', () => {
  assert.deepEqual(fields({ type: 'portrait', title: 'Alrik', text: '<p>Wirt</p>', imageUrl: '/x.jpg' }), ['text (rich)', 'title'])
  assert.deepEqual(fields({ type: 'shop', text: 'Zum Shop' }), ['text'])
})

test('blockTexts: Bild-Block nimmt die Bilder, nicht den Spiegel des ersten am Block', () => {
  const block = {
    type: 'image', url: '/a.jpg', alt: 'Burg', caption: 'Die Burg',
    images: [{ id: '1', url: '/a.jpg', alt: 'Burg', caption: 'Die Burg' }, { id: '2', url: '/b.jpg', alt: '', caption: 'Das Tor' }],
  }
  assert.deepEqual(fields(block), ['images.0.caption', 'images.0.alt', 'images.1.caption'])
  // Ältere Blöcke ohne Liste: die Felder am Block
  assert.deepEqual(fields({ type: 'image', url: '/a.jpg', alt: 'Burg' }), ['alt'])
})

test('blockTexts: Text neben dem Bild nur mit gewählter Lage', () => {
  assert.deepEqual(fields({ type: 'image', url: '/a.jpg', alt: '', text: '<p>Daneben</p>' }), [])
  assert.deepEqual(fields({ type: 'image', url: '/a.jpg', alt: '', text: '<p>Daneben</p>', textPosition: 'left' }), ['text (rich)'])
})

test('blockTexts: Beschriftung der Links', () => {
  assert.deepEqual(fields({ type: 'social-links', links: [{ id: 'a', platform: 'custom', url: 'https://x', label: 'Forum' }, { id: 'b', platform: 'discord', url: 'https://y' }] }),
    ['links.0.label'])
})

test('blockTexts: Schaltflächen am Portrait nur mit dem Klickverhalten Hub', () => {
  const links = [{ id: 'a', platform: 'custom', url: 'https://x', label: 'Forum' }]
  assert.deepEqual(fields({ type: 'portrait', title: 'Alrik', text: '', clickAction: 'hub', links }), ['title', 'links.0.label'])
  assert.deepEqual(fields({ type: 'portrait', title: 'Alrik', text: '', clickAction: 'link', links }), ['title'])
})

test('portraitHubLinks: nur im Hub und nur Einträge mit Adresse', () => {
  const links = [{ id: 'a', platform: 'discord', url: 'https://x' }, { id: 'b', platform: 'email', url: '  ' }]
  const portrait = { id: 'p', type: 'portrait', clickable: false, link: '/team', links }
  assert.deepEqual(portraitHubLinks({ ...portrait, clickAction: 'hub' }).map(l => l.id), ['a'])
  assert.deepEqual(portraitHubLinks({ ...portrait, clickAction: 'link' }), [])
  assert.deepEqual(portraitHubLinks({ ...portrait, clickAction: 'hub', links: undefined }), [])
  // Ältere Blöcke ohne clickAction: clickable entscheidet, ein Hub ist das nie
  assert.equal(resolveClickAction({ ...portrait, clickable: true }), 'link')
  assert.equal(resolveClickAction({ ...portrait, clickAction: 'hub', clickable: false }), 'hub')
})

test('pageTexts: derselbe Text nur beim ersten Vorkommen (eine Übersetzung)', () => {
  const texts = pageTexts([
    { type: 'richtext', heading: 'Termine', content: '<p>A</p>' },
    { type: 'centered-text', heading: 'Termine\r\n', text: '<p>B</p>' },
  ])
  assert.deepEqual(texts.map(list => list.map(t => t.field)), [['heading', 'content'], ['text']])
})

test('isBlankText und normalizeSource', () => {
  assert.equal(isBlankText('<p>&nbsp;</p>'), true)
  assert.equal(isBlankText('<p>x</p>'), false)
  assert.equal(normalizeSource(' a\r\nb '), 'a\nb')
})
