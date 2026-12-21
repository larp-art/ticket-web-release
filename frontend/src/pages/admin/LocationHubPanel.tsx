import { useEffect, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import { useAuth } from '../../context/AuthContext'
import { PullDialog } from './LocationHubDialogs'
import { VariantDialog, variantBy, type HubVariant } from './LocationVariants'
import { uiLocale } from '../../utils/format'

interface HubState {
  hubId: string; hubName: string; hubUrl: string; hubStatus: 'new' | 'pending' | 'active' | 'rejected'; hubError?: string | null
  autoPush: boolean
  state: 'notInHub' | 'queued' | 'inHub' | 'merged' | 'removed' | 'error' | 'disabled' | 'withdrawing'
  hubVersion?: number | null; hubUri?: string | null; pushedAt?: string | null; changedAt?: string | null
  lastError?: string | null; nextAttemptAt?: string | null
  /** Hub gerade nicht erreichbar oder Antwort unklar: der Stand ist der letzte bekannte. */
  unclear?: boolean
  /** Erweiterte Fassungen dieser Location beim Hub (Kopien, die andere dort ergänzt haben). */
  variants?: HubVariant[]
  /** Die eigene Version ist beim Hub einer anderen untergeordnet (historisiert). */
  ownHistorizedInto?: string | null
  ownIsCurrent?: boolean | null
}
interface Pulled {
  hubId: string; hubName?: string | null; hubUrl?: string | null; recordId: string; uri?: string | null; pulledAt?: string | null; eventProtected: boolean
  /** Beim Hub gibt es einen neueren Stand, der hier noch nicht geladen ist (beim Öffnen und stündlich geprüft) */
  updateAvailable?: boolean
  checkedAt?: string | null
}
interface HubsResponse { pulled: Pulled | null; pushDisabled: boolean; skippedDocuments: number; missingRights: number; coordinates: { lat: number; lng: number } | null; hubs: HubState[] }

const hubsKey = (locationId: string) => ['location-hubs-state', locationId]

const smallBtn = "px-3 py-1 bg-ac-indigo-line-soft border border-ac-indigo-strong rounded text-fg-strong text-xs font-semibold cursor-pointer disabled:opacity-50"

/** Stand einer Location auf den angebundenen Location-Hubs (z. B. larp-locations.eu), mit „Push to …“. Von einem Hub übernommene
 * Locations zeigen ihre Herkunft und „Neu ziehen“; sie werden nie gepusht, Änderungen meldet die Orga beim Hub (Infofeld). */
export default function LocationHubPanel({ locationId, onPulled, onOpenLocation }: { locationId: string; onPulled?: () => void; onOpenLocation?: (id: string) => void }) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const { isAdmin } = useAuth()
  const key = hubsKey(locationId)

  const { data, isLoading } = useQuery({
    queryKey: key,
    queryFn: () => apiClient.get<HubsResponse>(`/locations/${locationId}/hubs`).then(r => r.data),
    // Solange etwas unterwegs ist, nachsehen, ob es angekommen ist
    // Nur nachfragen, solange wirklich geliefert wird (nicht, solange die Anmeldung beim Hub fehlt)
    refetchInterval: q => q.state.data?.hubs.some(h => h.hubStatus === 'active' && (h.state === 'queued' || h.state === 'withdrawing')) ? 5000 : false,
  })

  // Jede Änderung an der Location (Stammdaten, Räume, Grundrisse, Dokumente) wird automatisch geliefert: Stand danach neu laden
  useEffect(() => qc.getQueryCache().subscribe(e => {
    if (e.type !== 'updated' || e.action.type !== 'success') return
    const k = e.query.queryKey[0]
    if (k === 'admin-locations' || (k === 'location-areas' && e.query.queryKey[1] === locationId))
      setTimeout(() => qc.invalidateQueries({ queryKey: hubsKey(locationId) }), 300)
  }), [qc, locationId])

  const push = useMutation({
    mutationFn: (hubId: string) => apiClient.post<HubState>(`/locations/${locationId}/hubs/${hubId}/push`).then(r => r.data),
    onSettled: () => qc.invalidateQueries({ queryKey: key }),
  })
  const setPush = useMutation({
    mutationFn: (disabled: boolean) => apiClient.put(`/locations/${locationId}/hub-push`, { disabled }),
    onSettled: () => qc.invalidateQueries({ queryKey: key }),
  })

  const fmt = (s?: string | null) => s ? new Date(s).toLocaleString(uiLocale(), { dateStyle: 'short', timeStyle: 'short' }) : ''
  const [repull, setRepull] = useState(false)
  const [variantOpen, setVariantOpen] = useState<{ hub: HubState; variant: HubVariant } | null>(null)
  const refreshNotices = () => { qc.invalidateQueries({ queryKey: key }); qc.invalidateQueries({ queryKey: ['location-hub-notices'] }); qc.invalidateQueries({ queryKey: ['location-diff'] }) }
  const dismiss = useMutation({
    mutationFn: (v: { hubId: string; recordId: string }) => apiClient.post(`/locations/${locationId}/hubs/${v.hubId}/variants/${v.recordId}/dismiss`),
    onSettled: refreshNotices,
  })
  const skipUpdate = useMutation({
    mutationFn: () => apiClient.post(`/locations/${locationId}/hub-update/skip`),
    onSettled: refreshNotices,
  })
  const historize = useMutation({
    mutationFn: (v: { hubId: string; into: string | null }) => apiClient.post(`/locations/${locationId}/hubs/${v.hubId}/historize`, { into: v.into }),
    onSettled: refreshNotices,
  })

  if (isLoading || !data) return null

  if (data.pulled) {
    const p = data.pulled
    const hubName = p.hubName ?? 'Larp-Locations'
    return (
      <section className="bg-ac-indigo-bg rounded-lg p-5 mb-6 border border-ac-indigo-line" data-pulled-panel>
        <div className="flex flex-wrap justify-between items-center gap-3 mb-2">
          <h3 className="m-0 text-fg-soft">{t('admin.locationPull.panelTitle', { hub: hubName })}</h3>
          <button className={smallBtn} onClick={() => setRepull(true)} data-repull>{t('admin.locationPull.repull')}</button>
        </div>
        <p className="text-sm text-fg-normal m-0">
          {t('admin.locationPull.pulledAt', { hub: hubName, date: fmt(p.pulledAt) })}
          {p.uri && <a href={p.uri} target="_blank" rel="noopener noreferrer" className="ml-2 text-fg-indigo text-xs">{t('admin.locationHubs.showInHub')}</a>}
        </p>
        <p className="text-xs text-fg-soft mt-2 mb-0">{t('admin.locationPull.infoFieldHint', { hub: hubName })}</p>
        {p.eventProtected && <p className="text-xs text-fg-warning mt-2 mb-0">⚠ {t('admin.locationPull.eventWarningShort')}</p>}
        {p.updateAvailable && (
          <div className="mt-3 p-3 rounded border border-ac-accent bg-ac-indigo-bg flex flex-wrap items-center gap-3" data-hub-update>
            <span className="text-sm text-fg-strong">◆ {t('admin.locationPull.updateAvailable', { hub: hubName })}</span>
            <button className="px-3 py-1 bg-[#4466ff] border border-[#4466ff] rounded text-white text-xs font-semibold cursor-pointer" onClick={() => setRepull(true)} data-hub-update-load>
              {t('admin.locationPull.updateLoad')}
            </button>
            <button className={smallBtn} onClick={() => skipUpdate.mutate()} disabled={skipUpdate.isPending} title={t('admin.locationPull.updateSkipHint')} data-hub-update-skip>
              {t('admin.locationPull.updateSkip')}
            </button>
          </div>
        )}
        {repull && (
          <PullDialog hubId={p.hubId} hubName={hubName} recordId={p.recordId} locationId={locationId}
            onCancel={() => setRepull(false)}
            onDone={() => { setRepull(false); refreshNotices(); qc.invalidateQueries({ queryKey: ['location-areas', locationId] }); qc.invalidateQueries({ queryKey: ['location-diff'] }); onPulled?.() }} />
        )}
      </section>
    )
  }

  return (
    <section className="bg-ac-raised rounded-lg p-5 mb-6 border border-ac-line">
      <div className="flex flex-wrap justify-between items-center gap-3 mb-3">
        <h3 className="m-0 text-fg-soft">{t('admin.locationHubs.panelTitle')}</h3>
        <label className="flex items-center gap-2 text-sm cursor-pointer">
          <input type="checkbox" checked={!data.pushDisabled} disabled={setPush.isPending}
            onChange={e => setPush.mutate(!e.target.checked)} />
          {t('admin.locationHubs.pushEnabled', { hub: data.hubs[0]?.hubName ?? 'Larp-Locations' })}
        </label>
      </div>

      {data.hubs.length === 0 && (
        <p className="text-fg-muted text-sm m-0">
          {t('admin.locationHubs.noHubs')}{' '}
          {isAdmin && <Link to="/admin/settings/location" className="text-fg-indigo">{t('admin.locationHubs.toSettings')}</Link>}
        </p>
      )}

      {data.pushDisabled && data.hubs.length > 0 && (
        <p className="text-fg-muted text-sm m-0">{t('admin.locationHubs.disabledHint')}</p>
      )}

      {!data.pushDisabled && (
        <div className="grid gap-2">
          {data.hubs.map(h => {
            const busy = push.isPending && push.variables === h.hubId
            const canPush = h.hubStatus !== 'rejected'
            let status: React.ReactNode
            let action: React.ReactNode = null
            if (h.hubStatus === 'pending') {
              status = <span className="text-fg-warning-soft">{t('admin.locationHubs.hubPending')}</span>
            } else if (h.hubStatus === 'rejected') {
              status = <span className="text-fg-danger">{t('admin.locationHubs.hubRejected')}</span>
            } else if (h.hubStatus === 'new' && (h.state === 'queued' || h.state === 'notInHub')) {
              status = <span className="text-fg-warning-soft">{t('admin.locationHubs.notRegistered')}</span>
            } else if (h.state === 'notInHub') {
              status = <span className="text-fg-soft">{t('admin.locationHubs.notInHub')}</span>
            } else if (h.state === 'queued') {
              status = <span className="text-fg-info-soft">{t('admin.locationHubs.queued')}</span>
            } else if (h.state === 'withdrawing') {
              status = <span className="text-fg-soft">{t('admin.locationHubs.withdrawing')}</span>
            } else if (h.state === 'inHub') {
              status = <span className="text-fg-success-bright">{t('admin.locationHubs.inHub', { version: h.hubVersion ?? 1, date: fmt(h.pushedAt) })}</span>
            } else if (h.state === 'merged') {
              status = <span className="text-fg-success-bright">{t('admin.locationHubs.merged')}</span>
            } else if (h.state === 'removed') {
              status = <span className="text-fg-warning-soft">{t('admin.locationHubs.removed')}</span>
            } else if (h.state === 'error') {
              status = <span className="text-fg-danger">{t('admin.locationHubs.error')}</span>
            }
            if (canPush && h.state !== 'queued' && h.state !== 'withdrawing')
              action = (
                <button className={h.state === 'notInHub' ? `${smallBtn} bg-[#4466ff] border-[#4466ff] text-white` : smallBtn}
                  disabled={busy} onClick={() => push.mutate(h.hubId)}>
                  {busy ? t('admin.locationHubs.pushing')
                    : h.state === 'notInHub' ? t('admin.locationHubs.pushTo', { hub: h.hubName })
                    : t('admin.locationHubs.pushAgain')}
                </button>
              )
            return (
              <div key={h.hubId} className="flex flex-wrap justify-between items-center gap-2 bg-ac-sunken border border-ac-line-soft rounded px-4 py-[0.6rem]">
                <div className="min-w-0 text-sm">
                  <a href={h.hubUrl} target="_blank" rel="noopener noreferrer" className="font-semibold text-fg-strong no-underline">{h.hubName}</a>
                  <span className="ml-2">{status}</span>
                  {h.hubUri && (h.state === 'inHub' || h.state === 'merged') && (
                    <a href={h.hubUri} target="_blank" rel="noopener noreferrer" className="ml-2 text-fg-indigo text-xs">{t('admin.locationHubs.showInHub')}</a>
                  )}
                  {(h.lastError || h.hubError) && (
                    <p className="text-fg-danger text-xs mt-1 mb-0 break-words">{h.lastError || h.hubError}
                      {h.nextAttemptAt && h.state === 'queued' ? ` · ${t('admin.locationHubs.nextAttempt', { date: fmt(h.nextAttemptAt) })}` : ''}</p>
                  )}
                  {h.unclear && h.hubStatus === 'active' && (
                    <p className="text-fg-warning-soft text-xs mt-1 mb-0" data-hub-unclear>{t('admin.locationHubs.unclear')}</p>
                  )}
                  {!h.autoPush && h.hubStatus === 'active' && <p className="text-fg-muted text-xs mt-1 mb-0">{t('admin.locationHubs.manualOnly')}</p>}
                </div>
                {action}
                {(h.variants ?? []).length > 0 && (
                  <div className="basis-full grid gap-2 mt-1" data-variants>
                    {/* Vorrang des eigenen Datensatzes beim Hub: abgeben (der nächste rückt nach) oder wieder beanspruchen */}
                    {(h.ownHistorizedInto || (h.variants ?? []).some(v => !v.historizedInto)) && (
                      <div className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 rounded border border-ac-line-soft" data-own-priority>
                        <p className="m-0 text-sm text-fg-strong min-w-0">
                          {h.ownIsCurrent && <span className="mr-2 text-[11px] px-1.5 py-[1px] rounded bg-[#1a6b1a] text-white font-semibold">{t('admin.locationVariants.currentBadge')}</span>}
                          {t(h.ownHistorizedInto ? 'admin.locationVariants.ownHistorized' : h.ownIsCurrent ? 'admin.locationVariants.ownCurrent' : 'admin.locationVariants.ownWaiting')}
                        </p>
                        {h.ownHistorizedInto ? (
                          <button className={smallBtn} disabled={historize.isPending} data-variant-unhistorize
                            onClick={() => historize.mutate({ hubId: h.hubId, into: null })}>{t('admin.locationVariants.unhistorize')}</button>
                        ) : (
                          <button className={smallBtn} disabled={historize.isPending} data-variant-historize title={t('admin.locationVariants.historizeHint', { hub: h.hubName })}
                            onClick={async () => {
                              // into: für Hubs vor 0.8.0, die noch ein Ziel verlangen; neuere bestimmen selbst, wer nachrückt
                              const next = (h.variants ?? []).find(v => !v.historizedInto)
                              if (next && await confirm(t('admin.locationVariants.historizeConfirm', { hub: h.hubName }))) historize.mutate({ hubId: h.hubId, into: next.recordId })
                            }}>
                            {t('admin.locationVariants.historize')}</button>
                        )}
                      </div>
                    )}
                    {(h.variants ?? []).map(v => (
                      <div key={v.recordId} data-variant={v.recordId}
                        className={`flex flex-wrap items-center justify-between gap-2 rounded px-3 py-2 border ${v.isNew
                          ? 'bg-ac-indigo-bg border-ac-accent'
                          : 'bg-ac-raised border-ac-line-soft'}`}>
                        <p className="m-0 text-sm text-fg-strong min-w-0">
                          {v.isNew && <span className="mr-2 text-[11px] px-1.5 py-[1px] rounded bg-[#4466ff] text-white font-semibold" data-variant-new>{t('admin.locationVariants.newBadge')}</span>}
                          {v.current && <span className="mr-2 text-[11px] px-1.5 py-[1px] rounded bg-[#1a6b1a] text-white font-semibold" data-variant-current>{t('admin.locationVariants.currentBadge')}</span>}
                          {v.historizedInto && <span className="mr-2 text-[11px] px-1.5 py-[1px] rounded bg-ac-line text-fg-normal" data-variant-historized>{t('admin.locationVariants.historizedBadge')}</span>}
                          {t(v.current ? 'admin.locationVariants.noticeCurrent' : 'admin.locationVariants.notice', { by: variantBy(v, h.hubName), hub: h.hubName, date: fmt(v.updatedAt) })}
                        </p>
                        <span className="flex flex-wrap gap-2">
                          <button className={smallBtn} onClick={() => setVariantOpen({ hub: h, variant: v })} data-variant-open>{t('admin.locationVariants.compare')}</button>
                          {v.copyLocationId && onOpenLocation && (
                            <button className={smallBtn} onClick={() => onOpenLocation(v.copyLocationId!)}>{t('admin.locationVariants.openCopy')}</button>
                          )}
                          {v.isNew && (
                            <button className={smallBtn} disabled={dismiss.isPending} data-variant-dismiss
                              onClick={() => dismiss.mutate({ hubId: h.hubId, recordId: v.recordId })}>{t('admin.locationVariants.dismiss')}</button>
                          )}
                        </span>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            )
          })}
        </div>
      )}
      {!data.pushDisabled && data.skippedDocuments > 0 && (
        <p className="text-fg-muted text-xs mt-2 mb-0">{t('admin.locationHubs.skippedDocuments', { count: data.skippedDocuments })}</p>
      )}
      {!data.pushDisabled && data.missingRights > 0 && (
        <p className="text-fg-warning-dim text-xs mt-2 mb-0">{t('admin.locationHubs.missingRights', { count: data.missingRights })}</p>
      )}
      {!data.pushDisabled && !data.coordinates && (
        <p className="text-fg-muted text-xs mt-2 mb-0">{t('admin.locationHubs.noCoordinates')}</p>
      )}
      {push.isError && <p className="text-fg-danger text-sm mt-2 mb-0">{t('admin.locationHubs.pushFailed')}</p>}
      {historize.isError && <p className="text-fg-danger text-sm mt-2 mb-0" data-historize-error>
        {(historize.error as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.locationVariants.failed')}</p>}
      {variantOpen && (
        <VariantDialog locationId={locationId} hubId={variantOpen.hub.hubId} hubName={variantOpen.hub.hubName} variant={variantOpen.variant}
          onClose={() => { setVariantOpen(null); refreshNotices() }}
          onChanged={() => { refreshNotices(); qc.invalidateQueries({ queryKey: ['location-areas', locationId] }); onPulled?.() }}
          onCopied={id => { setVariantOpen(null); refreshNotices(); onOpenLocation?.(id) }} />
      )}
    </section>
  )
}
