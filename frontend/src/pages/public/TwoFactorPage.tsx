import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useAuth } from '../../context/AuthContext'
import { uiLocale } from '../../utils/format'

interface TwoFactorStatus {
  enabled: boolean
  method: 'app' | 'email' | null
  required: boolean
  recoveryCodesLeft: number
  email: string
  devices: { id: string; label: string | null; createdAt: string; lastUsedAt: string; expiresAt: string }[]
}

interface AppSetup { secret: string; uri: string; qrSvg: string }

type Flow =
  | { kind: 'idle' }
  | { kind: 'password'; action: 'app' | 'email' | 'codes' | 'disable' }
  | { kind: 'app'; setup: AppSetup }
  | { kind: 'email'; email: string }
  | { kind: 'codes'; codes: string[] }

const inputCls = 'block w-full mt-1 px-[0.6rem] py-[0.6rem] bg-bg border border-border rounded text-content text-base'
const primaryBtn = 'px-5 py-[0.6rem] bg-red text-white border-0 rounded text-sm font-semibold font-heading cursor-pointer disabled:opacity-70'
const secondaryBtn = 'px-4 py-[0.55rem] bg-transparent border border-border rounded text-sm text-content cursor-pointer disabled:opacity-70'
const cardCls = 'bg-surface rounded-[10px] p-6 border border-border mb-6'

type ErrorResponse = { response?: { status?: number; data?: { code?: string } } }

