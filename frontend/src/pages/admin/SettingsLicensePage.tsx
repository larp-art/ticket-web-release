import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import { useLicenseDetails, type LicenseDetails } from '../../hooks/useLicenseStatus'
import { useSystemRestart } from '../../hooks/useSystemRestart'
import { AddonRestartPendingHint } from './AddonPackagesSection'
import { ADDON_PACKAGES_QUERY_KEY } from './addonPackagesQuery'
import { formatDateTime } from '../../utils/format'

// Einstellungen → Lizenz: Status, Schlüssel eintragen (Vorrang vor secrets/Licensing__Key, gilt sofort für Hinweis und Kachel)
// und System neu starten (nötig, damit auch das Laden der Addons dem neuen Schlüssel folgt). Der Schlüssel selbst kommt nie
// zurück an den Browser, nur Anfang und Ende (keyHint).
export default function SettingsLicensePage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { data } = useLicenseDetails()
  const [key, setKey] = useState('')
  const { state: restart, restart: runRestart, busy: restarting } = useSystemRestart()

  const apply = (d: LicenseDetails) => {
    qc.setQueryData(['license-details'], d)
    qc.invalidateQueries({ queryKey: ['license-status'] })
    // Freischaltung kann sich geändert haben: Hinweis „wartet auf den Neustart“ neu laden
    qc.invalidateQueries({ queryKey: ADDON_PACKAGES_QUERY_KEY })
  }
  const save = useMutation({
    mutationFn: (value: string) => apiClient.put<LicenseDetails>('/licensing/key', { key: value }).then(r => r.data),
    onSuccess: d => { apply(d); setKey('') },
  })
  const check = useMutation({
    mutationFn: () => apiClient.post<LicenseDetails>('/licensing/check').then(r => r.data),
    onSuccess: apply,
  })

  function startRestart() {
    if (window.confirm(t('license.page.restartConfirm'))) void runRestart()
  }

  const fmt = (iso: string | null) => (iso ? formatDateTime(iso) : '—')
  const dot = data?.state === 'licensed' ? '#2e7d32' : data?.state === 'checkFailing' ? '#e6a700' : '#c62828'
  const reasonKey = data && !data.keyConfigured ? 'noKey' : data?.reason ?? null
  const button = 'px-5 py-2 border-0 rounded text-[0.9rem] font-semibold cursor-pointer disabled:opacity-60'

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.license')}</h1>

      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-3 text-muted font-semibold">{t('license.page.statusTitle')}</h2>
        {!data ? (
          <p className="text-muted text-sm">…</p>
        ) : (
          <div className="flex flex-col gap-3 text-sm">
            <div className="flex items-center gap-2">
              <span style={{ display: 'inline-block', width: 10, height: 10, borderRadius: '50%', background: dot }} />
              <strong className="text-content">{t(`license.states.${data.state}`)}</strong>
            </div>
            <dl className="grid gap-x-4 gap-y-1 text-content" style={{ gridTemplateColumns: 'max-content 1fr' }}>
              {data.state !== 'licensed' && reasonKey && <>
                <dt className="text-muted">{t('license.tile.reason')}</dt>
                <dd>{t(`license.reasons.${reasonKey}`, { defaultValue: data.reason ?? '' })}</dd>
              </>}
              <dt className="text-muted">{t('license.page.key')}</dt>
              <dd>{data.keyHint ? <><code>{data.keyHint}</code> <span className="text-muted">({t(`license.page.source.${data.keySource}`)})</span></> : '—'}</dd>
              <dt className="text-muted">{t('license.tile.validUntil')}</dt><dd>{fmt(data.validUntil)}</dd>
              <dt className="text-muted">{t('license.tile.lastSuccess')}</dt><dd>{fmt(data.lastSuccessfulCheck)}</dd>
              <dt className="text-muted">{t('license.tile.lastFailure')}</dt><dd>{fmt(data.lastFailedCheck)}</dd>
              <dt className="text-muted">{t('license.tile.domain')}</dt><dd>{data.domain || '—'}</dd>
              <dt className="text-muted">{t('license.tile.servers')}</dt><dd>{data.servers.join(', ')}</dd>
              <dt className="text-muted">{t('license.tile.addons')}</dt>
              <dd>{data.addons.length === 0 ? '—' : data.addons.includes('*') ? t('license.allAddons') : data.addons.join(', ')}</dd>
            </dl>
            {data.keyConfigured && (
              <div>
                <button type="button" onClick={() => check.mutate()} disabled={check.isPending}
                  className={`${button} bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-dddddd,#dddddd)]`}>
                  {check.isPending ? t('license.tile.checking') : t('license.tile.checkNow')}
                </button>
              </div>
            )}
          </div>
        )}
      </section>

      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('license.page.keyTitle')}</h2>
        <p className="text-sm text-muted mb-4">{t('license.page.keyHint')}</p>
        <form className="flex flex-wrap items-center gap-3" onSubmit={e => { e.preventDefault(); if (key.trim()) save.mutate(key) }}>
          <input type="password" value={key} onChange={e => setKey(e.target.value)} autoComplete="off" spellCheck={false}
            placeholder="LART-…" aria-label={t('license.page.key')}
            className="flex-1 min-w-[240px] max-w-md px-3 py-2 bg-surface border border-border rounded text-sm font-mono" />
          <button type="submit" disabled={save.isPending || !key.trim()} className={`${button} bg-[#4466ff] text-white`}>
            {save.isPending ? t('license.tile.checking') : t('license.page.saveAndCheck')}
          </button>
          {data?.keySource === 'settings' && (
            <button type="button" disabled={save.isPending}
              onClick={() => { if (window.confirm(t(data.secretKeyPresent ? 'license.page.removeConfirmSecret' : 'license.page.removeConfirm'))) save.mutate('') }}
              className={`${button} bg-transparent text-[color:var(--acf-ff8888,#ff8888)] border border-[color:var(--ac-3a3a3a,#3a3a3a)]`}>
              {t('license.page.remove')}
            </button>
          )}
        </form>
        {save.isError && <p className="text-[0.85rem] mt-3 text-[color:var(--acf-ff8888,#ff8888)]">{t('license.page.saveFailed')}</p>}
      </section>

      <section className="bg-surface rounded-lg p-6 border border-border"
        style={data?.restartRecommended ? { borderColor: '#d99a1c' } : undefined}>
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('license.page.restartTitle')}</h2>
        <p className="text-sm text-muted mb-4">
          {data?.restartRecommended ? <strong style={{ color: '#d99a1c' }}>{t('license.page.restartRecommended')} </strong> : null}
          {t('license.page.restartHint')}
        </p>
        <AddonRestartPendingHint />
        <button type="button" onClick={startRestart} disabled={restarting}
          className={`${button} text-white`} style={{ background: '#c62828' }}>
          {restarting ? t('license.page.restarting') : t('license.page.restart')}
        </button>
        {restart === 'slow' && <p className="text-[0.85rem] mt-3" style={{ color: '#d99a1c' }}>{t('license.page.restartSlow')}</p>}
        {restart === 'failed' && <p className="text-[0.85rem] mt-3 text-[color:var(--acf-ff8888,#ff8888)]">{t('license.page.restartFailed')}</p>}
      </section>
    </div>
  )
}
