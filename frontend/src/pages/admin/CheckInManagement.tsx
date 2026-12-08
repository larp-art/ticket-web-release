import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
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

const card = { background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 8, padding: '1rem 1.25rem', marginBottom: '0.75rem' }
const btn = { padding: '0.4rem 0.9rem', borderRadius: 6, fontSize: '0.82rem', fontWeight: 600, cursor: 'pointer', background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-444444,#444444)', color: 'var(--acf-e8e8e8,#e8e8e8)' }
const goBtn = { ...btn, background: 'var(--ac-1a3a1a,#1a3a1a)', border: '1px solid var(--ac-3a7a3a,#3a7a3a)', color: 'var(--acf-88ff88,#88ff88)' }
const dangerBtn = { ...btn, background: 'var(--ac-3a1a1a,#3a1a1a)', border: '1px solid var(--ac-7a3a3a,#7a3a3a)', color: 'var(--acf-ff8888,#ff8888)' }
const muted = { color: 'var(--acf-888888,#888888)', fontSize: '0.8rem' }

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
      <ul style={{ margin: '0.25rem 0 0', paddingLeft: '1.1rem', fontSize: '0.82rem', color: 'var(--acf-cccccc,#cccccc)' }}>
        {Object.entries(data.fields as Record<string, { old?: string | null; new?: string | null }>).map(([field, v]) => (
          <li key={field}>{t(`admin.checkInApp.fields.${field}`, { defaultValue: field })}: <s style={{ color: 'var(--acf-888888,#888888)' }}>{v.old || '—'}</s> → {v.new || '—'}</li>
        ))}
      </ul>
    )
  }
  if (type === 'MarkPaid' && typeof data.amount === 'number')
    return <div style={{ fontSize: '0.82rem', color: 'var(--acf-cccccc,#cccccc)' }}>{t('admin.checkInApp.amount', { amount: money(data.amount) })}{data.waiveSurcharge ? ` · ${t('admin.checkInApp.surchargeWaived')}` : ''}</div>
  if (type === 'CheckOut' && typeof data.depositReturned === 'number')
    return <div style={{ fontSize: '0.82rem', color: 'var(--acf-cccccc,#cccccc)' }}>{t('admin.checkInApp.depositReturned', { amount: money(data.depositReturned) })}{data.depositNote ? ` · ${String(data.depositNote)}` : ''}</div>
  if (type === 'CreateWalkIn')
    return <div style={{ fontSize: '0.82rem', color: 'var(--acf-cccccc,#cccccc)' }}>{String(data.firstName ?? '')} {String(data.lastName ?? '')}{data.payment ? ` · ${t('admin.checkInApp.amount', { amount: money((data.payment as { amount?: number }).amount) })}` : ''}</div>
  return null
}

