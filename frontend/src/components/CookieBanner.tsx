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
    <div style={{
      position: 'fixed', bottom: 0, left: 0, right: 0, zIndex: 9000,
      background: '#111', borderTop: '1px solid #2a2a2a',
      padding: '1.25rem 2rem',
      display: 'flex', alignItems: 'center', justifyContent: 'space-between',
      flexWrap: 'wrap', gap: '1rem',
      boxShadow: '0 -4px 24px rgba(0,0,0,0.5)',
    }}>
      <div style={{ flex: 1, minWidth: 260 }}>
        <p style={{ margin: 0, fontSize: '0.9rem', color: '#ccc', lineHeight: 1.6 }}>
          {t('public.cookieBanner.text')}{' '}
          <a href={privacyHref(legal)} style={{ color: 'var(--red)', textDecoration: 'underline' }}>
            {t('public.cookieBanner.privacyPolicy')}
          </a>
        </p>
      </div>
      <div style={{ display: 'flex', gap: '0.75rem', flexShrink: 0 }}>
        <button onClick={reject} style={{
          padding: '0.55rem 1.25rem', background: 'transparent',
          border: '1px solid #444', borderRadius: 5,
          color: '#aaa', cursor: 'pointer', fontSize: '0.9rem',
        }}>
          {t('public.cookieBanner.onlyNecessary')}
        </button>
        <button onClick={accept} style={{
          padding: '0.55rem 1.25rem', background: 'var(--red)',
          border: 'none', borderRadius: 5,
          color: '#fff', cursor: 'pointer', fontSize: '0.9rem', fontWeight: 700,
        }}>
          {t('public.cookieBanner.acceptAll')}
        </button>
      </div>
    </div>
  )
}
