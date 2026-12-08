import { useState } from 'react'
import { useSearchParams, useNavigate, Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { bodyErrorText } from '../../utils/errorText'

export default function ResetPasswordPage() {
  const { t, i18n } = useTranslation()
  const [searchParams] = useSearchParams()
  const email = searchParams.get('email') ?? ''
  const token = searchParams.get('token') ?? ''

  const [newPassword, setNewPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)
  const navigate = useNavigate()

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (newPassword !== confirm) {
      setError(t('auth.resetPassword.mismatch'))
      return
    }
    setLoading(true)
    setError(null)

    try {
      const res = await fetch('/api/auth/reset-password', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Language': i18n.language },
        body: JSON.stringify({ email, token, newPassword }),
      })

      if (res.ok) {
        navigate('/login')
      } else if (res.status === 429) {
        setError(t('auth.login.tooManyAttempts'))
      } else if (res.status >= 500) {
        setError(t('auth.resetPassword.unavailable'))
      } else {
        // Auch ohne lesbare Antwort (leer, HTML eines Proxys) eine Meldung
        const data = await res.json().catch(() => null)
        setError(bodyErrorText(data) ?? bodyErrorText({ error: data?.errors?.[0] }) ?? t('auth.resetPassword.failed'))
      }
    } catch {
      setError(t('auth.resetPassword.unavailable'))   // keine Verbindung
    } finally {
      setLoading(false)
    }
  }

  if (!email || !token) {
    return (
      <div className="min-h-[80vh] flex items-center justify-center bg-bg">
        <div className="bg-surface p-8 rounded-lg w-[360px] border border-border text-content">
          {t('auth.resetPassword.invalidLink')}{' '}
          <Link to="/forgot-password" className="text-red">{t('auth.resetPassword.requestNew')}</Link>
        </div>
      </div>
    )
  }

  return (
    <div className="min-h-[80vh] flex items-center justify-center bg-bg">
      <form onSubmit={handleSubmit}
        className="bg-surface p-8 rounded-lg w-[360px] border border-border"
        style={{ boxShadow: '0 2px 16px rgba(0,0,0,0.08)' }}>
        <h1 className="font-heading mb-6 text-[1.5rem] text-content">{t('auth.resetPassword.title')}</h1>

        {error && <div className="text-red mb-4 text-sm">{error}</div>}

        <label className="block mb-4">
          <span className="text-[0.85rem] text-muted">{t('auth.resetPassword.newPassword')}</span>
          <input type="password" value={newPassword} onChange={e => setNewPassword(e.target.value)}
            required className="block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base" />
        </label>

        <label className="block mb-6">
          <span className="text-[0.85rem] text-muted">{t('auth.resetPassword.confirmPassword')}</span>
          <input type="password" value={confirm} onChange={e => setConfirm(e.target.value)}
            required className="block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base" />
        </label>

        <button type="submit" disabled={loading}
          className="w-full py-3 bg-red text-white border-0 rounded text-base font-semibold font-heading cursor-pointer">
          {loading ? t('auth.resetPassword.submitting') : t('auth.resetPassword.submit')}
        </button>

        <p className="text-center mt-4 text-muted text-sm">
          <Link to="/login" className="text-red">{t('auth.resetPassword.backToLogin')}</Link>
        </p>
      </form>
    </div>
  )
}
