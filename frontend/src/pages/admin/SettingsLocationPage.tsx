import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import LocationHubsSection from './LocationHubsSection'

// Einstellungen → Locations: nur noch die Location-Hubs (Standard larp-locations.eu). Einen Austausch zwischen Ticket-Instanzen
// gibt es nicht mehr; Locations werden über Hubs gepusht und gezogen.
export default function SettingsLocationPage() {
  const { t } = useTranslation()
  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.locationCategory')}</h1>
      <LocationHubsSection />
    </div>
  )
}
