import { useTranslation } from 'react-i18next'

// Nicht veröffentlichte Veranstaltungen liefert der Server nur an Personen mit Bearbeiten-Recht aus.
export default function EventPreviewBanner() {
  const { t } = useTranslation()
  return (
    <div role="status" className="bg-[#fff3cd] text-[#664d03] border border-[#ffda6a] rounded-[6px] py-[0.6rem] px-4 mb-4 text-[length:0.9rem] font-semibold">
      {t('public.event.previewBanner')}
    </div>
  )
}
