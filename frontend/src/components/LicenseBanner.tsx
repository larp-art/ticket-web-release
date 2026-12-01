import { useTranslation } from 'react-i18next'
import { useLicenseStatus } from '../hooks/useLicenseStatus'

// Auf jeder öffentlichen Seite, solange die Instanz nicht lizenziert ist (kein Schlüssel, Lizenz abgelaufen oder gesperrt,
// Lizenzserver länger als 14 Tage nicht erreichbar). Nicht wegklickbar, aber keine Sperre: alles funktioniert weiter.
// "Prüfung gestört" zeigt hier nichts — dafür gibt es die Kachel im Admin-Dashboard.
export default function LicenseBanner() {
  const { t } = useTranslation()
  const state = useLicenseStatus()
  if (state !== 'notLicensed') return null
  return (
    <div role="status" data-license-banner className="text-center text-sm px-4 py-2"
      style={{ background: '#8b1a1a', color: '#ffffff' }}>
      {t('license.notLicensedBanner')}{' '}
      <a href="https://larp-art.eu" target="_blank" rel="noopener noreferrer" style={{ color: '#ffffff', textDecoration: 'underline' }}>
        {t('license.learnMore')}
      </a>
    </div>
  )
}
