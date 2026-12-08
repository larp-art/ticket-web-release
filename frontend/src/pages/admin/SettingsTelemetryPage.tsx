import { Fragment, useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import { localeOf } from '../../i18n/languages'

// Einstellungen → Telemetrie: was stündlich an larp-art.eu geht, Zustand des Versands und Log aller Pakete mit vollem Inhalt
// (TelemetryController). Nur Zahlen, keine personenbezogenen Daten.

interface TelemetryStatus {
  target: string
  version: string
  hasToken: boolean
  pendingCount: number
  oldestPendingHour: string | null
  lastSentStart: string | null
  lastSentEnd: string | null
  lastSentAt: string | null
  lastError: string | null
  lastErrorAt: string | null
  retentionDays: number
  backlogDays: number
}

interface TelemetryPackageRow {
  id: number
  hourStartUtc: string
  periodStartUtc: string
  periodEndUtc: string
  createdAt: string
  status: 'pending' | 'sent' | 'expired'
  attempts: number
  lastAttemptAt: string | null
  sentAt: string | null
  lastError: string | null
  summary: { events: number; addonCalls: number }
}

interface TelemetryPage {
  total: number
  page: number
  pageSize: number
  items: TelemetryPackageRow[]
}

const COUNTED = [
  'anmeldung', 'anmeldung_tuer', 'anmeldung_uebertragung', 'anmeldung_bestaetigt', 'anmeldung_bezahlt',
  'bewerbung', 'bewerbung_angenommen', 'bewerbung_abgelehnt',
  'konto_neu', 'passwort_reset_angefordert', 'passwort_reset_abgeschlossen', 'login_erfolgreich', 'login_fehlversuch',
  'infomail_versand', 'infomail_empfaenger',
  'anmeldung_bis_bestaetigung', 'bestaetigung_bis_bewerbung', 'zahlungsaufforderung_bis_bezahlt',
  'addons', 'meta',
]

const STATUS_COLOR: Record<string, string> = { sent: '#2e7d32', pending: '#e6a700', expired: '#888888' }

export default function SettingsTelemetryPage() {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const [page, setPage] = useState(1)
  const [filter, setFilter] = useState('')
  const [openId, setOpenId] = useState<number | null>(null)
  const [runMessage, setRunMessage] = useState<{ text: string; error: boolean } | null>(null)

  const status = useQuery({
    queryKey: ['telemetry-status'],
    queryFn: () => apiClient.get<TelemetryStatus>('/admin/telemetry').then(r => r.data),
  })
  const packages = useQuery({
    queryKey: ['telemetry-packages', page, filter],
    queryFn: () => apiClient.get<TelemetryPage>('/admin/telemetry/packages', { params: { page, status: filter || undefined } }).then(r => r.data),
  })
  const detail = useQuery({
    queryKey: ['telemetry-package', openId],
    queryFn: () => apiClient.get<{ payload: unknown }>(`/admin/telemetry/packages/${openId}`).then(r => r.data),
    enabled: openId != null,
  })
  const lang = localeOf(i18n.language)
  const fmt = (iso: string | null) => (iso ? new Date(iso).toLocaleString(lang) : '—')
  const fmtTime = (d: Date) => d.toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' })
  const fmtHour = (iso: string) => {
    const d = new Date(iso)
    return `${d.toLocaleDateString(lang)} ${fmtTime(d)}–${fmtTime(new Date(d.getTime() + 3600_000))}`
  }
  const fmtPeriod = (start: string, end: string) => {
    const s = new Date(start)
    return `${s.toLocaleDateString(lang)} ${fmtTime(s)}–${fmtTime(new Date(end))}`
  }

  // Rückmeldung nach „Jetzt senden“: der laufende Abschnitt wird bis jetzt gepackt und gesendet, das nächste Paket beginnt
  // dort. Ohne Hinweis sah ein Klick aus, als passiere nichts.
  const run = useMutation({
    mutationFn: () => apiClient.post<TelemetryStatus>('/admin/telemetry/run').then(r => r.data),
    onMutate: () => setRunMessage(null),
    onSuccess: d => {
      const before = qc.getQueryData<TelemetryStatus>(['telemetry-status'])
      qc.setQueryData(['telemetry-status'], d)
      qc.invalidateQueries({ queryKey: ['telemetry-packages'] })
      if (d.pendingCount > 0) {
        setRunMessage({ text: t('telemetry.runPending', { count: d.pendingCount }), error: true })
      } else if (d.lastSentAt && d.lastSentAt !== before?.lastSentAt && d.lastSentStart && d.lastSentEnd) {
        setRunMessage({ text: t('telemetry.runSent', { period: fmtPeriod(d.lastSentStart, d.lastSentEnd), next: fmtTime(new Date(d.lastSentEnd)) }), error: false })
      } else {
        setRunMessage({ text: t('telemetry.runNothing'), error: false })
      }
    },
    onError: (e: unknown) => {
      const err = e as { response?: { status?: number; data?: { error?: string } }; message?: string }
      const detail = err.response?.data?.error ?? (err.response?.status ? `HTTP ${err.response.status}` : err.message ?? '?')
      setRunMessage({ text: t('telemetry.runError', { error: detail }), error: true })
    },
  })
  const s = status.data
  const p = packages.data
  const pages = p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1
  const button = 'px-4 py-2 border-0 rounded text-[0.9rem] font-semibold cursor-pointer disabled:opacity-60'
  const section = 'bg-surface rounded-lg p-6 border border-border mb-6'
  const heading = 'text-[1.1rem] mb-3 text-muted font-semibold'

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('telemetry.title')}</h1>

      <section className={section}>
        <p className="text-sm text-content mb-4">{t('telemetry.intro')}</p>
        <h2 className={heading}>{t('telemetry.whatTitle')}</h2>
        <ul className="text-sm text-content list-disc pl-5 grid gap-x-8 gap-y-1" style={{ gridTemplateColumns: 'repeat(auto-fill, minmax(280px, 1fr))' }}>
          {COUNTED.map(k => <li key={k}>{t(`telemetry.what.${k}`)}</li>)}
        </ul>
        <p className="text-xs text-muted mt-3">{t('telemetry.durationNote')}</p>
      </section>

      <section className={section}>
        <h2 className={heading}>{t('telemetry.statusTitle')}</h2>
        {!s ? <p className="text-muted text-sm">…</p> : (
          <div className="flex flex-col gap-3 text-sm">
            <dl className="grid gap-x-4 gap-y-1 text-content" style={{ gridTemplateColumns: 'max-content 1fr' }}>
              <dt className="text-muted">{t('telemetry.target')}</dt><dd><code>{s.target}</code></dd>
              <dt className="text-muted">{t('telemetry.token')}</dt>
              <dd style={{ color: s.hasToken ? undefined : '#c62828' }}>{s.hasToken ? t('telemetry.tokenOk') : t('telemetry.tokenMissing')}</dd>
              <dt className="text-muted">{t('telemetry.lastSent')}</dt>
              <dd>{s.lastSentStart && s.lastSentEnd ? `${fmtPeriod(s.lastSentStart, s.lastSentEnd)} (${fmt(s.lastSentAt)})` : '—'}</dd>
              <dt className="text-muted">{t('telemetry.pending')}</dt>
              <dd>{s.pendingCount}{s.oldestPendingHour ? ` (${fmtHour(s.oldestPendingHour)} …)` : ''}</dd>
              {s.lastError && <>
                <dt className="text-muted">{t('telemetry.lastError')}</dt>
                <dd className="text-[color:var(--acf-ff8888,#ff8888)]">{s.lastError} <span className="text-muted">({fmt(s.lastErrorAt)})</span></dd>
              </>}
            </dl>
            <p className="text-xs text-muted">{t('telemetry.retention', { days: s.retentionDays, backlog: s.backlogDays })}</p>
            <div className="flex flex-wrap items-center gap-3">
              <button type="button" onClick={() => run.mutate()} disabled={run.isPending}
                className={`${button} bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-dddddd,#dddddd)]`}>
                {run.isPending ? t('telemetry.running') : t('telemetry.runNow')}
              </button>
              {runMessage && (
                <span role="status" className={runMessage.error ? 'text-[color:var(--acf-ff8888,#ff8888)]' : 'text-muted'}>
                  {runMessage.text}
                </span>
              )}
            </div>
          </div>
        )}
      </section>

      <section className={section}>
        <div className="flex flex-wrap items-center justify-between gap-3 mb-3">
          <h2 className={`${heading} mb-0`}>{t('telemetry.logTitle')}</h2>
          <select value={filter} onChange={e => { setFilter(e.target.value); setPage(1) }}
            className="px-3 py-1.5 bg-surface border border-border rounded text-sm">
            <option value="">{t('telemetry.filterAll')}</option>
            {(['sent', 'pending', 'expired'] as const).map(v => <option key={v} value={v}>{t(`telemetry.states.${v}`)}</option>)}
          </select>
        </div>
        {!p ? <p className="text-muted text-sm">…</p> : p.items.length === 0 ? <p className="text-muted text-sm">{t('telemetry.empty')}</p> : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm text-content border-collapse">
              <thead>
                <tr className="text-left text-muted border-b border-border">
                  <th className="py-2 pr-3 font-semibold">{t('telemetry.hour')}</th>
                  <th className="py-2 pr-3 font-semibold">{t('telemetry.status')}</th>
                  <th className="py-2 pr-3 font-semibold text-right">{t('telemetry.events')}</th>
                  <th className="py-2 pr-3 font-semibold text-right">{t('telemetry.addonCalls')}</th>
                  <th className="py-2 pr-3 font-semibold text-right">{t('telemetry.attempts')}</th>
                  <th className="py-2" />
                </tr>
              </thead>
              <tbody>
                {p.items.map(row => (
                  <Fragment key={row.id}>
                    <tr className="border-b border-border align-top">
                      <td className="py-2 pr-3 whitespace-nowrap">{fmtPeriod(row.periodStartUtc, row.periodEndUtc)}</td>
                      <td className="py-2 pr-3">
                        <span className="inline-flex items-center gap-1.5">
                          <span style={{ display: 'inline-block', width: 8, height: 8, borderRadius: '50%', background: STATUS_COLOR[row.status] }} />
                          {t(`telemetry.states.${row.status}`)}
                          {row.sentAt && <span className="text-muted text-xs">{fmt(row.sentAt)}</span>}
                        </span>
                        {row.lastError && row.status !== 'sent' && <div className="text-xs text-[color:var(--acf-ff8888,#ff8888)] mt-1">{row.lastError}</div>}
                      </td>
                      <td className="py-2 pr-3 text-right tabular-nums">{row.summary.events}</td>
                      <td className="py-2 pr-3 text-right tabular-nums">{row.summary.addonCalls}</td>
                      <td className="py-2 pr-3 text-right tabular-nums">{row.attempts}</td>
                      <td className="py-2 text-right">
                        <button type="button" onClick={() => setOpenId(openId === row.id ? null : row.id)}
                          className="bg-transparent border border-border rounded px-2 py-1 text-xs cursor-pointer text-content">
                          {openId === row.id ? t('telemetry.hide') : t('telemetry.show')}
                        </button>
                      </td>
                    </tr>
                    {openId === row.id && (
                      <tr className="border-b border-border">
                        <td colSpan={6} className="py-2">
                          <pre className="text-xs bg-[color:var(--ac-1a1a1a,#1a1a1a)] text-[color:var(--acf-dddddd,#dddddd)] p-3 rounded overflow-x-auto m-0">
                            {detail.data ? JSON.stringify(detail.data.payload, null, 2) : '…'}
                          </pre>
                        </td>
                      </tr>
                    )}
                  </Fragment>
                ))}
              </tbody>
            </table>
            {pages > 1 && (
              <div className="flex items-center justify-end gap-3 mt-3 text-sm">
                <button type="button" disabled={page <= 1} onClick={() => setPage(page - 1)}
                  className="bg-transparent border border-border rounded px-3 py-1 cursor-pointer text-content disabled:opacity-50">{t('telemetry.prev')}</button>
                <span className="text-muted">{page} / {pages}</span>
                <button type="button" disabled={page >= pages} onClick={() => setPage(page + 1)}
                  className="bg-transparent border border-border rounded px-3 py-1 cursor-pointer text-content disabled:opacity-50">{t('telemetry.next')}</button>
              </div>
            )}
          </div>
        )}
      </section>
    </div>
  )
}
