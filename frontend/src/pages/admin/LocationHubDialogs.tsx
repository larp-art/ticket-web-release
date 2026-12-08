import { useEffect, useState } from 'react'
import { useQuery, useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'

// Ziehen von Location-Hubs (Standard larp-locations.eu): Liste mit Suche, "Alle ziehen", Abgleich beim Anlegen und die Rückfrage
// je Feld, wenn Hub und Instanz voneinander abweichen. Server: LocationHubsController / LocationHubPull.

export interface HubSource { id: string; name: string; baseUrl: string; status: string; hasApiKey: boolean }
export interface HubItem {
  recordId: string; uri?: string | null; name: string; address?: string | null; lat?: number | null; lng?: number | null
  types: number; maxCapacity?: number | null; areas: number; rooms: number; documents: number; updatedAt?: string | null
  source?: string | null; ownLocationId?: string | null; pulledLocationId?: string | null
}
export interface PullInput { name?: string; address?: string; description?: string; latitude?: number | null; longitude?: number | null }
interface FieldPlan { field: string; action: 'take' | 'conflict'; hub?: string | null; local?: string | null }
/** Beim Ziehen nicht übernommen: download = Feld bleibt beim alten Stand und kommt wieder, format = nur diese Datei fehlt. */
export interface PullIssue { field: string; name: string; reason: 'download' | 'format' }
interface PlanResponse { recordId: string; name: string; uri?: string | null; locationId?: string | null; eventProtected: boolean; conflicts: FieldPlan[]; updates: FieldPlan[] }

const btnCls = "px-4 py-2 bg-[#4466ff] text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-50"
const ghostCls = "px-4 py-2 bg-[color:var(--ac-2a2a2a,#2a2a2a)] border border-[color:var(--ac-444444,#444444)] rounded text-sm text-[color:var(--acf-cccccc,#cccccc)] cursor-pointer disabled:opacity-50"
const smallCls = "px-3 py-1 bg-[color:var(--ac-2a2a3a,#2a2a3a)] border border-[color:var(--ac-444466,#444466)] rounded text-[color:var(--acf-ddddee,#ddddee)] text-xs font-semibold cursor-pointer disabled:opacity-50"

/** Hubs zum Ziehen (eingeschaltet), Standard zuerst. */
export function useHubSources() {
  return useQuery({
    queryKey: ['location-hub-sources'],
    queryFn: () => apiClient.get<HubSource[]>('/location-hubs/sources').then(r => r.data),
    staleTime: 60_000,
  })
}

export function Modal({ title, onClose, children, wide, testId }: { title: string; onClose: () => void; children: React.ReactNode; wide?: boolean; testId?: string }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])
  return (
    <div className="fixed inset-0 z-[1000] flex items-center justify-center p-4" style={{ background: 'rgba(0,0,0,0.75)' }} data-dialog={testId}>
      <div className={`bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-333333,#333333)] rounded-xl w-full ${wide ? 'max-w-[760px]' : 'max-w-[560px]'} max-h-[90dvh] flex flex-col gap-4 p-5 sm:p-7`}>
        <div className="flex items-center justify-between gap-3">
          <h2 className="m-0 text-[17px] text-[color:var(--acf-eeeeee,#eeeeee)]">{title}</h2>
          <button onClick={onClose} aria-label="×" className="bg-transparent border-0 text-[color:var(--acf-666666,#666666)] text-[22px] leading-none cursor-pointer">×</button>
        </div>
        {children}
      </div>
    </div>
  )
}

export function PullIssues({ issues }: { issues: PullIssue[] }) {
  const { t } = useTranslation()
  return (
    <ul className="m-0 pl-5 text-sm text-[color:var(--acf-e0b040,#e0b040)]" data-pull-issues>
      {issues.map((i, n) => (
        <li key={n} className="break-words">{t(`admin.locationPull.issue.${i.reason}`, { field: t(`admin.locationPull.fields.${i.field}`), name: i.name })}</li>
      ))}
    </ul>
  )
}

/** Abweichende Felder einzeln entscheiden, dann ziehen. Ohne Konflikte zieht der Dialog sofort (neue Location) bzw. zeigt, was sich
 * ändert (gezogene Location). */
