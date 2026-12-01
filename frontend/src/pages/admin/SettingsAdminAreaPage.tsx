import { useState, useEffect } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { getAuthState } from '../../store/auth'
import { inpCls, btnCls, SettingsTile, type SettingsTileData } from './settingsShared'

interface EmailSmtpTestResult { success: boolean; step: string; message: string }
interface OptimizeResult { processed: number; skipped: number; errors: string[] }
interface EmailSmtpSettings {
  host: string | null; port: number | null; username: string | null; from: string | null; hasPassword: boolean
  fromConfig: { host: boolean; port: boolean; username: boolean; from: boolean; password: boolean }
}

const ROLE_MANAGER_TILE: SettingsTileData = { to: '/admin/roles', icon: 'admin_panel_settings', titleKey: 'admin.settings.roleManager', descKey: 'admin.settings.roleManagerDesc' }

// Markiert ein E-Mail-Feld, dessen angezeigter Wert (noch) aus der Server-Konfiguration
// (.env/secrets) stammt statt im Admin-UI gesetzt zu sein — reines Anzeige-Feedback, ändert
// nichts am Speicherverhalten (siehe saveEmailSmtpMutation).
function ConfigHint() {
  const { t } = useTranslation()
  return <span className="ml-2 text-[0.72rem] font-normal text-muted">{t('admin.settings.emailSmtpFromConfigHint')}</span>
}

