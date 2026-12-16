// Pflichtfelder des Anmeldeformulars, Gegenstück zu RegistrationFormRules im Server.
// Vorname, Nachname, E-Mail, Geburtsdatum, Ticketart und AGB sind immer Pflicht.
export const DEFAULT_REQUIRED_FIELDS = ['address']

// Pflichtfelder, wie sie im Formular gelten. Verlangt der Betreiber die Einwilligung für Gesundheitsdaten, ist das Hinweisfeld
// (importantInfo) nie Pflicht: Wer es ausfüllen muss, muss auch einwilligen, und das wäre nicht freiwillig. Der Server hält es
// genauso (RegistrationFormRules.FirstMissing).
export function effectiveRequiredFields(json: string | null | undefined, healthConsent: boolean): string[] {
  const fields = parseRequiredFields(json)
  return healthConsent ? fields.filter(key => key !== 'importantInfo') : fields
}

export function parseRequiredFields(json: string | null | undefined): string[] {
  if (!json) return DEFAULT_REQUIRED_FIELDS
  try {
    const parsed = JSON.parse(json)
    return Array.isArray(parsed) ? parsed : DEFAULT_REQUIRED_FIELDS
  } catch {
    return DEFAULT_REQUIRED_FIELDS
  }
}
