import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import { useIsMobile } from '../../hooks/useIsMobile'
import { uiLocale } from '../../utils/format'

// Verwaltung der Check-In-App (Schnittstelle v2) in der Web-Check-In-Ansicht — nur mit dem Recht
// "Check-In-Konflikte lösen": Geräte der Veranstaltung, zurückgehaltene Offline-Aktionen, Protokoll.

interface Device {
  id: string
  name: string
  createdAt: string
  lastSeenAt?: string | null
  revokedAt?: string | null
  createdBy?: string | null
  users: { name?: string | null; lastSessionAt: string }[]
  operations: number
  conflicts: number
  rejected: number
}

interface Conflict {
  id: string
  code: string
  message: string
  status: 'Open' | 'Applied' | 'Discarded'
  createdAt: string
  serverStateJson?: string | null
  resolvedAt?: string | null
  resolutionNote?: string | null
  operation: { id: string; type: string; payloadJson: string; clientTime: string; userId: string; device: string }
  userName?: string | null
  registration?: { id: string; ticketNumber?: number | null; firstName: string; lastName: string; status: string; checkedIn: boolean } | null
}

interface OperationLog {
  id: string
  type: string
  result: 'Applied' | 'Duplicate' | 'Conflict' | 'Rejected'
  code?: string | null
  message?: string | null
  offline: boolean
  clientTime: string
  receivedAt: string
  payloadJson: string
  // null = Vorgang in der Web-Ansicht
  device: string | null
  userName?: string | null
  // Hochgeladen mit der Anmeldung einer anderen Person (offline am selben Gerät)
  uploadedBy?: string | null
  registration?: { id: string; ticketNumber?: number | null; firstName: string; lastName: string } | null
}

const card = { background: 'var(--ac-surface)', border: '1px solid var(--ac-line-soft)', borderRadius: 8, padding: '1rem 1.25rem', marginBottom: '0.75rem' }
const btn = { padding: '0.4rem 0.9rem', borderRadius: 6, fontSize: '0.82rem', fontWeight: 600, cursor: 'pointer', background: 'var(--ac-line)', border: '1px solid var(--ac-line-strong)', color: 'var(--ac-fg-strong)' }
const goBtn = { ...btn, background: 'var(--ac-success-bg-strong)', border: '1px solid var(--ac-success-strong)', color: 'var(--ac-fg-success-bright)' }
const dangerBtn = { ...btn, background: 'var(--ac-danger-bg-strong)', border: '1px solid var(--ac-danger-strong)', color: 'var(--ac-fg-danger)' }
const muted = { color: 'var(--ac-fg-muted)', fontSize: '0.8rem' }

function useDateFormat() {
  useTranslation() // neu zeichnen, wenn die Sprache wechselt
  return (iso?: string | null) => iso ? new Date(iso).toLocaleString(uiLocale(), { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }) : '—'
}

