import { useEffect, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useAuth } from '../../context/AuthContext'
import { PullDialog } from './LocationHubDialogs'

interface HubState {
  hubId: string; hubName: string; hubUrl: string; hubStatus: 'new' | 'pending' | 'active' | 'rejected'; hubError?: string | null
  autoPush: boolean
  state: 'notInHub' | 'queued' | 'inHub' | 'merged' | 'removed' | 'error' | 'disabled' | 'withdrawing'
  hubVersion?: number | null; hubUri?: string | null; pushedAt?: string | null; changedAt?: string | null
  lastError?: string | null; nextAttemptAt?: string | null
  /** Hub gerade nicht erreichbar oder Antwort unklar: der Stand ist der letzte bekannte. */
  unclear?: boolean
}
interface Pulled { hubId: string; hubName?: string | null; hubUrl?: string | null; recordId: string; uri?: string | null; pulledAt?: string | null; eventProtected: boolean }
interface HubsResponse { pulled: Pulled | null; pushDisabled: boolean; skippedDocuments: number; missingRights: number; coordinates: { lat: number; lng: number } | null; hubs: HubState[] }

const smallBtn = "px-3 py-1 bg-[color:var(--ac-2a2a3a,#2a2a3a)] border border-[color:var(--ac-444466,#444466)] rounded text-[color:var(--acf-ddddee,#ddddee)] text-xs font-semibold cursor-pointer disabled:opacity-50"

/** Stand einer Location auf den angebundenen Location-Hubs (z. B. larp-locations.eu), mit „Push to …“. Von einem Hub übernommene
 * Locations zeigen ihre Herkunft und „Neu ziehen“; sie werden nie gepusht, Änderungen meldet die Orga beim Hub (Infofeld). */
