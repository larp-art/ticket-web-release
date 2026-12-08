import i18n, { type TFunction } from 'i18next'
import { translateContent } from '../i18n/content'

/**
 * Anzeigename einer Rolle: Eingebaute Rollen (Admin, Kassenwart, Ticketverwaltung …) sind übersetzbar (admin.roleNames.<Name>),
 * selbst angelegte erscheinen mit ihrem Namen bzw. dessen Inhaltsübersetzung (Listen rufen dafür einmal useContentText()
 * auf, damit sie neu zeichnen, sobald die Übersetzungen eintreffen). Gespeichert und an den Server geschickt wird immer der unveränderte Name.
 */
export function roleLabel(name: string, t: TFunction): string {
  // Punkt und Doppelpunkt trennen bei i18next Schlüssel – solche Namen sind nie eingebaut
  if (/[.:]/.test(name)) return translateContent(name)
  const key = `admin.roleNames.${name}`
  return i18n.exists(key) ? t(key, { defaultValue: name }) : translateContent(name)
}