function apiError(err: unknown, fallback: string) {
  return (err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? fallback
}

function regName(r?: { ticketNumber?: number | null; firstName: string; lastName: string } | null) {
  return r ? `${r.ticketNumber != null ? `#${r.ticketNumber} ` : ''}${r.firstName} ${r.lastName}` : null
}

// Lesbare Kurzfassung der Daten einer Operation (Feldänderungen, Beträge, Neuanmeldung)
function PayloadSummary({ type, payloadJson }: { type: string; payloadJson: string }) {
  const { t } = useTranslation()
  const money = (v: unknown) => Number(v ?? 0).toLocaleString(uiLocale(), { minimumFractionDigits: 2, maximumFractionDigits: 2 })
  let data: Record<string, unknown> = {}
  try { data = JSON.parse(payloadJson) ?? {} } catch { /* leer */ }
  if (type === 'SetFields' && data.fields && typeof data.fields === 'object') {
    return (
      <ul className="mt-1 mx-0 mb-0 pl-[1.1rem] text-[length:0.82rem] text-fg-normal">
        {Object.entries(data.fields as Record<string, { old?: string | null; new?: string | null }>).map(([field, v]) => (
          <li key={field}>{t(`admin.checkInApp.fields.${field}`, { defaultValue: field })}: <s className="text-fg-muted">{v.old || '—'}</s> → {v.new || '—'}</li>
        ))}
      </ul>
    )
  }
  if (type === 'MarkPaid' && typeof data.amount === 'number')
    return <div className="text-[length:0.82rem] text-fg-normal">{t('admin.checkInApp.amount', { amount: money(data.amount) })}{data.waiveSurcharge ? ` · ${t('admin.checkInApp.surchargeWaived')}` : ''}</div>
  if (type === 'CheckOut' && typeof data.depositReturned === 'number')
    return <div className="text-[length:0.82rem] text-fg-normal">{t('admin.checkInApp.depositReturned', { amount: money(data.depositReturned) })}{data.depositNote ? ` · ${String(data.depositNote)}` : ''}</div>
  if (type === 'CreateWalkIn')
    return <div className="text-[length:0.82rem] text-fg-normal">{String(data.firstName ?? '')} {String(data.lastName ?? '')}{data.payment ? ` · ${t('admin.checkInApp.amount', { amount: money((data.payment as { amount?: number }).amount) })}` : ''}</div>
  return null
}

export function DevicesPanel({ slug }: { slug: string }) {
  const { t } = useTranslation()
  const { confirm, alert } = useDialogs()
  const qc = useQueryClient()
  const fmt = useDateFormat()
  const { data: devices = [], isLoading } = useQuery({
    queryKey: ['checkin-devices', slug],
    queryFn: () => apiClient.get<Device[]>(`/checkin/v2/events/${slug}/devices`).then(r => r.data),
    refetchInterval: 30_000,
  })
  const revoke = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/checkin/v2/events/${slug}/devices/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['checkin-devices', slug] }),
    onError: err => alert(apiError(err, t('admin.eventCheckIn.actionFailed'))),
  })

  if (isLoading) return <p style={muted}>{t('admin.common.loading')}</p>
  if (devices.length === 0) return <p style={muted}>{t('admin.checkInApp.noDevices')}</p>

  return (
    <div>
      <p style={{ ...muted, marginBottom: '1rem' }}>{t('admin.checkInApp.devicesHint')}</p>
      {devices.map(d => (
        <div key={d.id} style={{ ...card, opacity: d.revokedAt ? 0.6 : 1 }}>
          <div className="flex items-center gap-3 flex-wrap">
            <strong className="text-fg-strong text-[length:1rem]">{d.name}</strong>
            {d.revokedAt
              ? <span className="text-[length:0.72rem] text-fg-danger border border-ac-danger-solid/27 rounded-[10px] py-[0.1rem] px-2">{t('admin.checkInApp.revokedAt', { date: fmt(d.revokedAt) })}</span>
              : <span style={muted}>{t('admin.checkInApp.lastSeen', { date: fmt(d.lastSeenAt) })}</span>}
            {!d.revokedAt && (
              <button style={{ ...dangerBtn, marginLeft: 'auto' }} disabled={revoke.isPending}
                onClick={async () => { if (await confirm({ message: t('admin.checkInApp.revokeConfirm', { name: d.name }), danger: true })) revoke.mutate(d.id) }}>
                {t('admin.checkInApp.revoke')}
              </button>
            )}
          </div>
          <div style={{ ...muted, marginTop: '0.4rem' }}>
            {t('admin.checkInApp.deviceMeta', { date: fmt(d.createdAt), name: d.createdBy ?? '—', ops: d.operations, conflicts: d.conflicts, rejected: d.rejected })}
          </div>
          {d.users.length > 0 && (
            <div style={{ ...muted, marginTop: '0.25rem' }}>
              {t('admin.checkInApp.deviceUsers')}: {d.users.map(u => `${u.name ?? '—'} (${fmt(u.lastSessionAt)})`).join(', ')}
            </div>
          )}
        </div>
      ))}
    </div>
  )
}

