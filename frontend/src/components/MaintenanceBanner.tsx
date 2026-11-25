import { useTranslation } from 'react-i18next'

export default function MaintenanceBanner() {
  const { t } = useTranslation()
  return (
    <div style={{ background: '#3a2800', color: '#ffcc66', borderBottom: '1px solid #5a4000' }}
      className="text-center text-sm px-4 py-2">
      ⚠ {t('maintenance.bannerText')}
    </div>
  )
}