export default function SettingsAdminAreaPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()

  // Auto-Logoff (Stunden in der UI, Minuten im Request — Backend speichert minutengenau)
  const [inactivityHours, setInactivityHours] = useState('1')
  const [absoluteHours, setAbsoluteHours] = useState('8')
  const [warningSeconds, setWarningSeconds] = useState('60')

  const { data: autoLogoffData } = useQuery({
    queryKey: ['auto-logoff-settings'],
    queryFn: () => apiClient.get<{ inactivityMinutes: number; absoluteMinutes: number; warningSeconds: number }>('/settings/auto-logoff').then(r => r.data),
  })

  useEffect(() => {
    if (autoLogoffData) {
      setInactivityHours(String(autoLogoffData.inactivityMinutes / 60))
      setAbsoluteHours(String(autoLogoffData.absoluteMinutes / 60))
      setWarningSeconds(String(autoLogoffData.warningSeconds))
    }
  }, [autoLogoffData])

  const saveAutoLogoffMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/auto-logoff', {
      inactivityMinutes: Math.round((Number(inactivityHours) || 0) * 60),
      absoluteMinutes: Math.round((Number(absoluteHours) || 0) * 60),
      warningSeconds: Math.round(Number(warningSeconds) || 0),
    }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['auto-logoff-settings'] }),
  })

  // E-Mail (SMTP)
  const [emailHost, setEmailHost] = useState('')
  const [emailPort, setEmailPort] = useState('')
  const [emailUsername, setEmailUsername] = useState('')
  const [emailPassword, setEmailPassword] = useState('')
  const [emailFrom, setEmailFrom] = useState('')

  const { data: emailSmtpData } = useQuery({
    queryKey: ['email-smtp-settings'],
    queryFn: () => apiClient.get<EmailSmtpSettings>('/settings/email-smtp').then(r => r.data),
  })

  useEffect(() => {
    if (emailSmtpData) {
      setEmailHost(emailSmtpData.host ?? '')
      setEmailPort(emailSmtpData.port ? String(emailSmtpData.port) : '')
      setEmailUsername(emailSmtpData.username ?? '')
      setEmailFrom(emailSmtpData.from ?? '')
      setEmailPassword('')
    }
  }, [emailSmtpData])

  const saveEmailSmtpMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/email-smtp', {
      host: emailHost.trim() || null,
      port: emailPort.trim() ? Number(emailPort) : null,
      username: emailUsername.trim() || null,
      password: emailPassword || null,
      from: emailFrom.trim() || null,
    }),
    onSuccess: () => { setEmailPassword(''); qc.invalidateQueries({ queryKey: ['email-smtp-settings'] }) },
  })

  // Verbindungstest mit den aktuellen Formularwerten (leeres Passwortfeld = gespeichertes Passwort), siehe
  // SettingsController.TestEmailSmtp. Testmail-Empfänger mit der eigenen Adresse vorbelegt; leer = nur Anmeldung prüfen.
  const [emailTestTo, setEmailTestTo] = useState(() => getAuthState().user?.email ?? '')
  const testEmailSmtpMutation = useMutation({
    mutationFn: () => apiClient.post<EmailSmtpTestResult>('/settings/email-smtp/test', {
      host: emailHost.trim() || null,
      port: emailPort.trim() ? Number(emailPort) : null,
      username: emailUsername.trim() || null,
      password: emailPassword || null,
      from: emailFrom.trim() || null,
      sendTo: emailTestTo.trim() || null,
    }).then(r => r.data),
  })

  const clearEmailSmtpPasswordMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/email-smtp', {
      host: emailHost.trim() || null,
      port: emailPort.trim() ? Number(emailPort) : null,
      username: emailUsername.trim() || null,
      from: emailFrom.trim() || null,
      clearPassword: true,
    }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['email-smtp-settings'] }),
  })

  const [optimizeResult, setOptimizeResult] = useState<OptimizeResult | null>(null)
  const optimizeImagesMutation = useMutation({
    mutationFn: () => apiClient.post<OptimizeResult>('/admin/optimize-images').then(r => r.data),
    onSuccess: (data) => setOptimizeResult(data),
  })

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.adminArea')}</h1>

      <div className="mb-6">
        <SettingsTile tile={ROLE_MANAGER_TILE} />
      </div>

      {/* Auto-Logoff */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.autoLogoffTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.autoLogoffDesc')}
        </p>
        <div className="flex flex-col gap-4">
          <div>
            <p className="text-sm font-semibold text-content mb-1">{t('admin.settings.autoLogoffInactivity')}</p>
            <p className="text-[0.8rem] text-muted mb-2">{t('admin.settings.autoLogoffInactivityDesc')}</p>
            <div className="flex items-center gap-2">
              <input type="number" min="0" step="0.5" value={inactivityHours}
                onChange={e => setInactivityHours(e.target.value)} className={`${inpCls} w-[100px]`} />
              <span className="text-sm text-muted">{t('admin.settings.hours')}</span>
              <span className="text-[0.78rem] text-muted ml-2">{t('admin.settings.zeroDisables')}</span>
            </div>
          </div>
          <div>
            <p className="text-sm font-semibold text-content mb-1">{t('admin.settings.autoLogoffAbsolute')}</p>
            <p className="text-[0.8rem] text-muted mb-2">{t('admin.settings.autoLogoffAbsoluteDesc')}</p>
            <div className="flex items-center gap-2">
              <input type="number" min="0" step="0.5" value={absoluteHours}
                onChange={e => setAbsoluteHours(e.target.value)} className={`${inpCls} w-[100px]`} />
              <span className="text-sm text-muted">{t('admin.settings.hours')}</span>
              <span className="text-[0.78rem] text-muted ml-2">{t('admin.settings.zeroDisables')}</span>
            </div>
          </div>
          <div>
            <p className="text-sm font-semibold text-content mb-1">{t('admin.settings.autoLogoffWarning')}</p>
            <p className="text-[0.8rem] text-muted mb-2">{t('admin.settings.autoLogoffWarningDesc')}</p>
            <div className="flex items-center gap-2">
              <input type="number" min="0" step="5" value={warningSeconds}
                onChange={e => setWarningSeconds(e.target.value)} className={`${inpCls} w-[100px]`} />
              <span className="text-sm text-muted">{t('admin.settings.seconds')}</span>
            </div>
          </div>
        </div>
        <div className="flex gap-3 items-center mt-5">
          <button onClick={() => saveAutoLogoffMutation.mutate()} className={btnCls} disabled={saveAutoLogoffMutation.isPending}>
            {saveAutoLogoffMutation.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {saveAutoLogoffMutation.isSuccess && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.settings.saved')}</span>}
        </div>
      </section>

      {/* E-Mail (SMTP) */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.emailSmtpTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">{t('admin.settings.emailSmtpDesc')}</p>
        <div className="flex flex-col gap-4">
          <div className="flex gap-4 flex-wrap">
            <div className="flex-1 min-w-[220px]">
              <p className="text-sm font-semibold text-content mb-1">
                {t('admin.settings.emailSmtpHost')}
                {emailSmtpData?.fromConfig.host && <ConfigHint />}
              </p>
              <input type="text" value={emailHost} onChange={e => setEmailHost(e.target.value)}
                placeholder="smtp.strato.de" className={`${inpCls} w-full`} />
            </div>
            <div className="w-[120px]">
              <p className="text-sm font-semibold text-content mb-1">
                {t('admin.settings.emailSmtpPort')}
                {emailSmtpData?.fromConfig.port && <ConfigHint />}
              </p>
              <input type="number" min="1" max="65535" value={emailPort} onChange={e => setEmailPort(e.target.value)}
                placeholder="465" className={`${inpCls} w-full`} />
            </div>
          </div>
          <div>
            <p className="text-sm font-semibold text-content mb-1">
              {t('admin.settings.emailSmtpUsername')}
              {emailSmtpData?.fromConfig.username && <ConfigHint />}
            </p>
            <input type="text" value={emailUsername} onChange={e => setEmailUsername(e.target.value)} className={`${inpCls} w-full`} />
          </div>
          <div>
            <p className="text-sm font-semibold text-content mb-1">
              {t('admin.settings.emailSmtpFrom')}
              {emailSmtpData?.fromConfig.from && <ConfigHint />}
            </p>
            <input type="email" value={emailFrom} onChange={e => setEmailFrom(e.target.value)} className={`${inpCls} w-full`} />
          </div>
          <div>
            <p className="text-sm font-semibold text-content mb-1">
              {t('admin.settings.emailSmtpPassword')}
              {emailSmtpData?.fromConfig.password && <ConfigHint />}
            </p>
            <p className="text-[0.8rem] text-muted mb-2">
              {emailSmtpData?.fromConfig.password
                ? t('admin.settings.emailSmtpPasswordSetConfig')
                : emailSmtpData?.hasPassword
                  ? t('admin.settings.emailSmtpPasswordSet')
                  : t('admin.settings.emailSmtpPasswordNotSet')}
            </p>
            <div className="flex items-center gap-3 flex-wrap">
              <input type="password" value={emailPassword} onChange={e => setEmailPassword(e.target.value)}
                placeholder={t('admin.settings.emailSmtpPasswordPlaceholder') ?? ''} autoComplete="new-password"
                className={`${inpCls} w-full max-w-[280px]`} />
              {emailSmtpData?.hasPassword && (
                <button onClick={() => clearEmailSmtpPasswordMutation.mutate()} disabled={clearEmailSmtpPasswordMutation.isPending}
                  className="text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)] underline">
                  {t('admin.settings.emailSmtpClearPassword')}
                </button>
              )}
            </div>
          </div>
        </div>
        <div className="flex gap-3 items-center mt-5">
          <button onClick={() => saveEmailSmtpMutation.mutate()} className={btnCls} disabled={saveEmailSmtpMutation.isPending}>
            {saveEmailSmtpMutation.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {saveEmailSmtpMutation.isSuccess && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.settings.saved')}</span>}
        </div>
        <div className="mt-6 pt-5 border-t border-border">
          <p className="text-sm font-semibold text-content mb-1">{t('admin.settings.emailSmtpTestTitle')}</p>
          <p className="text-[0.8rem] text-muted mb-2">{t('admin.settings.emailSmtpTestDesc')}</p>
          <div className="flex items-center gap-3 flex-wrap">
            <input type="email" value={emailTestTo} onChange={e => setEmailTestTo(e.target.value)}
              placeholder={t('admin.settings.emailSmtpTestToPlaceholder') ?? ''} className={`${inpCls} w-full max-w-[280px]`} />
            <button onClick={() => testEmailSmtpMutation.mutate()} className={btnCls} disabled={testEmailSmtpMutation.isPending}>
              {testEmailSmtpMutation.isPending ? t('admin.settings.emailSmtpTesting') : t('admin.settings.emailSmtpTest')}
            </button>
          </div>
          {testEmailSmtpMutation.data && (
            <p className={`mt-3 text-[0.85rem] ${testEmailSmtpMutation.data.success ? 'text-[color:var(--acf-66ff66,#66ff66)]' : 'text-[color:var(--acf-ff8888,#ff8888)]'}`}>
              {testEmailSmtpMutation.data.success ? '✓ ' : '✗ '}{testEmailSmtpMutation.data.message}
            </p>
          )}
          {testEmailSmtpMutation.isError && (
            <p className="mt-3 text-[0.85rem] text-[color:var(--acf-ff8888,#ff8888)]">✗ {t('admin.settings.emailSmtpTestFailed')}</p>
          )}
        </div>
      </section>

      {/* Mediathek optimieren */}
      <section className="bg-surface rounded-lg p-6 border border-border">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.optimizeImagesTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.optimizeImagesDesc')}
        </p>
        <div className="flex gap-4 items-center flex-wrap">
          <button
            onClick={() => { setOptimizeResult(null); optimizeImagesMutation.mutate() }}
            disabled={optimizeImagesMutation.isPending}
            className={btnCls}>
            {optimizeImagesMutation.isPending ? t('admin.settings.optimizing') : t('admin.settings.optimizeNow')}
          </button>
          {optimizeResult && (
            <span className="text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)]">
              <span className="text-[color:var(--acf-66ff66,#66ff66)]">✓ {t('admin.settings.optimizedCount', { count: optimizeResult.processed })}</span>
              {optimizeResult.skipped > 0 && <span className="ml-3 text-[color:var(--acf-888888,#888888)]">{t('admin.settings.skippedCount', { count: optimizeResult.skipped })}</span>}
              {optimizeResult.errors.length > 0 && (
                <span className="ml-3 text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.settings.errorCount', { count: optimizeResult.errors.length })}</span>
              )}
            </span>
          )}
        </div>
        {optimizeResult?.errors && optimizeResult.errors.length > 0 && (
          <ul className="mt-3 text-xs text-[color:var(--acf-ff8888,#ff8888)] list-disc pl-5">
            {optimizeResult.errors.map((e, i) => <li key={i}>{e}</li>)}
          </ul>
        )}
      </section>
    </div>
  )
}