/** Mein Konto → Zwei-Faktor-Anmeldung: einschalten (App oder Mail), Methode wechseln, Wiederherstellungscodes, gemerkte Geräte. */
export default function TwoFactorPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { applyToken, user } = useAuth()
  const location = useLocation()
  const fewCodesLeft = (location.state as { recoveryCodesLeft?: number } | null)?.recoveryCodesLeft

  const { data: status, isLoading } = useQuery({
    queryKey: ['two-factor'],
    queryFn: () => apiClient.get<TwoFactorStatus>('/auth/two-factor').then(r => r.data),
  })

  const [flow, setFlow] = useState<Flow>({ kind: 'idle' })
  const [password, setPassword] = useState('')
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  const reload = () => qc.invalidateQueries({ queryKey: ['two-factor'] })
  const reset = () => { setFlow({ kind: 'idle' }); setPassword(''); setCode(''); setError(null) }
  const fmt = (d: string) => new Date(d).toLocaleDateString(uiLocale(), { dateStyle: 'medium' })

  function errorText(err: unknown) {
    const resp = (err as ErrorResponse).response
    if (resp?.status === 429) return t('auth.login.tooManyAttempts')
    const c = resp?.data?.code
    if (c === 'wrongPassword') return t('public.twoFactor.wrongPassword')
    if (c === 'wrongCode') return t('public.twoFactor.wrongCode')
    if (c === 'required') return t('public.twoFactor.cannotDisable')
    if (c === 'mail_failed') return t('public.mailFailed')
    return t('public.twoFactor.failed')
  }

  async function run(fn: () => Promise<void>) {
    setBusy(true)
    setError(null)
    try { await fn() } catch (err) { setError(errorText(err)) } finally { setBusy(false) }
  }

  // Schritt nach dem Passwort: je nach Aktion Schlüssel holen, Mailcode schicken, Codes erneuern oder abschalten.
  const submitPassword = (action: 'app' | 'email' | 'codes' | 'disable') => run(async () => {
    const body = { currentPassword: password }
    if (action === 'app') {
      const r = await apiClient.post<AppSetup>('/auth/two-factor/app/start', body)
      setFlow({ kind: 'app', setup: r.data })
    } else if (action === 'email') {
      const r = await apiClient.post<{ email: string }>('/auth/two-factor/email/start', body)
      setFlow({ kind: 'email', email: r.data.email })
    } else if (action === 'codes') {
      const r = await apiClient.post<{ recoveryCodes: string[] }>('/auth/two-factor/recovery-codes', body)
      setFlow({ kind: 'codes', codes: r.data.recoveryCodes })
      await reload()
    } else {
      const r = await apiClient.post<{ token: string }>('/auth/two-factor/disable', body)
      applyToken(r.data.token)
      reset()
      setNotice(t('public.twoFactor.disabledNotice'))
      await reload()
    }
    setPassword('')
    setCode('')
  })

  const confirm = (kind: 'app' | 'email') => run(async () => {
    const r = await apiClient.post<{ token: string; recoveryCodes: string[] }>(`/auth/two-factor/${kind}/confirm`, { code })
    applyToken(r.data.token)
    setCode('')
    setFlow({ kind: 'codes', codes: r.data.recoveryCodes })
    setNotice(t('public.twoFactor.enabledNotice'))
    await reload()
  })

  async function forgetDevices(id?: string) {
    if (!confirmDialog(id ? t('public.twoFactor.forgetDeviceConfirm') : t('public.twoFactor.forgetAllConfirm'))) return
    await apiClient.delete(id ? `/auth/two-factor/devices/${id}` : '/auth/two-factor/devices')
    await reload()
  }

  function downloadCodes(codes: string[]) {
    const text = `${t('public.twoFactor.codesFileTitle', { site: window.location.host })}\n${user?.email ?? ''}\n\n${codes.join('\n')}\n`
    const url = URL.createObjectURL(new Blob([text], { type: 'text/plain;charset=utf-8' }))
    const a = document.createElement('a')
    a.href = url
    a.download = t('public.twoFactor.fileRecoveryCodes', { host: window.location.host })
    a.click()
    URL.revokeObjectURL(url)
  }

  if (isLoading) return <div className="py-16 text-center text-muted">{t('public.loading')}</div>
  if (!status) return <div className="py-16 text-center text-muted">{t('public.account.notFound')}</div>

  const methodName = status.method === 'email' ? t('public.twoFactor.methodEmail') : t('public.twoFactor.methodApp')

  return (
    <div className="max-w-[560px] mx-auto mt-16 px-4 sm:px-6 pb-16">
      <Link to="/mein-konto" className="text-muted text-sm">← {t('public.twoFactor.backToAccount')}</Link>
      <h1 className="font-heading mt-3 mb-1" style={{ fontSize: 'clamp(1.6rem, 4vw, 2.2rem)' }}>{t('public.twoFactor.title')}</h1>
      <p className="text-muted mb-8">{t('public.twoFactor.subtitle')}</p>

      {status.required && !status.enabled && (
        <div className="rounded-[10px] p-4 mb-6 text-sm border" style={{ borderColor: 'var(--red)', background: 'rgba(180,30,30,0.08)' }}>
          {t('public.twoFactor.requiredBanner')}
        </div>
      )}
      {fewCodesLeft != null && status.enabled && flow.kind !== 'codes' && (
        <div className="rounded-[10px] p-4 mb-6 text-sm border border-border" style={{ background: 'rgba(200,150,0,0.1)' }}>
          {t('public.twoFactor.fewCodesLeft', { count: fewCodesLeft })}
        </div>
      )}
      {notice && <p className="text-[0.9rem] mb-6" style={{ color: '#3a9a3a' }}>✓ {notice}</p>}

      {/* ── Wiederherstellungscodes anzeigen (nur direkt nach dem Erzeugen) ── */}
      {flow.kind === 'codes' && (
        <div className={cardCls}>
          <h2 className="font-heading text-[1.05rem] mb-2">{t('public.twoFactor.codesTitle')}</h2>
          <p className="text-sm text-muted mb-4">{t('public.twoFactor.codesHint')}</p>
          <ul className="grid gap-2 mb-4 list-none p-0 font-mono text-[0.95rem]" style={{ gridTemplateColumns: 'repeat(auto-fill, minmax(130px, 1fr))' }}>
            {flow.codes.map(c => <li key={c} className="px-2 py-1 rounded bg-bg border border-border text-center">{c}</li>)}
          </ul>
          <div className="flex flex-wrap gap-2">
            <button type="button" className={secondaryBtn} onClick={() => downloadCodes(flow.codes)}>{t('public.twoFactor.download')}</button>
            <button type="button" className={secondaryBtn} onClick={() => navigator.clipboard.writeText(flow.codes.join('\n')).catch(() => {})}>
              {t('public.twoFactor.copy')}
            </button>
            <button type="button" className={primaryBtn} onClick={reset}>{t('public.twoFactor.codesSaved')}</button>
          </div>
        </div>
      )}

      {/* ── Status und Aktionen ── */}
      {flow.kind !== 'codes' && (
        <div className={cardCls}>
          <h2 className="font-heading text-[1.05rem] mb-2">{t('public.twoFactor.statusTitle')}</h2>
          <p className="text-sm mb-4">
            {status.enabled
              ? <>{t('public.twoFactor.statusOn', { method: methodName })}{status.method === 'email' && <> ({status.email})</>}</>
              : t('public.twoFactor.statusOff')}
          </p>
          {status.enabled && (
            <p className="text-sm text-muted mb-4">{t('public.twoFactor.codesLeft', { count: status.recoveryCodesLeft })}</p>
          )}

          {error && <div className="text-red mb-4 text-sm">{error}</div>}

          {flow.kind === 'idle' && (
            <div className="flex flex-col gap-3">
              <MethodChoice
                title={t('public.twoFactor.methodApp')} text={t('public.twoFactor.methodAppText')}
                active={status.enabled && status.method === 'app'}
                actionLabel={status.enabled ? t('public.twoFactor.switchTo') : t('public.twoFactor.enable')}
                activeLabel={status.method === 'app' ? t('public.twoFactor.newApp') : undefined}
                onClick={() => setFlow({ kind: 'password', action: 'app' })} />
              <MethodChoice
                title={t('public.twoFactor.methodEmail')} text={t('public.twoFactor.methodEmailText')}
                active={status.enabled && status.method === 'email'}
                actionLabel={status.enabled ? t('public.twoFactor.switchTo') : t('public.twoFactor.enable')}
                onClick={() => setFlow({ kind: 'password', action: 'email' })} />
              {status.enabled && (
                <div className="flex flex-wrap gap-2 mt-2">
                  <button type="button" className={secondaryBtn} onClick={() => setFlow({ kind: 'password', action: 'codes' })}>
                    {t('public.twoFactor.newCodes')}
                  </button>
                  {!status.required && (
                    <button type="button" className={secondaryBtn} onClick={() => setFlow({ kind: 'password', action: 'disable' })}>
                      {t('public.twoFactor.disable')}
                    </button>
                  )}
                </div>
              )}
              {status.enabled && status.required && <p className="text-[0.8rem] text-muted">{t('public.twoFactor.cannotDisable')}</p>}
            </div>
          )}

          {flow.kind === 'password' && (
            <form onSubmit={e => { e.preventDefault(); submitPassword(flow.action) }}>
              <p className="text-sm mb-3">{t(`public.twoFactor.passwordFor.${flow.action}`)}</p>
              <label className="block mb-4">
                <span className="text-[0.85rem] text-muted">{t('public.account.currentPassword')}</span>
                <input type="password" value={password} onChange={e => setPassword(e.target.value)} required autoFocus
                  autoComplete="current-password" className={inputCls} />
              </label>
              <div className="flex flex-wrap gap-2">
                <button type="submit" disabled={busy} className={primaryBtn}>{t('public.twoFactor.continue')}</button>
                <button type="button" className={secondaryBtn} onClick={reset}>{t('public.twoFactor.cancel')}</button>
              </div>
            </form>
          )}

          {flow.kind === 'app' && (
            <form onSubmit={e => { e.preventDefault(); confirm('app') }}>
              <ol className="text-sm pl-5 mb-4 flex flex-col gap-2 list-decimal">
                <li>{t('public.twoFactor.appStep1')}</li>
                <li>{t('public.twoFactor.appStep2')}</li>
              </ol>
              <img src={`data:image/svg+xml;charset=utf-8,${encodeURIComponent(flow.setup.qrSvg)}`} alt={t('public.twoFactor.qrAlt')}
                className="block w-[200px] h-[200px] mx-auto mb-3 p-3 bg-white rounded" />
              <p className="text-[0.8rem] text-muted text-center mb-1">{t('public.twoFactor.manualKey')}</p>
              <p className="font-mono text-center text-[0.95rem] mb-2 break-words select-all">{flow.setup.secret}</p>
              <p className="text-center mb-5 text-[0.8rem]"><a href={flow.setup.uri} className="text-red">{t('public.twoFactor.openInApp')}</a></p>
              <label className="block mb-4">
                <span className="text-[0.85rem] text-muted">{t('public.twoFactor.appStep3')}</span>
                <input value={code} onChange={e => setCode(e.target.value)} required inputMode="numeric" autoComplete="one-time-code"
                  maxLength={9} className={`${inputCls} tracking-[0.2em] text-center text-[1.2rem]`} />
              </label>
              <div className="flex flex-wrap gap-2">
                <button type="submit" disabled={busy} className={primaryBtn}>{t('public.twoFactor.confirm')}</button>
                <button type="button" className={secondaryBtn} onClick={reset}>{t('public.twoFactor.cancel')}</button>
              </div>
            </form>
          )}

          {flow.kind === 'email' && (
            <form onSubmit={e => { e.preventDefault(); confirm('email') }}>
              <p className="text-sm mb-4">{t('public.twoFactor.emailSent', { email: flow.email })}</p>
              <label className="block mb-4">
                <span className="text-[0.85rem] text-muted">{t('public.twoFactor.code')}</span>
                <input value={code} onChange={e => setCode(e.target.value)} required inputMode="numeric" autoComplete="one-time-code"
                  maxLength={9} autoFocus className={`${inputCls} tracking-[0.2em] text-center text-[1.2rem]`} />
              </label>
              <div className="flex flex-wrap gap-2">
                <button type="submit" disabled={busy} className={primaryBtn}>{t('public.twoFactor.confirm')}</button>
                <button type="button" className={secondaryBtn} onClick={reset}>{t('public.twoFactor.cancel')}</button>
              </div>
            </form>
          )}
        </div>
      )}

      {/* ── Gemerkte Geräte ── */}
      {status.enabled && flow.kind === 'idle' && (
        <div className={cardCls}>
          <h2 className="font-heading text-[1.05rem] mb-2">{t('public.twoFactor.devicesTitle')}</h2>
          {status.devices.length === 0
            ? <p className="text-sm text-muted">{t('public.twoFactor.noDevices')}</p>
            : (
              <>
                <ul className="list-none p-0 m-0 mb-4 flex flex-col gap-2">
                  {status.devices.map(d => (
                    <li key={d.id} className="flex justify-between items-center gap-3 text-sm border-b border-border pb-2">
                      <span className="min-w-0">
                        <span className="block">{d.label ?? t('public.twoFactor.unknownDevice')}</span>
                        <span className="block text-[0.78rem] text-muted">
                          {t('public.twoFactor.deviceDates', { used: fmt(d.lastUsedAt), until: fmt(d.expiresAt) })}
                        </span>
                      </span>
                      <button type="button" className="text-red bg-transparent border-0 cursor-pointer text-[0.85rem] shrink-0"
                        onClick={() => forgetDevices(d.id)}>{t('public.twoFactor.forget')}</button>
                    </li>
                  ))}
                </ul>
                <button type="button" className={secondaryBtn} onClick={() => forgetDevices()}>{t('public.twoFactor.forgetAll')}</button>
              </>
            )}
        </div>
      )}

      <div className={cardCls}>
        <h2 className="font-heading text-[1.05rem] mb-2">{t('public.twoFactor.appsTitle')}</h2>
        <p className="text-sm text-muted">{t('public.twoFactor.appsText')}</p>
      </div>
    </div>
  )
}

function confirmDialog(text: string) {
  return window.confirm(text)
}

function MethodChoice({ title, text, active, actionLabel, activeLabel, onClick }: {
  title: string; text: string; active: boolean; actionLabel: string; activeLabel?: string; onClick: () => void
}) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-col sm:flex-row sm:justify-between sm:items-start gap-3 p-3 rounded border border-border">
      <div className="min-w-0">
        <div className="font-semibold text-sm">{title}{active && <span className="ml-2 text-[0.75rem]" style={{ color: '#3a9a3a' }}>✓ {t('public.twoFactor.active')}</span>}</div>
        <div className="text-[0.82rem] text-muted">{text}</div>
      </div>
      {(!active || activeLabel) && (
        <button type="button" onClick={onClick} className={`${secondaryBtn} shrink-0 self-start`}>{active ? activeLabel : actionLabel}</button>
      )}
    </div>
  )
}