export function ConflictsPanel({ slug }: { slug: string }) {
  const { t } = useTranslation()
  const { alert } = useDialogs()
  const qc = useQueryClient()
  const fmt = useDateFormat()
  const [showResolved, setShowResolved] = useState(false)
  const [notes, setNotes] = useState<Record<string, string>>({})
  const { data: conflicts = [], isLoading } = useQuery({
    queryKey: ['checkin-conflicts', slug, showResolved],
    queryFn: () => apiClient.get<Conflict[]>(`/checkin/v2/events/${slug}/conflicts${showResolved ? '' : '?status=Open'}`).then(r => r.data),
    refetchInterval: 30_000,
  })
  const resolve = useMutation({
    mutationFn: ({ id, action }: { id: string; action: 'apply' | 'discard' }) =>
      apiClient.post(`/checkin/v2/events/${slug}/conflicts/${id}/resolve`, { action, note: notes[id] || null }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['checkin-conflicts', slug] })
      qc.invalidateQueries({ queryKey: ['checkin-conflict-count', slug] })
      qc.invalidateQueries({ queryKey: ['checkin-participants', slug] })
    },
    onError: err => alert(apiError(err, t('admin.eventCheckIn.actionFailed'))),
  })

  const sorted = [...conflicts].sort((a, b) => (a.status === 'Open' ? 0 : 1) - (b.status === 'Open' ? 0 : 1) || b.createdAt.localeCompare(a.createdAt))

  return (
    <div>
      <div className="flex items-center gap-4 mb-4 flex-wrap">
        <p style={{ ...muted, margin: 0, flex: '1 1 260px' }}>{t('admin.checkInApp.conflictsHint')}</p>
        <label className="flex items-center gap-[0.4rem] text-[length:0.82rem] text-fg-soft">
          <input type="checkbox" checked={showResolved} onChange={e => setShowResolved(e.target.checked)} />
          {t('admin.checkInApp.showResolved')}
        </label>
      </div>
      {isLoading && <p style={muted}>{t('admin.common.loading')}</p>}
      {!isLoading && sorted.length === 0 && <p style={muted}>{t('admin.checkInApp.noConflicts')}</p>}
      {sorted.map(c => {
        const title = regName(c.registration) ?? t('admin.checkInApp.walkInTitle')
        return (
          <div key={c.id} style={{ ...card, borderColor: c.status === 'Open' ? 'var(--ac-warning-line)' : 'var(--ac-line-soft)' }}>
            <div className="flex items-center gap-3 flex-wrap">
              <strong className="text-fg-strong">{title}</strong>
              <span className="text-[length:0.72rem] text-fg-warning-bright border border-ac-warning-light/27 bg-ac-warning-light/13 rounded-[10px] py-[0.1rem] px-2">
                {t(`admin.checkInApp.codes.${c.code}`, { defaultValue: c.code })}
              </span>
              <span style={muted}>{t(`admin.checkInApp.types.${c.operation.type}`, { defaultValue: c.operation.type })}</span>
            </div>
            <div className="text-fg-normal text-[length:0.88rem] mt-[0.4rem]">{c.message}</div>
            <PayloadSummary type={c.operation.type} payloadJson={c.operation.payloadJson} />
            <div style={{ ...muted, marginTop: '0.4rem' }}>
              {t('admin.checkInApp.conflictMeta', { date: fmt(c.operation.clientTime), device: c.operation.device, name: c.userName ?? '—' })}
            </div>
            {c.status === 'Open' ? (
              <div className="flex gap-2 mt-3 flex-wrap items-center">
                <input placeholder={t('admin.checkInApp.notePlaceholder')} value={notes[c.id] ?? ''}
                  onChange={e => setNotes(n => ({ ...n, [c.id]: e.target.value }))}
                  className="flex-[1_1_220px] py-[0.4rem] px-[0.6rem] rounded-[6px] bg-ac-bg! border! border-ac-line! text-fg-strong! text-[length:0.85rem]!" />
                <button style={goBtn} disabled={resolve.isPending} onClick={() => resolve.mutate({ id: c.id, action: 'apply' })}>
                  {c.code === 'DoubleCheckIn' ? t('admin.checkInApp.acknowledge') : t('admin.checkInApp.apply')}
                </button>
                <button style={btn} disabled={resolve.isPending} onClick={() => resolve.mutate({ id: c.id, action: 'discard' })}>
                  {t('admin.checkInApp.discard')}
                </button>
              </div>
            ) : (
              <div style={{ ...muted, marginTop: '0.5rem' }}>
                {t(c.status === 'Applied' ? 'admin.checkInApp.resolvedApplied' : 'admin.checkInApp.resolvedDiscarded', { date: fmt(c.resolvedAt) })}
                {c.resolutionNote && ` — „${c.resolutionNote}“`}
              </div>
            )}
          </div>
        )
      })}
    </div>
  )
}

const RESULT_COLOR: Record<string, string> = { Applied: 'var(--ac-fg-success-bright)', Duplicate: 'var(--ac-fg-info)', Conflict: 'var(--ac-fg-warning-bright)', Rejected: 'var(--ac-fg-danger)' }