export function DevicesPanel({ slug }: { slug: string }) {
  const { t } = useTranslation()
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
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.75rem', flexWrap: 'wrap' }}>
            <strong style={{ color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '1rem' }}>{d.name}</strong>
            {d.revokedAt
              ? <span style={{ fontSize: '0.72rem', color: 'var(--acf-ff8888,#ff8888)', border: '1px solid var(--ac-ff888844,#ff888844)', borderRadius: 10, padding: '0.1rem 0.5rem' }}>{t('admin.checkInApp.revokedAt', { date: fmt(d.revokedAt) })}</span>
              : <span style={muted}>{t('admin.checkInApp.lastSeen', { date: fmt(d.lastSeenAt) })}</span>}
            {!d.revokedAt && (
              <button style={{ ...dangerBtn, marginLeft: 'auto' }} disabled={revoke.isPending}
                onClick={() => { if (confirm(t('admin.checkInApp.revokeConfirm', { name: d.name }))) revoke.mutate(d.id) }}>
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
      <div style={{ display: 'flex', alignItems: 'center', gap: '1rem', marginBottom: '1rem', flexWrap: 'wrap' }}>
        <p style={{ ...muted, margin: 0, flex: '1 1 260px' }}>{t('admin.checkInApp.conflictsHint')}</p>
        <label style={{ display: 'flex', alignItems: 'center', gap: '0.4rem', fontSize: '0.82rem', color: 'var(--acf-999999,#999999)' }}>
          <input type="checkbox" checked={showResolved} onChange={e => setShowResolved(e.target.checked)} />
          {t('admin.checkInApp.showResolved')}
        </label>
      </div>
      {isLoading && <p style={muted}>{t('admin.common.loading')}</p>}
      {!isLoading && sorted.length === 0 && <p style={muted}>{t('admin.checkInApp.noConflicts')}</p>}
      {sorted.map(c => {
        const title = regName(c.registration) ?? t('admin.checkInApp.walkInTitle')
        return (
          <div key={c.id} style={{ ...card, borderColor: c.status === 'Open' ? 'var(--ac-5a4a1a,#5a4a1a)' : 'var(--ac-2a2a2a,#2a2a2a)' }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: '0.75rem', flexWrap: 'wrap' }}>
              <strong style={{ color: 'var(--acf-e8e8e8,#e8e8e8)' }}>{title}</strong>
              <span style={{ fontSize: '0.72rem', color: 'var(--acf-ffcc66,#ffcc66)', border: '1px solid var(--ac-ffcc6644,#ffcc6644)', background: 'var(--ac-ffcc6622,#ffcc6622)', borderRadius: 10, padding: '0.1rem 0.5rem' }}>
                {t(`admin.checkInApp.codes.${c.code}`, { defaultValue: c.code })}
              </span>
              <span style={muted}>{t(`admin.checkInApp.types.${c.operation.type}`, { defaultValue: c.operation.type })}</span>
            </div>
            <div style={{ color: 'var(--acf-cccccc,#cccccc)', fontSize: '0.88rem', marginTop: '0.4rem' }}>{c.message}</div>
            <PayloadSummary type={c.operation.type} payloadJson={c.operation.payloadJson} />
            <div style={{ ...muted, marginTop: '0.4rem' }}>
              {t('admin.checkInApp.conflictMeta', { date: fmt(c.operation.clientTime), device: c.operation.device, name: c.userName ?? '—' })}
            </div>
            {c.status === 'Open' ? (
              <div style={{ display: 'flex', gap: '0.5rem', marginTop: '0.75rem', flexWrap: 'wrap', alignItems: 'center' }}>
                <input placeholder={t('admin.checkInApp.notePlaceholder')} value={notes[c.id] ?? ''}
                  onChange={e => setNotes(n => ({ ...n, [c.id]: e.target.value }))}
                  style={{ flex: '1 1 220px', padding: '0.4rem 0.6rem', borderRadius: 6, background: 'var(--ac-0d0d0d,#0d0d0d)', border: '1px solid var(--ac-333333,#333333)', color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.85rem' }} />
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

const RESULT_COLOR: Record<string, string> = { Applied: 'var(--acf-88ff88,#88ff88)', Duplicate: 'var(--acf-88aaff,#88aaff)', Conflict: 'var(--acf-ffcc66,#ffcc66)', Rejected: 'var(--acf-ff8888,#ff8888)' }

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
  const time = (o: OperationLog) => <>{fmt(o.clientTime)}{o.offline && <span title={t('admin.checkInApp.offlineHint')} style={{ marginLeft: 4, color: 'var(--acf-88aaff,#88aaff)' }}>⚡</span>}</>
  const action = (o: OperationLog) => <>
    {t(`admin.checkInApp.types.${o.type}`, { defaultValue: o.type })}
    {regName(o.registration) && <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}> · {regName(o.registration)}</span>}
  </>
  const result = (o: OperationLog) => <>
    {t(`admin.checkInApp.results.${o.result}`, { defaultValue: o.result })}
    {o.code && (o.result !== 'Applied' || o.code === 'ResolvedApplied') && <div style={{ ...muted, fontSize: '0.75rem' }}>{t(`admin.checkInApp.codes.${o.code}`, { defaultValue: o.code })}</div>}
  </>
  const uploaded = (o: OperationLog) => o.uploadedBy && <div style={{ ...muted, fontSize: '0.75rem' }}>{t('admin.checkInApp.uploadedBy', { name: o.uploadedBy })}</div>

  return (
    <div>
      <div style={{ display: 'flex', gap: '1rem', alignItems: 'center', marginBottom: '1rem', flexWrap: 'wrap' }}>
        <p style={{ ...muted, margin: 0, flex: '1 1 260px' }}>{t('admin.checkInApp.logHint')}</p>
        <input placeholder={t('admin.checkInApp.logFilter')} value={filter} onChange={e => setFilter(e.target.value)}
          style={{ padding: '0.4rem 0.6rem', borderRadius: 6, background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.85rem', width: isMobile ? '100%' : 240 }} />
      </div>
      {isLoading && <p style={muted}>{t('admin.common.loading')}</p>}
      {!isLoading && shown.length === 0 && <p style={muted}>{t('admin.checkInApp.noOperations')}</p>}
      {shown.length > 0 && isMobile && (
        // Handy: Karte je Aktion — Aktion und Person oben, Ergebnis rechts, darunter Zeit, Gerät und Person
        <div style={{ border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 8, overflow: 'hidden' }}>
          {shown.map(o => (
            <div key={o.id} style={{ padding: '0.6rem 0.85rem', borderBottom: '1px solid var(--ac-1e1e1e,#1e1e1e)', fontSize: '0.84rem' }}>
              <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0,1fr) auto', gap: '0.75rem', alignItems: 'start' }}>
                <span style={{ color: 'var(--acf-e8e8e8,#e8e8e8)', overflowWrap: 'anywhere' }}>{action(o)}</span>
                <span style={{ color: RESULT_COLOR[o.result] ?? 'var(--acf-aaaaaa,#aaaaaa)', textAlign: 'right' }} title={o.message ?? undefined}>{result(o)}</span>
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
        <div style={{ border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 8, overflow: 'hidden' }}>
          <div style={{ display: 'grid', gridTemplateColumns: cols, gap: '0.5rem', padding: '0.5rem 1rem', background: 'var(--ac-181818,#181818)', borderBottom: '1px solid var(--ac-2a2a2a,#2a2a2a)', fontSize: '0.75rem', fontWeight: 600, color: 'var(--acf-888888,#888888)', textTransform: 'uppercase' }}>
            <span>{t('admin.checkInApp.colTime')}</span>
            <span>{t('admin.checkInApp.colAction')}</span>
            <span>{t('admin.checkInApp.colResult')}</span>
            <span>{t('admin.checkInApp.colDevice')}</span>
            <span>{t('admin.checkInApp.colUser')}</span>
          </div>
          {shown.map(o => (
            <div key={o.id} style={{ display: 'grid', gridTemplateColumns: cols, gap: '0.5rem', padding: '0.5rem 1rem', borderBottom: '1px solid var(--ac-1e1e1e,#1e1e1e)', fontSize: '0.84rem', alignItems: 'start' }}>
              <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{time(o)}</span>
              <span style={{ color: 'var(--acf-e8e8e8,#e8e8e8)' }}>
                {action(o)}
                <PayloadSummary type={o.type} payloadJson={o.payloadJson} />
              </span>
              <span style={{ color: RESULT_COLOR[o.result] ?? 'var(--acf-aaaaaa,#aaaaaa)' }} title={o.message ?? undefined}>{result(o)}</span>
              <span style={{ color: o.device ? 'var(--acf-aaaaaa,#aaaaaa)' : 'var(--acf-88aaff,#88aaff)' }}>{device(o)}</span>
              <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>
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
