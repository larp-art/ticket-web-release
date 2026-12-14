import { useTranslation } from 'react-i18next'

export default function MaintenanceBanner() {
  const { t } = useTranslation()
  return (
    <div
      className="text-center text-sm px-4 py-2 bg-[#3a2800] text-[#ffcc66] border-b border-b-[#5a4000]">
      ⚠ {t('maintenance.bannerText')}
    </div>
  )
}
