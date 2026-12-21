import { useTranslation } from 'react-i18next'
import BackToDashboard from '../../components/admin/BackToDashboard'
import { SettingsTile, type SettingsTileData } from './settingsShared'

const CATEGORY_TILES: SettingsTileData[] = [
  { to: '/admin/settings/website', icon: 'language', titleKey: 'admin.settings.website', descKey: 'admin.settings.websiteDesc' },
  { to: '/admin/settings/legal', icon: 'gavel', titleKey: 'admin.settings.legal', descKey: 'admin.settings.legalDesc' },
  { to: '/admin/settings/languages', icon: 'translate', titleKey: 'admin.settings.languages', descKey: 'admin.settings.languagesDesc' },
  { to: '/admin/settings/design', icon: 'palette', titleKey: 'admin.settings.design', descKey: 'admin.settings.designDesc' },
  { to: '/admin/settings/info-banners', icon: 'campaign', titleKey: 'admin.settings.infoBanners', descKey: 'admin.settings.infoBannersDesc' },
  { to: '/admin/settings/color-schemes', icon: 'format_paint', titleKey: 'admin.settings.colorSchemes', descKey: 'admin.settings.colorSchemesDesc' },
  { to: '/admin/settings/stripe', icon: 'credit_card', titleKey: 'admin.settings.stripe', descKey: 'admin.settings.stripeDesc' },
  { to: '/admin/settings/storage', icon: 'cloud', titleKey: 'admin.settings.storage', descKey: 'admin.settings.storageDesc' },
  { to: '/admin/settings/admin', icon: 'settings', titleKey: 'admin.settings.adminArea', descKey: 'admin.settings.adminAreaDesc' },
  { to: '/admin/settings/events', icon: 'castle', titleKey: 'admin.settings.eventsCategory', descKey: 'admin.settings.eventsCategoryDesc' },
  { to: '/admin/settings/tickets', icon: 'confirmation_number', titleKey: 'admin.settings.ticketsCategory', descKey: 'admin.settings.ticketsCategoryDesc' },
  { to: '/admin/settings/users', icon: 'person', titleKey: 'admin.settings.usersCategory', descKey: 'admin.settings.usersCategoryDesc' },
  { to: '/admin/settings/location', icon: 'location_on', titleKey: 'admin.settings.locationCategory', descKey: 'admin.settings.locationCategoryDesc' },
  { to: '/admin/settings/license', icon: 'task_alt', titleKey: 'admin.settings.license', descKey: 'admin.settings.licenseDesc' },
  { to: '/admin/settings/telemetry', icon: 'monitoring', titleKey: 'admin.settings.telemetry', descKey: 'admin.settings.telemetryDesc' },
  { to: '/admin/addons', icon: 'extension', titleKey: 'admin.settings.addons', descKey: 'admin.settings.addonsDesc' },
]

export default function SettingsAdminPage() {
  const { t } = useTranslation()

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <BackToDashboard />
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.title')}</h1>

      <h2 className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-3">{t('admin.settings.configuration')}</h2>
      <div className="grid gap-4 grid-cols-[repeat(auto-fill,minmax(260px,1fr))]">
        {CATEGORY_TILES.map(tile => <SettingsTile key={tile.to} tile={tile} />)}
      </div>
    </div>
  )
}
