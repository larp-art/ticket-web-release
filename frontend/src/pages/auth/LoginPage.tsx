import { useState } from 'react'
import { useNavigate, Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAuth, type LoginDone, type LoginTwoFactor } from '../../context/AuthContext'
import { apiClient } from '../../api/client'

// ?next=/pfad: nach dem Login dorthin zurück, z. B. ins Anmeldeformular (Rabatt nur mit Konto) oder in eine
// Addon-Oberfläche unter /api/<addon>/app/, die bei fehlendem Login hierher schickt.
// Nur Pfade dieser Seite — "//host" oder "/\host" wären fremde Ziele.
const safeNext = (next: string | null) => (next && /^\/(?![/\\])/.test(next) ? next : null)

const inputCls = 'block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base'
const buttonCls = 'w-full py-3 bg-red text-white border-0 rounded text-base font-semibold font-heading cursor-pointer disabled:opacity-70'

type ErrorResponse = { response?: { status?: number; data?: { code?: string } } }

export default function LoginPage() {
  const { t } = useTranslation()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)
  // Zweiter Schritt der Anmeldung (Zwei-Faktor): Code aus der App, der Mail oder ein Wiederherstellungscode.
  const [step, setStep] = useState<LoginTwoFactor | null>(null)
  const [code, setCode] = useState('')
  const [remember, setRemember] = useState(false)
  const [resent, setResent] = useState(false)
  const navigate = useNavigate()
  const next = safeNext(useSearchParams()[0].get('next'))
  const { login, completeTwoFactor } = useAuth()

  function proceed(result: LoginDone) {
    if (result.requiresPasswordChange) navigate('/change-password')
    else if (result.requiresTwoFactorSetup) navigate('/mein-konto/zwei-faktor')
    // Nur noch wenige Wiederherstellungscodes: auf die Seite, wo man neue erzeugt.
    else if (result.recoveryCodesLeft != null && result.recoveryCodesLeft <= 3)
      navigate('/mein-konto/zwei-faktor', { state: { recoveryCodesLeft: result.recoveryCodesLeft } })
    // Addon-Oberflächen sind eigene Apps unter derselben Domain: volle Navigation, sonst im Router bleiben.
    else if (next?.startsWith('/api/')) window.location.assign(next)
    else navigate(next ?? '/')
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setLoading(true)
    setError(null)
    try {
      const result = await login(email, password)
      if (result.kind === 'twoFactor') {
        setStep(result)
        setCode('')
        setResent(false)
      } else proceed(result)
    } catch (err) {
      const status = (err as ErrorResponse).response?.status
      setError(t(status === 429 ? 'auth.login.tooManyAttempts' : 'auth.login.wrongCredentials'))
    } finally {
      setLoading(false)
    }
  }

  async function handleCode(e: React.FormEvent) {
    e.preventDefault()
    if (!step) return
    setLoading(true)
    setError(null)
    try {
      proceed(await completeTwoFactor(email, step.challenge, code, remember))
    } catch (err) {
      const resp = (err as ErrorResponse).response
      const c = resp?.data?.code
      if (resp?.status === 429) setError(t('auth.login.tooManyAttempts'))
      else if (c === 'wrongCode') setError(t('auth.twoFactor.wrongCode'))
      else {
        // Abgelaufen oder gesperrt: zurück zum ersten Schritt.
        setStep(null)
        setPassword('')
        setError(t(c === 'lockedOut' ? 'auth.twoFactor.lockedOut' : 'auth.twoFactor.expired'))
      }
    } finally {
      setLoading(false)
    }
  }

  async function resend() {
    if (!step) return
    setError(null)
    try {
      await apiClient.post('/auth/login/two-factor/resend', { challenge: step.challenge })
      setResent(true)
    } catch {
      setError(t('auth.twoFactor.resendFailed'))
    }
  }

  const card = 'bg-surface p-8 rounded-lg w-[360px] max-w-full border border-border'

  if (step) {
    return (
      <div className="min-h-[80vh] flex items-center justify-center bg-bg px-4">
        <form onSubmit={handleCode} className={card} style={{ boxShadow: '0 2px 16px rgba(0,0,0,0.08)' }}>
          <h1 className="font-heading mb-3 text-[1.5rem] text-content">{t('auth.twoFactor.title')}</h1>
          <p className="text-muted text-sm mb-5">
            {step.method === 'email' ? t('auth.twoFactor.hintEmail', { email: step.email ?? '' }) : t('auth.twoFactor.hintApp')}
          </p>

          {error && <div className="text-red mb-4 text-sm">{error}</div>}

          <label className="block mb-2">
            <span className="text-[0.85rem] text-muted">{t('auth.twoFactor.code')}</span>
            <input value={code} onChange={e => setCode(e.target.value)} required autoFocus
              autoComplete="one-time-code" maxLength={20} spellCheck={false} autoCapitalize="off"
              className={`${inputCls} tracking-[0.2em] text-center text-[1.2rem]`} />
          </label>
          <p className="text-muted text-[0.8rem] mb-4">{t('auth.twoFactor.recoveryHint')}</p>

          <label className="flex items-center gap-2 mb-6 text-sm text-content cursor-pointer">
            <input type="checkbox" checked={remember} onChange={e => setRemember(e.target.checked)} />
            {t('auth.twoFactor.remember')}
          </label>

          <button type="submit" disabled={loading} className={buttonCls}>
            {loading ? t('auth.login.submitting') : t('auth.twoFactor.submit')}
          </button>

          {step.method === 'email' && (
            <p className="text-center mt-4 text-sm">
              {resent
                ? <span className="text-muted">{t('auth.twoFactor.resent')}</span>
                : <button type="button" onClick={resend} className="text-red bg-transparent border-0 cursor-pointer p-0">{t('auth.twoFactor.resend')}</button>}
            </p>
          )}
          <p className="text-center mt-3 text-sm">
            <button type="button" onClick={() => { setStep(null); setError(null); setPassword('') }}
              className="text-muted bg-transparent border-0 cursor-pointer p-0">← {t('auth.twoFactor.back')}</button>
          </p>
        </form>
      </div>
    )
  }

  return (
    <div className="min-h-[80vh] flex items-center justify-center bg-bg px-4">
      <form onSubmit={handleSubmit} className={card} style={{ boxShadow: '0 2px 16px rgba(0,0,0,0.08)' }}>
        <h1 className="font-heading mb-6 text-[1.5rem] text-content">{t('auth.login.title')}</h1>

        {error && <div className="text-red mb-4 text-sm">{error}</div>}

        <label className="block mb-4">
          <span className="text-[0.85rem] text-muted">{t('auth.login.email')}</span>
          <input type="email" value={email} onChange={e => setEmail(e.target.value)}
            required autoComplete="username" className={inputCls} />
        </label>

        <label className="block mb-6">
          <span className="text-[0.85rem] text-muted">{t('auth.login.password')}</span>
          <input type="password" value={password} onChange={e => setPassword(e.target.value)}
            required autoComplete="current-password" className={inputCls} />
        </label>

        <button type="submit" disabled={loading} className={buttonCls}>
          {loading ? t('auth.login.submitting') : t('auth.login.submit')}
        </button>

        <p className="text-center mt-4 text-muted text-sm">
          <Link to="/forgot-password" className="text-red">{t('auth.login.forgotPassword')}</Link>
        </p>
        <p className="text-center mt-2 text-muted text-sm">
          {t('auth.login.noAccount')} <Link to="/register" className="text-red">{t('auth.login.register')}</Link>
        </p>
      </form>
    </div>
  )
}
