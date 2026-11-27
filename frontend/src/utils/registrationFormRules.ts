// Pflichtfelder des Anmeldeformulars, Gegenstück zu RegistrationFormRules im Server.
// Vorname, Nachname, E-Mail, Geburtsdatum, Ticketart und AGB sind immer Pflicht.
export const DEFAULT_REQUIRED_FIELDS = ['address']

export function parseRequiredFields(json: string | null | undefined): string[] {
  if (!json) return DEFAULT_REQUIRED_FIELDS
  try {
    const parsed = JSON.parse(json)
    return Array.isArray(parsed) ? parsed : DEFAULT_REQUIRED_FIELDS
  } catch {
    return DEFAULT_REQUIRED_FIELDS
  }
}
