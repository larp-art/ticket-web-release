import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useConsent } from '../../context/ConsentContext'
import { securityContactHref, useLegal, type LegalPageRef } from '../../hooks/useLegal'
import { localize } from '../../utils/localize'
import { useContentText } from '../../i18n/content'

// Öffentliche Übersicht „Rechtliches“: Impressum, Datenschutz, Teilnahmebedingungen, Cookie-Einstellungen und die Meldestelle
// für Sicherheitslücken an einem Ort. Impressum und Datenschutz stehen trotzdem einzeln im Footer (mit einem Klick erreichbar).
export default function LegalPage() {
  const { t, i18n } = useTranslation()
  useContentText() // neu zeichnen, sobald Inhaltsübersetzungen eintreffen (localize fragt sie an)
  const { data: legal, isLoading } = useLegal()
  const { consent, reset } = useConsent()

  const title = (p: LegalPageRef) => localize(i18n.language, p.title, p.titleEn) || p.title
  const entries: { key: string; label: string; page: LegalPageRef | null | undefined }[] = [
    { key: 'imprint', label: t('public.legal.imprint'), page: legal?.imprint },
    { key: 'privacy', label: t('public.legal.privacy'), page: legal?.privacy },
    { key: 'terms', label: t('public.legal.terms'), page: legal?.terms },
  ]

  // War Analytics schon erlaubt, ist das Skript geladen: nach dem Zurücksetzen neu laden, damit es wirklich weg ist
  function changeCookies() {
    const wasAccepted = consent === 'accepted'
    reset()
    if (wasAccepted) window.location.reload()
  }

  const cardCls = 'rounded-lg border border-border bg-surface p-5'

  return (
    <div className="w-full max-w-[800px] mx-auto px-4 py-10" data-legal-page>
      <h1 className="font-heading text-[length:min(7.8vw,2rem)] pb-3 border-b-2 border-red mb-8 text-content">{t('public.legal.title')}</h1>
      {isLoading && <p className="text-muted">{t('public.loading')}</p>}

      <div className="flex flex-col gap-4">
        <div className={cardCls}>
          <ul className="list-none m-0 p-0 flex flex-col gap-3">
            {entries.filter(e => e.page || e.key !== 'terms').map(e => (
              <li key={e.key} className="flex flex-wrap items-baseline justify-between gap-2" data-legal-entry={e.key}>
                <span className="font-semibold text-content">{e.label}</span>
                {e.page
                  ? <Link to={`/${e.page.slug}`} className="text-red underline">{title(e.page)}</Link>
                  : <span className="text-muted text-sm">{t('public.legal.notAvailable')}</span>}
              </li>
            ))}
          </ul>
        </div>

        <div className={cardCls} data-legal-cookies>
          <h2 className="text-[1.05rem] font-semibold text-content mt-0 mb-1">{t('public.legal.cookiesTitle')}</h2>
          <p className="text-sm text-muted mt-0 mb-3">
            {consent === 'accepted' ? t('public.legal.cookiesAccepted')
              : consent === 'rejected' ? t('public.legal.cookiesRejected')
              : t('public.legal.cookiesOpen')}
          </p>
          <button type="button" onClick={changeCookies} disabled={consent === null}
            className="px-4 py-2 rounded border border-border bg-surface2 text-content text-sm cursor-pointer disabled:opacity-50 disabled:cursor-default">
            {t('public.legal.cookiesChange')}
          </button>
        </div>

        {legal?.securityContact && (
          <div className={cardCls} data-legal-security>
            <h2 className="text-[1.05rem] font-semibold text-content mt-0 mb-1">{t('public.legal.securityTitle')}</h2>
            <p className="text-sm text-muted mt-0 mb-2">{t('public.legal.securityText')}</p>
            <a href={securityContactHref(legal.securityContact)} className="text-red underline break-all"
              {...(legal.securityContact.includes('://') ? { target: '_blank', rel: 'noopener noreferrer' } : {})}>
              {legal.securityContact}
            </a>
          </div>
        )}
      </div>
    </div>
  )
}
