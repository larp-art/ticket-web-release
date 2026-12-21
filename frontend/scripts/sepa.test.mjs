// Tests für den SEPA-Zeichensatz (src/utils/sepa.ts), gleiche Fälle wie im Server (tests/LarpArt.Tests/SepaTests.cs).

import test from 'node:test'
import assert from 'node:assert/strict'

const { sepaClean, sepaCleanTemplate, sepaInvalidChars } = await import('../src/utils/sepa.ts')

test('sepaInvalidChars: jedes verbotene Zeichen einmal, Platzhalter auf Wunsch außen vor', () => {
  assert.deepEqual(sepaInvalidChars('{{veranstaltung}} – {{vorname}} {{nachname}} – {{code}} für Zoë € ✦', true), ['–', 'ü', 'ë', '€', '✦'])
  assert.deepEqual(sepaInvalidChars('Ticket #{{ticketnummer}}', true), ['#'])
  assert.deepEqual(sepaInvalidChars('Müller & Söhne'), ['ü', '&', 'ö'])
  assert.deepEqual(sepaInvalidChars("a/b-c?d:e(f).g,h'i+j\tk"), [])
  assert.deepEqual(sepaInvalidChars('Drache 🐉🐉'), ['🐉'])
  assert.deepEqual(sepaInvalidChars('{{vorname}}'), ['{', '}'])
})

test('sepaClean: umschreiben, ersetzen, Rest weg', () => {
  assert.equal(sepaClean('Müller & Söhne – Test'), 'Mueller + Soehne - Test')
  assert.equal(sepaClean('Café Émile – Ticket #12'), 'Cafe Emile - Ticket 12')
  assert.equal(sepaClean('„Drachenfest“ 2027: Anna’s Ticket (Zelt_3)'), "'Drachenfest' 2027: Anna's Ticket (Zelt-3)")
  assert.equal(sepaClean('Max@Muster; 50% ✦ 🐉 €'), 'Max Muster 50')
  assert.equal(sepaClean('Łódź Øresund Æsir STRAẞE Weiß'), 'Lodz Oresund Aesir STRASSE Weiss')
})

test('sepaCleanTemplate: Platzhalter bleiben stehen', () => {
  assert.equal(sepaCleanTemplate('{{veranstaltung}} – {{vorname}} {{nachname}} – {{code}} für Zoë € ✦'),
    '{{veranstaltung}} - {{vorname}} {{nachname}} - {{code}} fuer Zoe')
  assert.equal(sepaCleanTemplate('Ticket #{{ticketnummer}}'), 'Ticket {{ticketnummer}}')
  assert.equal(sepaCleanTemplate('{{vorname}}{{nachname}}'), '{{vorname}}{{nachname}}')
})
