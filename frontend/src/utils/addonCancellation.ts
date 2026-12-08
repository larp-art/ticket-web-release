import type { TFunction } from 'i18next'
import { translateContent } from '../i18n/content'

// Storno-Art einer Zusatzbuchung (EventAdditionalBooking.CancellationMode im Backend)
export type AddonCancellationMode = 'Always' | 'AsTicket' | 'Never' | 'Special'

export const ADDON_CANCELLATION_MODES: AddonCancellationMode[] = ['Always', 'AsTicket', 'Never', 'Special']

/**
 * Hinweis für Teilnehmende (Anmeldung, "Meine Buchung"): wie sich die Zusatzbuchung stornieren lässt. Der selbst gepflegte
 * Freitext kommt aus den Inhaltsübersetzungen (die aufrufende Komponente nutzt useContentText() und zeichnet neu).
 */
export function addonCancellationText(t: TFunction, mode?: string | null, terms?: string | null): string {
  switch (mode) {
    case 'Always': return t('public.registration.addonCancelAlways')
    case 'Never': return t('public.registration.addonCancelNever')
    case 'Special': return terms?.trim()
      ? t('public.registration.addonCancelSpecial', { terms: translateContent(terms.trim()) })
      : t('public.registration.addonCancelSpecialNoText')
    default: return t('public.registration.addonCancelAsTicket')
  }
}
