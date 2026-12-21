import { useState } from 'react'
import { useSearchParams, Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../context/AuthContext'
import { bodyErrorText } from '../../utils/errorText'

// Zweiter Schritt der E-Mail-Änderung (Link aus der Mail an die neue Adresse, siehe
// AuthController.ConfirmEmailChange). Bestätigt erst per Klick, nicht schon beim Laden — sonst würden
// Link-Vorschauen von Mailprogrammen/Virenscannern die Änderung auslösen.
export default function ConfirmEmailChangePage() {
  const { t, i18n } = useTranslation()
  const { logout } = useAuth()
  const [searchParams] = useSearchParams()
  const userId = searchParams.get('userId') ?? ''
  const email = searchParams.get('email') ?? ''
  const token = searchParams.get('token') ?? ''

  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState(false)
  const [loading, setLoading] = useState(false)

  async function handleConfirm() {
    setLoading(true)
    setError(null)

    const res = await fetch('/api/auth/confirm-email-change', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Language': i18n.language },
      body: JSON.stringify({ userId, email, token }),
    })

    if (res.ok) {
      // Der SecurityStamp wurde rotiert, das gespeicherte Token ist damit ungültig.
      logout()
      setDone(true)
    } else {
      const data = await res.json().catch(() => ({}))
      setError(bodyErrorText(data) ?? data.errors?.[0] ?? t('auth.confirmEmailChange.failed'))
    }
    setLoading(false)
  }

  if (!userId || !email || !token) {
    return (
      <div className="min-h-[80vh] flex items-center justify-center bg-bg">
        <div className="bg-surface p-8 rounded-lg w-[360px] border border-border text-content">
          {t('auth.confirmEmailChange.invalidLink')}
        </div>
      </div>
    )
  }

  return (
    <div className="min-h-[80vh] flex items-center justify-center bg-bg">
      <div className="bg-surface p-8 rounded-lg w-[360px] border border-border shadow-[0_2px_16px_rgba(0,0,0,0.08)]"
>
        <h1 className="font-heading mb-6 text-[1.5rem] text-content">{t('auth.confirmEmailChange.title')}</h1>

        {done ? (
          <>
            <p className="text-content mb-6">{t('auth.confirmEmailChange.done')}</p>
            <Link to="/login" className="text-red">{t('auth.confirmEmailChange.toLogin')}</Link>
          </>
        ) : (
          <>
            {error && <div className="text-red mb-4 text-sm">{error}</div>}
            <p className="text-content mb-6">
              {t('auth.confirmEmailChange.intro')} <strong className="break-all">{email}</strong>
            </p>
            <button type="button" onClick={handleConfirm} disabled={loading}
              className="w-full py-3 bg-red text-white border-0 rounded text-base font-semibold font-heading cursor-pointer">
              {loading ? t('auth.confirmEmailChange.submitting') : t('auth.confirmEmailChange.submit')}
            </button>
          </>
        )}
      </div>
    </div>
  )
}
