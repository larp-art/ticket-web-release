import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useSystemRestart } from '../../hooks/useSystemRestart'
import { useDialogs } from '../../components/ui/DialogProvider'
import { ADDON_PACKAGES_QUERY_KEY } from './addonPackagesQuery'
import { formatDateTime, formatFileSize } from '../../utils/format'

// GET /api/admin/addon-packages (AddonPackagesController): automatische Installation der freigeschalteten Addons.
interface InstalledPackage {
  key: string
  version: string | null
  fromPackage: boolean
  loaded: boolean
  entitled: boolean
  activateOnRestart: boolean
  deactivateOnRestart: boolean
  staged: string | null
  previousVersion: string | null
  rollbackScheduled: boolean
  held: boolean
}

interface AddonPackagesOverview {
  enabled: boolean
  autoUpdate: boolean
  restartTime: string
  /** Addons:ApplyImmediately: gleich neu starten, sobald ein Paket wartet (Testsystem) */
  applyImmediately?: boolean
  checkMinutes?: number
  timeZone: string
  backupBeforeApply: boolean
  requireSignature: boolean
  pluginsWritable: boolean
  foreignInstance: string | null
  restartPending: boolean
  installed: InstalledPackage[]
  available: { key: string; version: string; size: number; staged: string | null }[]
  updates: { key: string; version: string; installedVersion: string | null; held: boolean }[]
  withoutPackage: string[]
  lastCheck: string | null
  lastCheckError: string | null
  downloadErrors: Record<string, string>
  lastApply: string | null
  lastApplied: { key: string; version: string; previousVersion: string | null }[]
  applyErrors: Record<string, string>
  lastBackup: { atUtc: string; fileName: string | null; error: string | null } | null
}

const QUERY_KEY = ADDON_PACKAGES_QUERY_KEY
const btn = 'px-4 py-2 border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-60'
const smallBtn = 'inline-flex items-center gap-1 px-3 py-1 rounded text-[0.78rem] font-semibold border border-border bg-bg text-content cursor-pointer disabled:opacity-60'
const chip = 'inline-block px-2 py-[1px] rounded text-[0.72rem] font-semibold'
const warnBox = 'rounded border p-3 text-sm mb-4'

// Was der nächste Neustart ändert (dieselbe Regel wie Knopf und nächtlicher Neustart, AddonUpdateService.RestartPending).
function pendingItems(data: AddonPackagesOverview, t: (key: string, o?: Record<string, unknown>) => string): string[] {
  return [
    ...data.installed.filter(p => p.staged).map(p => t('admin.addonPackages.pendingInstall', { key: p.key, version: p.staged })),
    ...data.available.filter(a => a.staged).map(a => t('admin.addonPackages.pendingInstall', { key: a.key, version: a.staged })),
    ...data.installed.filter(p => p.rollbackScheduled).map(p => t('admin.addonPackages.pendingRollback', { key: p.key, version: p.previousVersion })),
    ...data.installed.filter(p => p.activateOnRestart).map(p => t('admin.addonPackages.pendingActivate', { key: p.key })),
    ...data.installed.filter(p => p.deactivateOnRestart).map(p => t('admin.addonPackages.pendingDeactivate', { key: p.key })),
  ]
}

function PendingBox({ data }: { data: AddonPackagesOverview }) {
  const { t } = useTranslation()
  if (!data.restartPending) return null
  const items = pendingItems(data, t)
  return (
    <div className={warnBox} style={{ borderColor: '#4466ff' }}>
      {t('admin.addonPackages.pending', { items: items.join(', ') })}
      {data.autoUpdate && data.enabled && <> {data.applyImmediately
        ? t('admin.addonPackages.pendingImmediate', { time: data.restartTime })
        : t('admin.addonPackages.pendingNightly', { time: data.restartTime })}</>}
    </div>
  )
}

// Für Einstellungen → Lizenz: derselbe Hinweis über dem Neustart-Knopf.
export function AddonRestartPendingHint() {
  const { data } = useQuery({
    queryKey: QUERY_KEY,
    queryFn: () => apiClient.get<AddonPackagesOverview>('/admin/addon-packages').then(r => r.data),
  })
  return data ? <PendingBox data={data} /> : null
}