export function PullDialog({ hubId, hubName, recordId, input, locationId, onDone, onCancel }: {
  hubId: string; hubName: string; recordId: string; input?: PullInput; locationId?: string | null
  onDone: (locationId: string, created: boolean) => void; onCancel: () => void
}) {
  const { t } = useTranslation()
  const [choices, setChoices] = useState<Record<string, 'hub' | 'local'>>({})
  const { data: plan, error, isLoading } = useQuery({
    queryKey: ['location-hub-plan', hubId, recordId, locationId ?? null, input ?? null],
    queryFn: () => apiClient.post<PlanResponse>(`/location-hubs/${hubId}/records/${recordId}/plan`, { locationId, ...input }).then(r => r.data),
    gcTime: 0,
  })
  const apply = useMutation({
    mutationFn: () => apiClient.post<{ locationId: string; created: boolean; issues: PullIssue[] }>(`/location-hubs/${hubId}/records/${recordId}/apply`, { locationId, ...input, choices }).then(r => r.data),
    // Nicht alles übernommen: erst zeigen, was fehlt, dann weiter
    onSuccess: r => { if (r.issues.length === 0) onDone(r.locationId, r.created) },
  })
  const isUpdate = !!plan?.locationId
  // Neue Location ohne Abweichungen: gleich ziehen
  useEffect(() => {
    if (plan && !isUpdate && plan.conflicts.length === 0 && apply.status === 'idle') apply.mutate()
  }, [plan, isUpdate])   // eslint-disable-line react-hooks/exhaustive-deps

  const label = (f: string) => t(`admin.locationPull.fields.${f}`)
  const allDecided = (plan?.conflicts ?? []).every(c => choices[c.field])
  const nothingToDo = isUpdate && plan && plan.conflicts.length === 0 && plan.updates.length === 0

  if (apply.data && apply.data.issues.length > 0) {
    const { locationId: id, created, issues } = apply.data
    const done = () => onDone(id, created)
    return (
      <Modal title={t('admin.locationPull.incompleteTitle')} onClose={done} wide testId="pull-incomplete">
        <div className="overflow-y-auto flex flex-col gap-3">
          <PullIssues issues={issues} />
          <p className="text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)] m-0">{t('admin.locationPull.incompleteHint')}</p>
        </div>
        <div className="flex gap-3 flex-wrap justify-end border-t border-[color:var(--ac-222222,#222222)] pt-3">
          <button className={btnCls} onClick={done}>{t('admin.locations.close')}</button>
        </div>
      </Modal>
    )
  }

  return (
    <Modal title={isUpdate ? t('admin.locationPull.updateTitle', { hub: hubName }) : t('admin.locationPull.pullTitle', { hub: hubName })} onClose={onCancel} wide testId="pull">
      {isLoading && <p className="text-[color:var(--acf-888888,#888888)] text-sm m-0">{t('admin.locations.loading')}</p>}
      {error && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0">{errorText(error) ?? t('admin.locationPull.failed')}</p>}
      {plan && (
        <div className="overflow-y-auto flex flex-col gap-3">
          <p className="text-sm text-[color:var(--acf-cccccc,#cccccc)] m-0"><strong>{plan.name}</strong>
            {plan.uri && <a href={plan.uri} target="_blank" rel="noopener noreferrer" className="ml-2 text-[color:var(--acf-8888ff,#8888ff)] text-xs">{t('admin.locationHubs.showInHub')}</a>}</p>
          {plan.eventProtected && <p className="text-[color:var(--acf-e0b040,#e0b040)] text-sm m-0" data-event-warning>⚠ {t('admin.locationPull.eventWarning')}</p>}
          {nothingToDo && <p className="text-[color:var(--acf-88ff88,#88ff88)] text-sm m-0">{t('admin.locationPull.upToDate')}</p>}
          {plan.conflicts.length > 0 && (
            <>
              <p className="text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)] m-0">{isUpdate ? t('admin.locationPull.conflictsUpdate', { hub: hubName }) : t('admin.locationPull.conflictsNew', { hub: hubName })}</p>
              {plan.conflicts.map(c => (
                <div key={c.field} className="bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-2a2a2a,#2a2a2a)] rounded p-3" data-conflict={c.field}>
                  <p className="text-xs text-[color:var(--acf-888888,#888888)] m-0 mb-2 font-semibold uppercase tracking-wide">{label(c.field)}</p>
                  {(['local', 'hub'] as const).map(side => (
                    <label key={side} className="flex items-start gap-2 py-1 cursor-pointer">
                      <input type="radio" name={`c-${c.field}`} className="mt-[3px]" checked={choices[c.field] === side}
                        onChange={() => setChoices(x => ({ ...x, [c.field]: side }))} />
                      <span className="text-sm text-[color:var(--acf-dddddd,#dddddd)] min-w-0">
                        <span className="text-[color:var(--acf-888888,#888888)] text-xs block">{side === 'hub' ? hubName : isUpdate ? t('admin.locationPull.here') : t('admin.locationPull.yourInput')}</span>
                        <span className="break-words">{(side === 'hub' ? c.hub : c.local) || <em className="text-[color:var(--acf-666666,#666666)]">{t('admin.locationPull.empty')}</em>}</span>
                      </span>
                    </label>
                  ))}
                </div>
              ))}
            </>
          )}
          {isUpdate && plan.updates.length > 0 && (
            <div className="text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)]">
              <p className="m-0 mb-1">{t('admin.locationPull.autoUpdates', { hub: hubName })}</p>
              <ul className="m-0 pl-5">
                {plan.updates.map(u => <li key={u.field}><span className="text-[color:var(--acf-cccccc,#cccccc)]">{label(u.field)}:</span> <span className="break-words">{u.hub || t('admin.locationPull.empty')}</span></li>)}
              </ul>
            </div>
          )}
        </div>
      )}
      {apply.isError && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0">{errorText(apply.error) ?? t('admin.locationPull.failed')}</p>}
      <div className="flex gap-3 flex-wrap justify-end border-t border-[color:var(--ac-222222,#222222)] pt-3">
        <button className={ghostCls} onClick={onCancel}>{t('admin.locations.cancel')}</button>
        {plan && !nothingToDo && (isUpdate || plan.conflicts.length > 0) && (
          <button className={btnCls} disabled={!allDecided || apply.isPending} onClick={() => apply.mutate()} data-apply>
            {apply.isPending ? t('admin.locationPull.pulling') : t('admin.locationPull.apply')}
          </button>
        )}
      </div>
    </Modal>
  )
}

/** Liste der Locations auf dem Hub mit Suche; einzelne übernehmen oder alle ziehen. */
export function HubCatalogDialog({ onClose, onOpenLocation }: { onClose: () => void; onOpenLocation: (id: string) => void }) {
  const { t } = useTranslation()
  const { data: sources } = useHubSources()
  const [hubId, setHubId] = useState<string | null>(null)
  const [q, setQ] = useState('')
  const [pulling, setPulling] = useState<{ recordId: string; locationId?: string | null } | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const hub = sources?.find(s => s.id === hubId) ?? sources?.[0]

  const { data, isFetching, refetch } = useQuery({
    queryKey: ['location-hub-catalog', hub?.id],
    queryFn: () => apiClient.get<{ hubId: string; hubName: string; error?: string | null; total?: number; items: HubItem[] }>('/location-hubs/catalog',
      { params: { hubId: hub!.id } }).then(r => r.data),
    enabled: !!hub,
  })
  type PullAllResult = { created: number; updated: number; unchanged: number; own: number
    conflicts: { recordId: string; locationId: string; name: string; eventProtected: boolean; count: number }[]
    review: { recordId: string; name: string; address?: string | null; localLocationId: string; localName: string }[]
    incomplete: { recordId: string; locationId: string; name: string; issues: PullIssue[] }[] }
  const [result, setResult] = useState<PullAllResult | null>(null)
  const pullAll = useMutation({
    mutationFn: () => apiClient.post<PullAllResult>(`/location-hubs/${hub!.id}/pull-all`).then(r => r.data),
    onSuccess: r => { setResult(r); refetch() },
  })

  const needle = q.trim().toLowerCase()
  const items = (data?.items ?? []).filter(i => !needle || `${i.name} ${i.address ?? ''}`.toLowerCase().includes(needle))

  return (
    <Modal title={t('admin.locationPull.catalogTitle', { hub: hub?.name ?? 'Larp-Locations' })} onClose={onClose} wide testId="catalog">
      {sources && sources.length === 0 && <p className="text-[color:var(--acf-888888,#888888)] text-sm m-0">{t('admin.locationHubs.noHubs')}</p>}
      {hub && (
        <>
          <div className="flex gap-2 flex-wrap items-center">
            {sources && sources.length > 1 && (
              <select value={hub.id} onChange={e => { setHubId(e.target.value); setResult(null) }}
                className="bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded px-2 py-[7px] text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm">
                {sources.map(s => <option key={s.id} value={s.id}>{s.name}</option>)}
              </select>
            )}
            <input value={q} onChange={e => setQ(e.target.value)} placeholder={t('admin.locationPull.search')}
              className="flex-1 min-w-[200px] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded px-3 py-[7px] text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm" />
            <button className={smallCls} disabled={isFetching} onClick={() => refetch()}>{t('admin.locationPull.reload')}</button>
          </div>
          {data?.error && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0" data-catalog-error>{data.error}</p>}
          {result && (
            <div className="bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-2a3a2a,#2a3a2a)] rounded p-3 text-sm text-[color:var(--acf-cccccc,#cccccc)] flex flex-col gap-2" data-pull-all-result>
              <p className="m-0 text-[color:var(--acf-88ff88,#88ff88)]">{t('admin.locationPull.pullAllDone', { created: result.created, updated: result.updated, unchanged: result.unchanged, own: result.own })}</p>
              {result.incomplete.length > 0 && <p className="m-0">{t('admin.locationPull.pullAllIncomplete', { count: result.incomplete.length })}</p>}
              {result.incomplete.map(i => (
                <div key={i.recordId} data-incomplete={i.name}>
                  <span>{i.name}</span>
                  <PullIssues issues={i.issues} />
                </div>
              ))}
              {result.conflicts.length > 0 && <p className="m-0">{t('admin.locationPull.pullAllConflicts', { count: result.conflicts.length })}</p>}
              {result.conflicts.map(c => (
                <div key={c.recordId} className="flex items-center justify-between gap-2 flex-wrap">
                  <span>{c.name}{c.eventProtected && <span className="text-[color:var(--acf-e0b040,#e0b040)] text-xs ml-2">⚠ {t('admin.locationPull.eventShort')}</span>}</span>
                  <button className={smallCls} onClick={() => setPulling({ recordId: c.recordId, locationId: c.locationId })}>{t('admin.locationPull.resolve')}</button>
                </div>
              ))}
              {result.review.length > 0 && <p className="m-0">{t('admin.locationPull.pullAllReview', { count: result.review.length })}</p>}
              {result.review.map(r => (
                <div key={r.recordId} className="flex items-center justify-between gap-2 flex-wrap">
                  <span>{r.name} <span className="text-[color:var(--acf-777777,#777777)]">≈ {r.localName}</span></span>
                  <span className="flex gap-2">
                    <button className={smallCls} onClick={() => onOpenLocation(r.localLocationId)}>{t('admin.locationPull.openOwn')}</button>
                    <button className={smallCls} onClick={() => setPulling({ recordId: r.recordId })}>{t('admin.locationPull.pullAnyway')}</button>
                  </span>
                </div>
              ))}
            </div>
          )}
          <div className="overflow-y-auto flex-1 flex flex-col gap-2 min-h-[120px]">
            {isFetching && !data && <p className="text-[color:var(--acf-888888,#888888)] text-sm m-0">{t('admin.locations.loading')}</p>}
            {data && !data.error && <p className="text-[color:var(--acf-666666,#666666)] text-xs m-0">{t('admin.locationPull.count', { count: items.length, total: data.total ?? items.length })}</p>}
            {items.map(i => (
              <div key={i.recordId} className="flex items-start justify-between gap-3 bg-[color:var(--ac-111111,#111111)] rounded-lg px-4 py-[10px] border border-[color:var(--ac-2a2a2a,#2a2a2a)]" data-hub-item={i.name}>
                <div className="min-w-0">
                  <p className="m-0 font-semibold text-sm text-[color:var(--acf-e8e8e8,#e8e8e8)]">{i.name}</p>
                  {i.address && <p className="m-0 mt-[2px] text-xs text-[color:var(--acf-888888,#888888)]">{i.address}</p>}
                  <p className="m-0 mt-1 text-[11px] text-[color:var(--acf-555555,#555555)]">
                    {t('admin.locationPull.itemFacts', { areas: i.areas, rooms: i.rooms, documents: i.documents })}
                    {i.maxCapacity ? ` ${t('admin.locations.maxCapacitySuffix', { count: i.maxCapacity })}` : ''}
                    {i.source ? ` · ${i.source}` : ''}
                  </p>
                </div>
                <div className="flex flex-col items-end gap-1 shrink-0">
                  {i.ownLocationId ? (
                    <button className={smallCls} onClick={() => onOpenLocation(i.ownLocationId!)}>{t('admin.locationPull.own')}</button>
                  ) : i.pulledLocationId ? (
                    <>
                      <button className={smallCls} onClick={() => onOpenLocation(i.pulledLocationId!)}>{t('admin.locationPull.open')}</button>
                      <button className={smallCls} onClick={() => setPulling({ recordId: i.recordId, locationId: i.pulledLocationId })}>{t('admin.locationPull.repull')}</button>
                    </>
                  ) : (
                    <button className={`${smallCls} bg-[#4466ff] border-[#4466ff] text-white`} onClick={() => setPulling({ recordId: i.recordId })} data-pull-one>
                      {t('admin.locationPull.pullOne')}
                    </button>
                  )}
                </div>
              </div>
            ))}
          </div>
          {message && <p className="text-[color:var(--acf-88ff88,#88ff88)] text-sm m-0">{message}</p>}
          {pullAll.isError && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0">{errorText(pullAll.error) ?? t('admin.locationPull.failed')}</p>}
          <div className="flex gap-3 flex-wrap items-center border-t border-[color:var(--ac-222222,#222222)] pt-3">
            <button className={btnCls} disabled={!!data?.error || pullAll.isPending || !data} onClick={() => { setMessage(null); pullAll.mutate() }} data-pull-all>
              {pullAll.isPending ? t('admin.locationPull.pulling') : t('admin.locationPull.pullAll', { hub: hub.name })}
            </button>
            <span className="text-xs text-[color:var(--acf-777777,#777777)] flex-1 min-w-[200px]">{t('admin.locationPull.pullAllHint')}</span>
            <button className={ghostCls} onClick={onClose}>{t('admin.locations.close')}</button>
          </div>
        </>
      )}
      {pulling && hub && (
        <PullDialog hubId={hub.id} hubName={hub.name} recordId={pulling.recordId} locationId={pulling.locationId}
          onCancel={() => setPulling(null)}
          onDone={(id, created) => {
            setPulling(null)
            setMessage(created ? t('admin.locationPull.pulledNew') : t('admin.locationPull.pulledUpdate'))
            setResult(r => r && { ...r, conflicts: r.conflicts.filter(c => c.locationId !== id), incomplete: r.incomplete.filter(i => i.locationId !== id), review: r.review.filter(x => x.recordId !== pulling.recordId) })
            refetch()
            onOpenLocation(id)
          }} />
      )}
    </Modal>
  )
}

/** Abgleich beim Anlegen: gibt es die Location beim Hub schon? Dann fragen, ob übernommen werden soll; sonst "Push to …?". */
export function CreateLocationFlow({ input, onCreated, onCancel }: {
  input: PullInput; onCreated: (locationId: string) => void; onCancel: () => void
}) {
  const { t } = useTranslation()
  type MatchResponse = { hubId?: string | null; hubName?: string | null; available: boolean; error?: string | null
    candidates: { reason: 'address' | 'nearby' | 'name'; distanceMeters?: number | null; item: HubItem }[] }
  const { data: match, isLoading } = useQuery({
    queryKey: ['location-hub-match', input],
    queryFn: () => apiClient.post<MatchResponse>('/location-hubs/match', input).then(r => r.data),
    gcTime: 0,
  })
  const [step, setStep] = useState<'match' | 'push' | 'pull'>('match')
  const [record, setRecord] = useState<string | null>(null)
  const create = useMutation({
    mutationFn: (pushToHubs: boolean | null) => apiClient.post<{ id: string }>('/locations', {
      name: input.name, address: input.address || null, description: input.description || null,
      latitude: input.latitude ?? null, longitude: input.longitude ?? null, pushToHubs,
    }).then(r => r.data),
    onSuccess: r => onCreated(r.id),
  })
  const candidates = (match?.candidates ?? []).filter(c => !c.item.ownLocationId)
  const ownTwin = (match?.candidates ?? []).find(c => c.item.ownLocationId)
  const hubName = match?.hubName ?? 'Larp-Locations'

  // Kein Hub: wie früher direkt anlegen
  useEffect(() => {
    if (match && !match.hubId && create.status === 'idle') create.mutate(null)
  }, [match])   // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (match?.hubId && step === 'match' && candidates.length === 0) setStep('push')
  }, [match])   // eslint-disable-line react-hooks/exhaustive-deps

  if (isLoading || !match || !match.hubId) {
    return <Modal title={t('admin.locations.newLocationTitle')} onClose={onCancel}><p className="text-[color:var(--acf-888888,#888888)] text-sm m-0">{t('admin.locationPull.checking', { hub: hubName })}</p></Modal>
  }
  if (step === 'pull' && record) {
    return <PullDialog hubId={match.hubId} hubName={hubName} recordId={record} input={input} onCancel={() => setStep('match')} onDone={id => onCreated(id)} />
  }
  return (
    <Modal title={t('admin.locations.newLocationTitle')} onClose={onCancel} testId={step === 'match' ? 'match' : 'push-question'}>
      {step === 'match' && (
        <>
          <p className="text-sm text-[color:var(--acf-cccccc,#cccccc)] m-0">{t('admin.locationPull.matchIntro', { hub: hubName })}</p>
          <div className="flex flex-col gap-2 overflow-y-auto">
            {candidates.map(c => (
              <div key={c.item.recordId} className="flex items-start justify-between gap-3 bg-[color:var(--ac-111111,#111111)] rounded-lg px-4 py-[10px] border border-[color:var(--ac-2a2a2a,#2a2a2a)]" data-match={c.item.name}>
                <div className="min-w-0">
                  <p className="m-0 font-semibold text-sm text-[color:var(--acf-e8e8e8,#e8e8e8)]">{c.item.name}</p>
                  {c.item.address && <p className="m-0 mt-[2px] text-xs text-[color:var(--acf-888888,#888888)]">{c.item.address}</p>}
                  <p className="m-0 mt-1 text-[11px] text-[color:var(--acf-777777,#777777)]">
                    {t(`admin.locationPull.reason.${c.reason}`, { meters: c.distanceMeters ?? 0 })}
                    {' · '}{t('admin.locationPull.itemFacts', { areas: c.item.areas, rooms: c.item.rooms, documents: c.item.documents })}
                    {c.item.uri && <a href={c.item.uri} target="_blank" rel="noopener noreferrer" className="ml-2 text-[color:var(--acf-8888ff,#8888ff)]">{t('admin.locationHubs.showInHub')}</a>}
                  </p>
                </div>
                {c.item.pulledLocationId ? (
                  <button className={smallCls} onClick={() => onCreated(c.item.pulledLocationId!)}>{t('admin.locationPull.alreadyHere')}</button>
                ) : (
                  <button className={`${smallCls} bg-[#4466ff] border-[#4466ff] text-white shrink-0`} onClick={() => { setRecord(c.item.recordId); setStep('pull') }} data-take>
                    {t('admin.locationPull.takeThis')}
                  </button>
                )}
              </div>
            ))}
          </div>
          <div className="flex gap-3 flex-wrap justify-end border-t border-[color:var(--ac-222222,#222222)] pt-3">
            <button className={ghostCls} onClick={onCancel}>{t('admin.locations.cancel')}</button>
            <button className={ghostCls} onClick={() => setStep('push')} data-create-anyway>{t('admin.locationPull.createAnyway')}</button>
          </div>
        </>
      )}
      {step === 'push' && (
        <>
          {match.error && <p className="text-[color:var(--acf-e0b040,#e0b040)] text-sm m-0">{t('admin.locationPull.matchUnavailable', { hub: hubName })} {match.error}</p>}
          {ownTwin && <p className="text-[color:var(--acf-e0b040,#e0b040)] text-sm m-0">{t('admin.locationPull.ownTwin', { name: ownTwin.item.name })}</p>}
          <p className="text-sm text-[color:var(--acf-cccccc,#cccccc)] m-0">{t('admin.locationPull.pushQuestion', { hub: hubName })}</p>
          <p className="text-xs text-[color:var(--acf-777777,#777777)] m-0">{t('admin.locationPull.pushQuestionHint', { hub: hubName })}</p>
          {create.isError && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0">{errorText(create.error) ?? t('admin.locationPull.failed')}</p>}
          <div className="flex gap-3 flex-wrap justify-end border-t border-[color:var(--ac-222222,#222222)] pt-3">
            <button className={ghostCls} onClick={onCancel}>{t('admin.locations.cancel')}</button>
            <button className={ghostCls} disabled={create.isPending} onClick={() => create.mutate(false)} data-push-no>{t('admin.locationPull.pushNo')}</button>
            <button className={btnCls} disabled={create.isPending} onClick={() => create.mutate(true)} data-push-yes>{t('admin.locationHubs.pushTo', { hub: hubName })}</button>
          </div>
        </>
      )}
    </Modal>
  )
}
