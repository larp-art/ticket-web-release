import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'

export default function ForgotPasswordPage() {
  const { t, i18n } = useTranslation()
  const [email, setEmail] = useState('')
  const [sent, setSent] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setLoading(true)
    setError(null)
    try {
      const res = await fetch('/api/auth/forgot-password', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Language': i18n.language },
        body: JSON.stringify({ email }),
      })
      if (res.ok) setSent(true)
      else setError(t(res.status === 429 ? 'auth.forgotPassword.tooManyAttempts' : 'auth.forgotPassword.failed'))
    } catch {
      setError(t('auth.forgotPassword.failed'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="min-h-[80vh] flex items-center justify-center bg-bg">
      <div className="bg-surface p-8 rounded-lg w-[360px] border border-border"
        style={{ boxShadow: '0 2px 16px rgba(0,0,0,0.08)' }}>
        <h1 className="font-heading mb-6 text-[1.5rem] text-content">{t('auth.forgotPassword.title')}</h1>

        {sent ? (
          <p className="text-content text-sm">
            {t('auth.forgotPassword.sent')}
          </p>
        ) : (
          <form onSubmit={handleSubmit}>
            {error && <div className="text-red mb-4 text-sm">{error}</div>}

            <label className="block mb-6">
              <span className="text-[0.85rem] text-muted">{t('auth.forgotPassword.email')}</span>
              <input type="email" value={email} onChange={e => setEmail(e.target.value)}
                required className="block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base" />
            </label>

            <button type="submit" disabled={loading}
              className="w-full py-3 bg-red text-white border-0 rounded text-base font-semibold font-heading cursor-pointer">
              {loading ? t('auth.forgotPassword.submitting') : t('auth.forgotPassword.submit')}
            </button>
          </form>
        )}

        <p className="text-center mt-4 text-muted text-sm">
          <Link to="/login" className="text-red">{t('auth.forgotPassword.backToLogin')}</Link>
        </p>
      </div>
    </div>
  )
}