export default function LocationHubPanel({ locationId, onPulled }: { locationId: string; onPulled?: () => void }) {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const { isAdmin } = useAuth()
  const key = ['location-hubs-state', locationId]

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
      setTimeout(() => qc.invalidateQueries({ queryKey: key }), 300)
  }), [qc, locationId])

  const push = useMutation({
    mutationFn: (hubId: string) => apiClient.post<HubState>(`/locations/${locationId}/hubs/${hubId}/push`).then(r => r.data),
    onSettled: () => qc.invalidateQueries({ queryKey: key }),
  })
  const setPush = useMutation({
    mutationFn: (disabled: boolean) => apiClient.put(`/locations/${locationId}/hub-push`, { disabled }),
    onSettled: () => qc.invalidateQueries({ queryKey: key }),
  })

  const fmt = (s?: string | null) => s ? new Date(s).toLocaleString(i18n.language, { dateStyle: 'short', timeStyle: 'short' }) : ''
  const [repull, setRepull] = useState(false)

  if (isLoading || !data) return null

  if (data.pulled) {
    const p = data.pulled
    const hubName = p.hubName ?? 'Larp-Locations'
    return (
      <section className="bg-[color:var(--ac-1a1a24,#1a1a24)] rounded-lg p-5 mb-6 border border-[color:var(--ac-333355,#333355)]" data-pulled-panel>
        <div className="flex flex-wrap justify-between items-center gap-3 mb-2">
          <h3 className="m-0 text-[color:var(--acf-aaaabb,#aaaabb)]">{t('admin.locationPull.panelTitle', { hub: hubName })}</h3>
          <button className={smallBtn} onClick={() => setRepull(true)} data-repull>{t('admin.locationPull.repull')}</button>
        </div>
        <p className="text-sm text-[color:var(--acf-cccccc,#cccccc)] m-0">
          {t('admin.locationPull.pulledAt', { hub: hubName, date: fmt(p.pulledAt) })}
          {p.uri && <a href={p.uri} target="_blank" rel="noopener noreferrer" className="ml-2 text-[color:var(--acf-8888ff,#8888ff)] text-xs">{t('admin.locationHubs.showInHub')}</a>}
        </p>
        <p className="text-xs text-[color:var(--acf-9999aa,#9999aa)] mt-2 mb-0">{t('admin.locationPull.infoFieldHint', { hub: hubName })}</p>
        {p.eventProtected && <p className="text-xs text-[color:var(--acf-e0b040,#e0b040)] mt-2 mb-0">⚠ {t('admin.locationPull.eventWarningShort')}</p>}
        {repull && (
          <PullDialog hubId={p.hubId} hubName={hubName} recordId={p.recordId} locationId={locationId}
            onCancel={() => setRepull(false)}
            onDone={() => { setRepull(false); qc.invalidateQueries({ queryKey: key }); qc.invalidateQueries({ queryKey: ['location-areas', locationId] }); onPulled?.() }} />
        )}
      </section>
    )
  }

  return (
    <section className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-5 mb-6 border border-[color:var(--ac-333333,#333333)]">
      <div className="flex flex-wrap justify-between items-center gap-3 mb-3">
        <h3 className="m-0 text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locationHubs.panelTitle')}</h3>
        <label className="flex items-center gap-2 text-sm cursor-pointer">
          <input type="checkbox" checked={!data.pushDisabled} disabled={setPush.isPending}
            onChange={e => setPush.mutate(!e.target.checked)} />
          {t('admin.locationHubs.pushEnabled', { hub: data.hubs[0]?.hubName ?? 'Larp-Locations' })}
        </label>
      </div>

      {data.hubs.length === 0 && (
        <p className="text-[color:var(--acf-888888,#888888)] text-sm m-0">
          {t('admin.locationHubs.noHubs')}{' '}
          {isAdmin && <Link to="/admin/settings/location" className="text-[color:var(--acf-8888ff,#8888ff)]">{t('admin.locationHubs.toSettings')}</Link>}
        </p>
      )}

      {data.pushDisabled && data.hubs.length > 0 && (
        <p className="text-[color:var(--acf-888888,#888888)] text-sm m-0">{t('admin.locationHubs.disabledHint')}</p>
      )}

      {!data.pushDisabled && (
        <div className="grid gap-2">
          {data.hubs.map(h => {
            const busy = push.isPending && push.variables === h.hubId
            const canPush = h.hubStatus !== 'rejected'
            let status: React.ReactNode
            let action: React.ReactNode = null
            if (h.hubStatus === 'pending') {
              status = <span className="text-[color:var(--acf-ffcc88,#ffcc88)]">{t('admin.locationHubs.hubPending')}</span>
            } else if (h.hubStatus === 'rejected') {
              status = <span className="text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.locationHubs.hubRejected')}</span>
            } else if (h.hubStatus === 'new' && (h.state === 'queued' || h.state === 'notInHub')) {
              status = <span className="text-[color:var(--acf-ffcc88,#ffcc88)]">{t('admin.locationHubs.notRegistered')}</span>
            } else if (h.state === 'notInHub') {
              status = <span className="text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locationHubs.notInHub')}</span>
            } else if (h.state === 'queued') {
              status = <span className="text-[color:var(--acf-88ccff,#88ccff)]">{t('admin.locationHubs.queued')}</span>
            } else if (h.state === 'withdrawing') {
              status = <span className="text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locationHubs.withdrawing')}</span>
            } else if (h.state === 'inHub') {
              status = <span className="text-[color:var(--acf-88ff88,#88ff88)]">{t('admin.locationHubs.inHub', { version: h.hubVersion ?? 1, date: fmt(h.pushedAt) })}</span>
            } else if (h.state === 'merged') {
              status = <span className="text-[color:var(--acf-88ff88,#88ff88)]">{t('admin.locationHubs.merged')}</span>
            } else if (h.state === 'removed') {
              status = <span className="text-[color:var(--acf-ffcc88,#ffcc88)]">{t('admin.locationHubs.removed')}</span>
            } else if (h.state === 'error') {
              status = <span className="text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.locationHubs.error')}</span>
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
              <div key={h.hubId} className="flex flex-wrap justify-between items-center gap-2 bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-2a2a2a,#2a2a2a)] rounded px-4 py-[0.6rem]">
                <div className="min-w-0 text-sm">
                  <a href={h.hubUrl} target="_blank" rel="noopener noreferrer" className="font-semibold text-[color:var(--acf-e8e8e8,#e8e8e8)] no-underline">{h.hubName}</a>
                  <span className="ml-2">{status}</span>
                  {h.hubUri && (h.state === 'inHub' || h.state === 'merged') && (
                    <a href={h.hubUri} target="_blank" rel="noopener noreferrer" className="ml-2 text-[color:var(--acf-8888ff,#8888ff)] text-xs">{t('admin.locationHubs.showInHub')}</a>
                  )}
                  {(h.lastError || h.hubError) && (
                    <p className="text-[color:var(--acf-ff8888,#ff8888)] text-xs mt-1 mb-0 break-words">{h.lastError || h.hubError}
                      {h.nextAttemptAt && h.state === 'queued' ? ` · ${t('admin.locationHubs.nextAttempt', { date: fmt(h.nextAttemptAt) })}` : ''}</p>
                  )}
                  {h.unclear && h.hubStatus === 'active' && (
                    <p className="text-[color:var(--acf-ffcc88,#ffcc88)] text-xs mt-1 mb-0" data-hub-unclear>{t('admin.locationHubs.unclear')}</p>
                  )}
                  {!h.autoPush && h.hubStatus === 'active' && <p className="text-[color:var(--acf-777777,#777777)] text-xs mt-1 mb-0">{t('admin.locationHubs.manualOnly')}</p>}
                </div>
                {action}
              </div>
            )
          })}
        </div>
      )}
      {!data.pushDisabled && data.skippedDocuments > 0 && (
        <p className="text-[color:var(--acf-777777,#777777)] text-xs mt-2 mb-0">{t('admin.locationHubs.skippedDocuments', { count: data.skippedDocuments })}</p>
      )}
      {!data.pushDisabled && data.missingRights > 0 && (
        <p className="text-[color:var(--acf-c9a227,#c9a227)] text-xs mt-2 mb-0">{t('admin.locationHubs.missingRights', { count: data.missingRights })}</p>
      )}
      {!data.pushDisabled && !data.coordinates && (
        <p className="text-[color:var(--acf-777777,#777777)] text-xs mt-2 mb-0">{t('admin.locationHubs.noCoordinates')}</p>
      )}
      {push.isError && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm mt-2 mb-0">{t('admin.locationHubs.pushFailed')}</p>}
    </section>
  )
}
