import { useState, useEffect } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { roleLabel } from '../../utils/roleLabel'
import { apiClient } from '../../api/client'
import ChangePasswordForm from '../../components/ChangePasswordForm'
import { useContentText } from '../../i18n/content'

interface MeUser {
  id: string
  email: string
  firstName: string
  lastName: string
  createdAt: string
  roles: string[]
}

const inputCls = "block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base"

export default function MeinKontoPage() {
  const { t } = useTranslation()
  useContentText() // neu zeichnen, sobald Übersetzungen eigener Rollennamen eintreffen
  const qc = useQueryClient()
  const { data: me, isLoading } = useQuery({
    queryKey: ['auth-me'],
    queryFn: () => apiClient.get<MeUser>('/auth/me').then(r => r.data),
  })
  const { data: twoFactor } = useQuery({
    queryKey: ['two-factor'],
    queryFn: () => apiClient.get<{ enabled: boolean; method: 'app' | 'email' | null; required: boolean }>('/auth/two-factor').then(r => r.data),
  })

  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [email, setEmail] = useState('')
  const [currentPassword, setCurrentPassword] = useState('')
  const [pendingEmail, setPendingEmail] = useState<string | null>(null)
  const [profileError, setProfileError] = useState<string | null>(null)
  const [profileSaved, setProfileSaved] = useState(false)
  const [savingProfile, setSavingProfile] = useState(false)

  const [pwSaved, setPwSaved] = useState(false)

  useEffect(() => {
    if (me) {
      setFirstName(me.firstName)
      setLastName(me.lastName)
      setEmail(me.email)
    }
  }, [me])

  async function handleProfileSubmit(e: React.FormEvent) {
    e.preventDefault()
    setSavingProfile(true)
    setProfileError(null)
    setProfileSaved(false)
    try {
      // Neue E-Mail-Adresse: Server verlangt das aktuelle Passwort und schickt einen Bestätigungslink an die
      // neue Adresse — geändert wird sie erst nach dem Klick darauf (AuthController.ConfirmEmailChange).
      const res = await apiClient.put<{ token: string; pendingEmail?: string | null; mailFailed?: boolean }>('/auth/me',
        { firstName, lastName, email, currentPassword: emailChanged ? currentPassword : undefined })
      localStorage.setItem('auth_token', res.data.token)
      setPendingEmail(res.data.pendingEmail ?? null)
      if (res.data.pendingEmail && me) setEmail(me.email)
      // Bestätigungsmail ging nicht raus: Der Name ist gespeichert, die neue Adresse muss man noch einmal absenden
      if (res.data.mailFailed) {
        setProfileError(t('public.account.emailMailFailed'))
        return
      }
      setCurrentPassword('')
      setProfileSaved(true)
      await qc.invalidateQueries({ queryKey: ['auth-me'] })
      setTimeout(() => setProfileSaved(false), 3000)
    } catch (err: unknown) {
      const resp = (err as { response?: { status?: number; data?: { error?: string; errors?: string[] } } })?.response
      if (resp?.status === 409) {
        setProfileError(resp.data?.error ?? t('public.account.emailInUse'))
      } else {
        setProfileError(resp?.data?.errors?.join(' ') ?? resp?.data?.error ?? t('public.account.saveFailed'))
      }
    } finally {
      setSavingProfile(false)
    }
  }

  function handlePasswordSuccess(token: string) {
    localStorage.setItem('auth_token', token)
    setPwSaved(true)
    setTimeout(() => setPwSaved(false), 3000)
  }

  const emailChanged = !!me && email.trim().toLowerCase() !== me.email.toLowerCase()

  if (isLoading) return <div style={{ padding: '4rem 2rem', color: 'var(--muted)', textAlign: 'center' }}>{t('public.loading')}</div>
  if (!me) return <div style={{ padding: '4rem 2rem', color: 'var(--muted)', textAlign: 'center' }}>{t('public.account.notFound')}</div>

  return (
    <div className="max-w-[560px] mx-auto mt-16 px-6 pb-16">
      <Link to="/" className="text-muted text-sm">← {t('public.account.backToHome')}</Link>
      <h1 className="font-heading mt-3 mb-1" style={{ fontSize: 'clamp(1.6rem, 4vw, 2.2rem)' }}>
        {t('public.account.title')}
      </h1>
      <p className="text-muted mb-10">{t('public.account.subtitle')}</p>

      {/* ── Profildaten ── */}
      <div className="bg-surface rounded-[10px] p-6 border border-border mb-6">
        <h2 className="font-heading text-[1.05rem] mb-4">{t('public.account.profileTitle')}</h2>
        <form onSubmit={handleProfileSubmit}>
          {profileError && <div className="text-red mb-4 text-sm">{profileError}</div>}
          <div className="grid gap-4 mb-4" style={{ gridTemplateColumns: '1fr 1fr' }}>
            <label className="block">
              <span className="text-[0.85rem] text-muted">{t('public.account.firstName')}</span>
              <input value={firstName} onChange={e => setFirstName(e.target.value)} required className={inputCls} />
            </label>
            <label className="block">
              <span className="text-[0.85rem] text-muted">{t('public.account.lastName')}</span>
              <input value={lastName} onChange={e => setLastName(e.target.value)} required className={inputCls} />
            </label>
          </div>
          <label className="block mb-5">
            <span className="text-[0.85rem] text-muted">{t('public.account.email')}</span>
            <input type="email" value={email} onChange={e => setEmail(e.target.value)} required className={inputCls} />
          </label>
          {emailChanged && (
            <label className="block mb-5">
              <span className="text-[0.85rem] text-muted">{t('public.account.currentPassword')}</span>
              <input type="password" value={currentPassword} onChange={e => setCurrentPassword(e.target.value)}
                required autoComplete="current-password" className={inputCls} />
            </label>
          )}
          {pendingEmail && (
            <p className="text-[0.85rem] mb-4" style={{ color: '#3a9a3a' }}>
              {t('public.account.emailPending', { email: pendingEmail })}
            </p>
          )}
          <div className="flex items-center gap-3">
            <button type="submit" disabled={savingProfile}
              className="px-6 py-[0.6rem] bg-red text-white border-0 rounded text-sm font-semibold font-heading cursor-pointer disabled:opacity-70">
              {savingProfile ? t('public.account.saving') : t('public.account.save')}
            </button>
            {profileSaved && <span className="text-[0.85rem]" style={{ color: '#3a9a3a' }}>✓ {t('public.account.saved')}</span>}
          </div>
        </form>
      </div>

      {/* ── Passwort ── */}
      <div className="bg-surface rounded-[10px] p-6 border border-border mb-6">
        <h2 className="font-heading text-[1.05rem] mb-4">{t('public.account.passwordTitle')}</h2>
        <ChangePasswordForm onSuccess={handlePasswordSuccess} />
        {pwSaved && <p className="text-[0.85rem] mt-3" style={{ color: '#3a9a3a' }}>✓ {t('public.account.passwordChanged')}</p>}
      </div>

      {/* ── Zwei-Faktor-Anmeldung ── */}
      <div className="bg-surface rounded-[10px] p-6 border border-border mb-6">
        <h2 className="font-heading text-[1.05rem] mb-2">{t('public.twoFactor.title')}</h2>
        <p className="text-sm text-muted mb-4">
          {twoFactor?.enabled
            ? t('public.twoFactor.statusOn', { method: twoFactor.method === 'email' ? t('public.twoFactor.methodEmail') : t('public.twoFactor.methodApp') })
            : twoFactor?.required ? t('public.twoFactor.requiredBanner') : t('public.twoFactor.statusOff')}
        </p>
        <Link to="/mein-konto/zwei-faktor"
          className="inline-block px-5 py-[0.55rem] border border-border rounded text-sm text-content no-underline">
          {twoFactor?.enabled ? t('public.twoFactor.manage') : t('public.twoFactor.setUp')}
        </Link>
      </div>

      {/* ── Rollen (nur Anzeige) ── */}
      {me.roles.length > 0 && (
        <div className="bg-surface rounded-[10px] p-6 border border-border">
          <h2 className="font-heading text-[1.05rem] mb-3">{t('public.account.rolesTitle')}</h2>
          <div className="flex gap-2 flex-wrap">
            {me.roles.map(role => (
              <span key={role} className="text-[0.78rem] px-3 py-1 rounded-[12px]"
                style={{ background: 'rgba(180,30,30,0.1)', color: 'var(--red)' }}>
                {roleLabel(role, t)}
              </span>
            ))}
          </div>
        </div>
      )}
    </div>
  )
}
