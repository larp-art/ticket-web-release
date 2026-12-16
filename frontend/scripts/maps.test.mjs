// Tests für die Kartendienste (src/utils/maps.ts): Links, eingebettete Karte, abgeschaltete Dienste.

import test from 'node:test'
import assert from 'node:assert/strict'

const { MAPS_OFF, mapEmbed, mapLink, mapLinks, osmEmbedUrl, googleEmbedUrl, pointOf } = await import('../src/utils/maps.ts')

const P = { lat: 51.1657, lng: 7.0845 }
const LEGACY = { google: true, openStreetMap: false, here: false, what3Words: true, embed: 'google', embedOnClick: false }
const ALL = { google: true, openStreetMap: true, here: true, what3Words: true, embed: 'osm', embedOnClick: true }

test('mapLink: jeder Dienst bekommt den Punkt in seiner Schreibweise', () => {
  assert.equal(mapLink('google', P), 'https://www.google.com/maps/search/?api=1&query=51.1657,7.0845')
  assert.equal(mapLink('osm', P), 'https://www.openstreetmap.org/?mlat=51.1657&mlon=7.0845#map=15/51.1657/7.0845')
  assert.equal(mapLink('here', P), 'https://share.here.com/l/51.1657,7.0845?z=15')
})

test('mapLink: Zahlen nie in Exponentialschreibweise und höchstens sechs Nachkommastellen', () => {
  assert.equal(mapLink('here', { lat: 0.00000012345, lng: -73.98765432109 }), 'https://share.here.com/l/0,-73.987654?z=15')
})

test('mapLinks: nur eingeschaltete Dienste, in fester Reihenfolge', () => {
  assert.deepEqual(mapLinks(ALL, P).map(l => l.name), ['Google Maps', 'OpenStreetMap', 'HERE WeGo'])
  assert.deepEqual(mapLinks(LEGACY, P).map(l => l.provider), ['google'])
  assert.deepEqual(mapLinks({ ...ALL, google: false, openStreetMap: false }, P).map(l => l.provider), ['here'])
  assert.deepEqual(mapLinks(MAPS_OFF, P), [])
  assert.deepEqual(mapLinks(ALL, null), [])
})

test('pointOf: nur vollständige Koordinaten zählen', () => {
  assert.deepEqual(pointOf({ latitude: 51.1, longitude: 7 }), { lat: 51.1, lng: 7 })
  assert.equal(pointOf({ latitude: 51.1, longitude: null }), null)
  assert.equal(pointOf(null), null)
})

test('googleEmbedUrl: eingetragene Einbettung gewinnt, sonst Karte aus den Koordinaten', () => {
  assert.equal(googleEmbedUrl('<iframe src="https://www.google.com/maps/embed?pb=x" width="600"></iframe>', P), 'https://www.google.com/maps/embed?pb=x')
  assert.equal(googleEmbedUrl('https://www.google.com/maps/embed?pb=y', P), 'https://www.google.com/maps/embed?pb=y')
  assert.equal(googleEmbedUrl('', P), 'https://www.google.com/maps?q=51.1657,7.0845&z=14&output=embed')
  assert.equal(googleEmbedUrl('javascript:alert(1)', null), null)
  assert.equal(googleEmbedUrl(null, null), null)
})

test('osmEmbedUrl: Ausschnitt um den Punkt (West, Süd, Ost, Nord) mit Markierung', () => {
  const url = new URL(osmEmbedUrl(P))
  assert.equal(url.origin + url.pathname, 'https://www.openstreetmap.org/export/embed.html')
  const [west, south, east, north] = url.searchParams.get('bbox').split(',').map(Number)
  assert.ok(west < P.lng && P.lng < east && south < P.lat && P.lat < north)
  assert.equal(url.searchParams.get('marker'), '51.1657,7.0845')
})

test('mapEmbed: die gewählte Karte, aber nur von einem eingeschalteten Dienst', () => {
  const loc = { googleMapsUrl: 'https://www.google.com/maps/embed?pb=x', latitude: P.lat, longitude: P.lng }
  assert.deepEqual(mapEmbed(LEGACY, loc), { provider: 'google', url: 'https://www.google.com/maps/embed?pb=x' })
  assert.equal(mapEmbed(ALL, loc).provider, 'osm')
  assert.equal(mapEmbed({ ...ALL, embed: 'none' }, loc), null)
  assert.equal(mapEmbed({ ...LEGACY, google: false }, loc), null)            // Google abgewählt, Einbettung stand noch auf Google
  assert.equal(mapEmbed({ ...ALL, openStreetMap: false }, loc), null)
  assert.equal(mapEmbed(MAPS_OFF, loc), null)
})

test('mapEmbed: OpenStreetMap ohne Koordinaten zeigt nichts, Google ohne Angaben auch nicht', () => {
  assert.equal(mapEmbed(ALL, { googleMapsUrl: 'https://www.google.com/maps/embed?pb=x' }), null)
  assert.equal(mapEmbed(LEGACY, {}), null)
  assert.equal(mapEmbed(LEGACY, null), null)
})
