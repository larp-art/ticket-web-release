// Pflichtfelder des Anmeldeformulars: mit Einwilligung für Gesundheitsdaten ist das Hinweisfeld nie Pflicht.
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { effectiveRequiredFields, parseRequiredFields, DEFAULT_REQUIRED_FIELDS } from '../src/utils/registrationFormRules.ts'

test('ohne Einstellung ist nur die Adresse Pflicht', () => {
  assert.deepEqual(parseRequiredFields(null), DEFAULT_REQUIRED_FIELDS)
  assert.deepEqual(parseRequiredFields('kaputt'), DEFAULT_REQUIRED_FIELDS)
  assert.deepEqual(effectiveRequiredFields(null, true), DEFAULT_REQUIRED_FIELDS)
})

test('ohne Einwilligung bleibt das Hinweisfeld Pflicht, wenn die Veranstaltung es so will', () => {
  assert.deepEqual(effectiveRequiredFields('["address","importantInfo","characterName"]', false), ['address', 'importantInfo', 'characterName'])
})

test('mit Einwilligung ist das Hinweisfeld nie Pflicht, die übrigen Felder bleiben', () => {
  assert.deepEqual(effectiveRequiredFields('["address","importantInfo","characterName"]', true), ['address', 'characterName'])
})