export function OperationLogPanel({ slug }: { slug: string }) {
  const { t } = useTranslation()
  const fmt = useDateFormat()
  const isMobile = useIsMobile()
  const [filter, setFilter] = useState('')
  const { data: ops = [], isLoading } = useQuery({
    queryKey: ['checkin-operations', slug],
    queryFn: () => apiClient.get<OperationLog[]>(`/checkin/v2/events/${slug}/operations?limit=500`).then(r => r.data),
    refetchInterval: 30_000,
  })
  const s = filter.trim().toLowerCase()
  const device = (o: OperationLog) => o.device ?? t('admin.checkInApp.webDevice')
  const shown = s ? ops.filter(o => `${regName(o.registration) ?? ''} ${device(o)} ${o.userName ?? ''}`.toLowerCase().includes(s)) : ops
  const cols = '110px 1fr 150px 150px 150px'

  // Bausteine einer Zeile, auf dem Handy als Karte angeordnet
  const time = (o: OperationLog) => <>{fmt(o.clientTime)}{o.offline && <span title={t('admin.checkInApp.offlineHint')} className="ml-[4px] text-fg-info">⚡</span>}</>
  const action = (o: OperationLog) => <>
    {t(`admin.checkInApp.types.${o.type}`, { defaultValue: o.type })}
    {regName(o.registration) && <span className="text-fg-soft"> · {regName(o.registration)}</span>}
  </>
  const result = (o: OperationLog) => <>
    {t(`admin.checkInApp.results.${o.result}`, { defaultValue: o.result })}
    {o.code && (o.result !== 'Applied' || o.code === 'ResolvedApplied') && <div style={{ ...muted, fontSize: '0.75rem' }}>{t(`admin.checkInApp.codes.${o.code}`, { defaultValue: o.code })}</div>}
  </>
  const uploaded = (o: OperationLog) => o.uploadedBy && <div style={{ ...muted, fontSize: '0.75rem' }}>{t('admin.checkInApp.uploadedBy', { name: o.uploadedBy })}</div>

  return (
    <div>
      <div className="flex gap-4 items-center mb-4 flex-wrap">
        <p style={{ ...muted, margin: 0, flex: '1 1 260px' }}>{t('admin.checkInApp.logHint')}</p>
        <input placeholder={t('admin.checkInApp.logFilter')} value={filter} onChange={e => setFilter(e.target.value)}
          className="py-[0.4rem] px-[0.6rem] rounded-[6px] bg-ac-surface! border! border-ac-line-soft! text-fg-strong! text-[length:0.85rem]!" style={{ width: isMobile ? '100%' : 240 }} />
      </div>
      {isLoading && <p style={muted}>{t('admin.common.loading')}</p>}
      {!isLoading && shown.length === 0 && <p style={muted}>{t('admin.checkInApp.noOperations')}</p>}
      {shown.length > 0 && isMobile && (
        // Handy: Karte je Aktion — Aktion und Person oben, Ergebnis rechts, darunter Zeit, Gerät und Person
        <div className="border border-ac-line-soft rounded-[8px] overflow-hidden">
          {shown.map(o => (
            <div key={o.id} className="py-[0.6rem] px-[0.85rem] border-b border-b-ac-overlay text-[length:0.84rem]">
              <div className="grid grid-cols-[minmax(0,1fr)_auto] gap-3 [align-items:start]">
                <span className="text-fg-strong wrap-anywhere">{action(o)}</span>
                <span className="text-right" style={{ color: RESULT_COLOR[o.result] ?? 'var(--ac-fg-soft)' }} title={o.message ?? undefined}>{result(o)}</span>
              </div>
              <PayloadSummary type={o.type} payloadJson={o.payloadJson} />
              <div style={{ ...muted, marginTop: '0.3rem', overflowWrap: 'anywhere' }}>
                {time(o)} · {device(o)} · {o.userName ?? '—'}
              </div>
              {uploaded(o)}
            </div>
          ))}
        </div>
      )}
      {shown.length > 0 && !isMobile && (
        <div className="border border-ac-line-soft rounded-[8px] overflow-hidden">
          <div className="grid gap-2 py-2 px-4 bg-ac-raised border-b border-b-ac-line-soft text-[length:0.75rem] font-semibold text-fg-muted uppercase" style={{ gridTemplateColumns: cols }}>
            <span>{t('admin.checkInApp.colTime')}</span>
            <span>{t('admin.checkInApp.colAction')}</span>
            <span>{t('admin.checkInApp.colResult')}</span>
            <span>{t('admin.checkInApp.colDevice')}</span>
            <span>{t('admin.checkInApp.colUser')}</span>
          </div>
          {shown.map(o => (
            <div key={o.id} className="grid gap-2 py-2 px-4 border-b border-b-ac-overlay text-[length:0.84rem] [align-items:start]" style={{ gridTemplateColumns: cols }}>
              <span className="text-fg-soft">{time(o)}</span>
              <span className="text-fg-strong">
                {action(o)}
                <PayloadSummary type={o.type} payloadJson={o.payloadJson} />
              </span>
              <span style={{ color: RESULT_COLOR[o.result] ?? 'var(--ac-fg-soft)' }} title={o.message ?? undefined}>{result(o)}</span>
              <span style={{ color: o.device ? 'var(--ac-fg-soft)' : 'var(--ac-fg-info)' }}>{device(o)}</span>
              <span className="text-fg-soft">
                {o.userName ?? '—'}
                {uploaded(o)}
              </span>
            </div>
          ))}
        </div>
      )}
    </div>
  )
}

// Anzahl offener Konflikte für den Reiter
export function useOpenConflictCount(slug: string | undefined, enabled: boolean) {
  return useQuery({
    queryKey: ['checkin-conflict-count', slug],
    queryFn: () => apiClient.get<Conflict[]>(`/checkin/v2/events/${slug}/conflicts?status=Open`).then(r => r.data.length),
    enabled: !!slug && enabled,
    refetchInterval: 60_000,
  })
}
