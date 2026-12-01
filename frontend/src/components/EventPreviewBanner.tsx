import { useTranslation } from 'react-i18next'

// Nicht veröffentlichte Veranstaltungen liefert der Server nur an Personen mit Bearbeiten-Recht aus.
export default function EventPreviewBanner() {
  const { t } = useTranslation()
  return (
    <div role="status" style={{
      background: '#fff3cd', color: '#664d03', border: '1px solid #ffda6a', borderRadius: 6,
      padding: '0.6rem 1rem', marginBottom: '1rem', fontSize: '0.9rem', fontWeight: 600,
    }}>
      {t('public.event.previewBanner')}
    </div>
  )
}
