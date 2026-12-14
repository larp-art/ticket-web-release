import { useTranslation } from 'react-i18next'

export default function MaintenancePage() {
  const { t } = useTranslation()
  return (
    <div className="min-h-screen flex items-center justify-center bg-bg px-6">
      <div className="max-w-md text-center">
        <div className="text-5xl mb-4">🛠️</div>
        <h1 className="font-heading text-2xl mb-3 text-content">{t('maintenance.title')}</h1>
        <p className="text-muted leading-relaxed">{t('maintenance.body')}</p>
      </div>
    </div>
  )
}
