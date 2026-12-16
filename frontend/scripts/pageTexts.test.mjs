// Tests für die Texte einer Seite aus Blöcken (Übersetzer im Seiten-Editor, Anzeige): npm test.

import test from 'node:test'
import assert from 'node:assert/strict'

const { blockTexts, pageTexts, isBlankText, normalizeSource } = await import('../src/utils/pageTexts.ts')
const { imageGalleryOf, portraitHubLinks, resolveClickAction } = await import('../src/types/blocks.ts')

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

test('blockTexts: Galerie mit Alt-Text und Bildunterschrift je Bild, Unterschriften nur wenn eingeschaltet', () => {
  const gallery = {
    type: 'image-gallery', heading: 'Rückblick', display: 'carousel', showCaptions: true,
    images: [{ url: '/a.jpg', alt: 'Burg', caption: 'Die Burg' }, { url: '/b.jpg', alt: '', caption: 'Das Tor' }, { url: '/c.jpg' }],
  }
  assert.deepEqual(fields(gallery), ['heading', 'images.0.caption', 'images.0.alt', 'images.1.caption'])
  assert.deepEqual(fields({ ...gallery, showCaptions: false }), ['heading', 'images.0.alt'])
})

test('imageGalleryOf: Fehlendes und Unlesbares fällt auf die Vorgaben', () => {
  assert.deepEqual(imageGalleryOf({}), {
    images: [], display: 'tiles', columns: 4, format: 'square', lightbox: true, showCaptions: true, autoplaySeconds: 0,
  })
  const broken = imageGalleryOf({
    images: [{ url: '/a.jpg', alt: 5 }, null, 'x', { url: '  ' }, { alt: 'ohne Adresse' }, { url: '/b.jpg', caption: 'B' }],
    display: 'slider', columns: 7, format: 'wide', lightbox: 'ja', showCaptions: null, autoplaySeconds: '5',
  })
  assert.deepEqual(broken, {
    images: [{ url: '/a.jpg', alt: '', caption: '' }, { url: '/b.jpg', alt: '', caption: 'B' }],
    display: 'tiles', columns: 4, format: 'square', lightbox: true, showCaptions: true, autoplaySeconds: 0,
  })
  assert.equal(imageGalleryOf({ images: 'kaputt' }).images.length, 0)
})

test('imageGalleryOf: gültige Werte bleiben, Autoplay 2–30 Sekunden, höchstens 60 Bilder', () => {
  const gallery = imageGalleryOf({
    images: Array.from({ length: 70 }, (_, i) => ({ url: `/${i}.jpg` })),
    display: 'carousel', columns: 6, format: 'original', lightbox: false, showCaptions: false, autoplaySeconds: 5,
  })
  assert.equal(gallery.images.length, 60)
  assert.equal(gallery.images[59].url, '/59.jpg')
  assert.deepEqual({ ...gallery, images: [] }, {
    images: [], display: 'carousel', columns: 6, format: 'original', lightbox: false, showCaptions: false, autoplaySeconds: 5,
  })
  assert.equal(imageGalleryOf({ autoplaySeconds: 1 }).autoplaySeconds, 2)
  assert.equal(imageGalleryOf({ autoplaySeconds: 99 }).autoplaySeconds, 30)
  assert.equal(imageGalleryOf({ autoplaySeconds: 4.6 }).autoplaySeconds, 5)
  assert.equal(imageGalleryOf({ autoplaySeconds: -3 }).autoplaySeconds, 0)
  assert.equal(imageGalleryOf({ autoplaySeconds: NaN }).autoplaySeconds, 0)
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
