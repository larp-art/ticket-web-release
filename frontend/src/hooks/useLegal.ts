import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'

// Rechtliches (LegalController): zugeordnete, veröffentlichte Seiten für Impressum, Datenschutz und Teilnahmebedingungen
// (ohne Zuordnung die Seiten mit Slug "impressum" bzw. "datenschutz") und die Meldestelle für Sicherheitslücken.
export interface LegalPageRef { id: string; slug: string; title: string; titleEn?: string | null }
export interface LegalPublic {
  imprint: LegalPageRef | null
  privacy: LegalPageRef | null
  terms: LegalPageRef | null
  securityContact: string | null
}

export function useLegal() {
  return useQuery({
    queryKey: ['legal'],
    queryFn: () => apiClient.get<LegalPublic>('/settings/legal').then(r => r.data),
    staleTime: 300_000,
  })
}

/** Adresse der Datenschutzerklärung: zugeordnete Seite, sonst die feste Adresse /datenschutz. */
export function privacyHref(legal?: LegalPublic) {
  return legal?.privacy ? `/${legal.privacy.slug}` : '/datenschutz'
}

/** Sicherheitskontakt als Link: E-Mail-Adresse als mailto:, sonst die Web-Adresse. */
export function securityContactHref(contact: string) {
  return contact.includes('@') && !contact.includes('://') ? `mailto:${contact}` : contact
}
