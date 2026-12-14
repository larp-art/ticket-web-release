import { useTranslation } from 'react-i18next'
import { useConsent } from '../context/ConsentContext'
import { privacyHref, useLegal } from '../hooks/useLegal'

export default function CookieBanner() {
  const { t } = useTranslation()
  const { consent, accept, reject } = useConsent()
  // Zugeordnete Datenschutzseite (Einstellungen → Rechtliches), sonst /datenschutz
  const { data: legal } = useLegal()

  if (consent !== null) return null

  return (
    <div className="fixed bottom-0 left-0 right-0 z-9000 bg-[#111] border-t border-t-[#2a2a2a] py-5 px-8 max-md:py-4 max-md:px-4 flex items-center justify-between flex-wrap gap-4 shadow-[0_-4px_24px_rgba(0,0,0,0.5)]">
      <div className="flex-1 min-w-[min(260px,100%)]">
        <p className="m-0 text-[length:0.9rem] text-[#ccc] leading-[1.6]">
          {t('public.cookieBanner.text')}{' '}
          <a href={privacyHref(legal)} className="text-white underline">
            {t('public.cookieBanner.privacyPolicy')}
          </a>
        </p>
      </div>
      <div className="flex gap-3 shrink-0 flex-wrap max-md:w-full max-md:shrink">
        <button onClick={reject} className="py-[0.55rem] px-5 bg-transparent border border-[#444] rounded-[5px] text-[#aaa] cursor-pointer text-[length:0.9rem] whitespace-nowrap max-md:flex-1">
          {t('public.cookieBanner.onlyNecessary')}
        </button>
        <button onClick={accept} className="py-[0.55rem] px-5 bg-[color:var(--color-red)] border-none rounded-[5px] text-white cursor-pointer text-[length:0.9rem] font-bold whitespace-nowrap max-md:flex-1">
          {t('public.cookieBanner.acceptAll')}
        </button>
      </div>
    </div>
  )
}