// Einstellungen → Addons, oben: Installation und Updates. Freigeschaltete Addons holt die Instanz selbst vom Lizenzserver, eingesetzt
// wird beim nächsten Start (nachts zur eingestellten Uhrzeit oder hier per Knopf), vorher wird die Datenbank gesichert.
export default function AddonPackagesSection() {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const { state: restartState, restart, busy: restarting } = useSystemRestart()
  const [nothingToInstall, setNothingToInstall] = useState(false)
  const { data, isLoading } = useQuery({
    queryKey: QUERY_KEY,
    queryFn: () => apiClient.get<AddonPackagesOverview>('/admin/addon-packages').then(r => r.data),
  })
  const set = (d: AddonPackagesOverview) => qc.setQueryData(QUERY_KEY, d)

  const check = useMutation({
    mutationFn: () => apiClient.post<AddonPackagesOverview>('/admin/addon-packages/check').then(r => r.data),
    onSuccess: set,
  })
  const action = useMutation({
    mutationFn: (req: { method: 'post' | 'delete'; url: string }) =>
      apiClient.request<AddonPackagesOverview>({ method: req.method, url: req.url }).then(r => r.data),
    onSuccess: set,
  })

  async function installNow() {
    if (!(await confirm(t('admin.addonPackages.installConfirm')))) return
    setNothingToInstall(false)
    void restart(async () => {
      const r = await apiClient.post<{ restarting: boolean; overview: AddonPackagesOverview }>('/admin/addon-packages/install')
      set(r.data.overview)
      if (!r.data.restarting) setNothingToInstall(true)
      return r.data.restarting
    })
  }

  async function rollBack(p: InstalledPackage) {
    if (await confirm({ message: t('admin.addonPackages.rollbackConfirm', { key: p.key, version: p.previousVersion }), danger: true }))
      action.mutate({ method: 'post', url: `/admin/addon-packages/${encodeURIComponent(p.key)}/rollback` })
  }

  const fmt = (iso: string | null | undefined) => (iso ? formatDateTime(iso) : '—')
  const errorText = (code: string) => t(`admin.addonPackages.errors.${code}`, { defaultValue: code })
  const updateFor = (key: string) => data?.updates.find(u => u.key === key)

  return (
    <section aria-labelledby="addon-packages" className="mb-10">
      <h2 id="addon-packages" className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-1">{t('admin.addonPackages.title')}</h2>
      <p className="text-[0.8rem] text-muted mb-4">{t('admin.addonPackages.hint')}</p>
      <div className="bg-surface rounded-lg p-6 border border-border">
        {isLoading || !data ? <p className="text-sm text-muted">{t('admin.common.loading')}</p> : !data.enabled ? (
          <p className="text-sm text-muted italic">{t('admin.addonPackages.notEnabled')}</p>
        ) : (<>
          {!data.pluginsWritable && (
            <div className={warnBox} style={{ borderColor: '#d99a1c' }}>{t('admin.addonPackages.readOnly')}</div>
          )}
          {data.foreignInstance && (
            <div className={warnBox} style={{ borderColor: '#d99a1c' }}>
              <p className="mb-2">{t('admin.addonPackages.foreignInstance', { domain: data.foreignInstance })}</p>
              <button type="button" className={smallBtn} disabled={action.isPending}
                onClick={async () => { if (await confirm(t('admin.addonPackages.claimConfirm'))) action.mutate({ method: 'post', url: '/admin/addon-packages/claim' }) }}>
                {t('admin.addonPackages.claim')}
              </button>
            </div>
          )}

          <dl className="grid gap-x-4 gap-y-1 text-sm text-content mb-5 grid-cols-[max-content_1fr]">
            <dt className="text-muted">{t('admin.addonPackages.mode')}</dt>
            <dd>{!data.autoUpdate ? t('admin.addonPackages.modeManual')
              : data.applyImmediately ? t('admin.addonPackages.modeImmediate', { minutes: data.checkMinutes ?? 360 })
              : t('admin.addonPackages.modeAuto', { time: data.restartTime, zone: data.timeZone })}</dd>
            <dt className="text-muted">{t('admin.addonPackages.lastCheck')}</dt>
            <dd>{fmt(data.lastCheck)}{data.lastCheckError && <span className="text-fg-danger"> — {errorText(data.lastCheckError)}</span>}</dd>
            {data.backupBeforeApply && <>
              <dt className="text-muted">{t('admin.addonPackages.lastBackup')}</dt>
              <dd>{!data.lastBackup ? '—' : data.lastBackup.error
                ? <span className="text-fg-danger">{fmt(data.lastBackup.atUtc)} — {t('admin.addonPackages.backupFailed', { error: data.lastBackup.error })}</span>
                : <>{fmt(data.lastBackup.atUtc)} <code className="text-[0.78rem]">{data.lastBackup.fileName}</code></>}</dd>
            </>}
            {data.lastApplied.length > 0 && <>
              <dt className="text-muted">{t('admin.addonPackages.lastApply')}</dt>
              <dd>{fmt(data.lastApply)}: {data.lastApplied.map(a => `${a.key} ${a.previousVersion ? `${a.previousVersion} → ` : ''}${a.version}`).join(', ')}</dd>
            </>}
          </dl>

          <PendingBox data={data} />
          {[...Object.entries(data.applyErrors), ...Object.entries(data.downloadErrors)].map(([key, code]) => (
            <p key={key + code} className="text-[0.85rem] mb-2 text-fg-danger">{key}: {errorText(code)}</p>
          ))}

          <h3 className="text-sm font-semibold text-content mb-2">{t('admin.addonPackages.installedTitle')}</h3>
          {data.installed.length === 0 ? <p className="text-sm text-muted italic mb-4">{t('admin.addonPackages.noneInstalled')}</p> : (
            <ul className="flex flex-col gap-1 mb-5">
              {data.installed.map(p => {
                const update = updateFor(p.key)
                return (
                  <li key={p.key} className="flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2 rounded border border-border bg-bg">
                    <span className="font-semibold text-sm text-content">{p.key}</span>
                    <span className="text-[0.8rem] text-muted">{p.version ?? t('admin.addonPackages.manual')}</span>
                    {p.loaded
                      ? <span className={chip} style={{ background: '#2e7d3233', color: '#4caf50' }}>{t('admin.addonPackages.running')}</span>
                      : <span className={chip} style={{ background: '#88888833', color: '#999' }}>{t('admin.addonPackages.notLoaded')}</span>}
                    {!p.entitled && <span className={chip} style={{ background: '#c6282833', color: '#ff8888' }}>{t('admin.addonPackages.notEntitled')}</span>}
                    {p.activateOnRestart && <span className={chip} style={{ background: '#4466ff33', color: '#8fa4ff' }}>{t('admin.addonPackages.activateOnRestart')}</span>}
                    {p.deactivateOnRestart && <span className={chip} style={{ background: '#d99a1c33', color: '#d99a1c' }}>{t('admin.addonPackages.deactivateOnRestart')}</span>}
                    {p.staged && <span className={chip} style={{ background: '#4466ff33', color: '#8fa4ff' }}>{t('admin.addonPackages.staged', { version: p.staged })}</span>}
                    {!p.staged && update && !p.held && <span className={chip} style={{ background: '#4466ff22', color: '#8fa4ff' }}>{t('admin.addonPackages.updateAvailable', { version: update.version })}</span>}
                    {p.rollbackScheduled && <span className={chip} style={{ background: '#4466ff33', color: '#8fa4ff' }}>{t('admin.addonPackages.rollbackScheduled', { version: p.previousVersion })}</span>}
                    {p.held && <span className={chip} style={{ background: '#d99a1c33', color: '#d99a1c' }}>{t('admin.addonPackages.held')}</span>}
                    <span className="flex-1" />
                    {p.rollbackScheduled && (
                      <button type="button" className={smallBtn} disabled={action.isPending || restarting}
                        onClick={() => action.mutate({ method: 'delete', url: `/admin/addon-packages/${encodeURIComponent(p.key)}/rollback` })}>
                        {t('admin.addonPackages.cancelRollback')}
                      </button>
                    )}
                    {p.previousVersion && !p.rollbackScheduled && (
                      <button type="button" className={smallBtn} disabled={action.isPending || restarting} onClick={() => rollBack(p)}>
                        {t('admin.addonPackages.rollback', { version: p.previousVersion })}
                      </button>
                    )}
                    {p.held && (
                      <button type="button" className={smallBtn} disabled={action.isPending}
                        onClick={() => action.mutate({ method: 'delete', url: `/admin/addon-packages/${encodeURIComponent(p.key)}/hold` })}>
                        {t('admin.addonPackages.release')}
                      </button>
                    )}
                  </li>
                )
              })}
            </ul>
          )}

          {data.available.length > 0 && <>
            <h3 className="text-sm font-semibold text-content mb-2">{t('admin.addonPackages.availableTitle')}</h3>
            <ul className="flex flex-col gap-1 mb-5">
              {data.available.map(a => (
                <li key={a.key} className="flex flex-wrap items-center gap-x-3 px-3 py-2 rounded border border-border bg-bg text-sm">
                  <span className="font-semibold text-content">{a.key}</span>
                  <span className="text-[0.8rem] text-muted">{a.version} · {formatFileSize(a.size)}</span>
                  {a.staged && <span className={chip} style={{ background: '#4466ff33', color: '#8fa4ff' }}>{t('admin.addonPackages.staged', { version: a.staged })}</span>}
                </li>
              ))}
            </ul>
          </>}

          {data.withoutPackage.length > 0 && (
            <p className="text-[0.85rem] text-muted mb-5">{t('admin.addonPackages.withoutPackage', { keys: data.withoutPackage.join(', ') })}</p>
          )}

          <div className="flex flex-wrap gap-3 items-center">
            <button type="button" className={`${btn} bg-ac-line text-fg-strong`}
              disabled={check.isPending || restarting} onClick={() => { setNothingToInstall(false); check.mutate() }}>
              {check.isPending ? t('admin.addonPackages.checking') : t('admin.addonPackages.checkNow')}
            </button>
            <button type="button" className={`${btn} text-white bg-[#c62828]!`}
              disabled={restarting || check.isPending || !data.pluginsWritable} onClick={installNow}>
              {restarting ? t('license.page.restarting') : t('admin.addonPackages.installNow')}
            </button>
          </div>
          {nothingToInstall && <p className="text-[0.85rem] mt-3 text-muted">{t('admin.addonPackages.nothingToInstall')}</p>}
          {restartState === 'slow' && <p className="text-[0.85rem] mt-3 text-[#d99a1c]">{t('license.page.restartSlow')}</p>}
          {restartState === 'failed' && <p className="text-[0.85rem] mt-3 text-fg-danger">{t('license.page.restartFailed')}</p>}
          {(check.isError || action.isError) && <p className="text-[0.85rem] mt-3 text-fg-danger">{t('admin.addonPackages.actionFailed')}</p>}
        </>)}
      </div>
    </section>
  )
}
