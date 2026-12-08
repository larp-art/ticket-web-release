import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { PriceStageRow } from '../../types'
import { Money, Radio } from './CheckInSection'
import { amount } from '../../utils/money'
import { uiLocale } from '../../utils/format'
import { Translatable } from '../../components/admin/LocalizedField'

// Preisstufen nach Zahlungseingang (Frühzahler) im Event-Editor: je Stufe Enddatum, optionale Bezeichnung und Preis je
// Ticketart (leer = normaler Preis). Nach der letzten Stufe gilt der normale Preis. Dazu die Erinnerungen vor dem Stufenende
// mit Warnung, wie viele Mails das werden können. Gespeichert wird über den Event-Editor (priceStages im PUT).

const inputCls = "block w-full px-[0.6rem] py-[0.5rem] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm box-border"

// Stabile Ids für neue Stufen (Erinnerungsprotokoll hängt an der Id)
export const newStageId = (): string =>
  typeof crypto !== 'undefined' && 'randomUUID' in crypto
    ? crypto.randomUUID()
    : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, ch => {
        const r = Math.random() * 16 | 0
        return (ch === 'x' ? r : (r & 0x3) | 0x8).toString(16)
      })

interface StoredStage { id: string; endsOn: string; label?: string | null; prices?: Record<string, number> }

export function toStageRows(json: string | null | undefined): PriceStageRow[] {
  if (!json) return []
  try {
    const list = JSON.parse(json) as StoredStage[]
    return list.map(s => ({ id: s.id, endsOn: s.endsOn, label: s.label ?? '', prices: { ...(s.prices ?? {}) } }))
  } catch { return [] }
}

// Für den PUT: Preise in der Reihenfolge der Ticketarten (wie die Rabattoptionen). Stufen ohne Datum (gerade angelegt) noch nicht.
export function toStagePayload(rows: PriceStageRow[], categories: { id?: string; _key?: string }[]) {
  return rows.filter(r => /^\d{4}-\d{2}-\d{2}$/.test(r.endsOn)).map(r => ({
    id: r.id, endsOn: r.endsOn, label: r.label.trim() || null,
    prices: categories.map(c => r.prices[c._key ?? c.id ?? ''] ?? null),
  }))
}

export function PriceStagesEditor({ eventId, eventStart, rows, onChange, categories, canEdit, reminderMode, reminderDays, onReminder }: {
  eventId?: string
  eventStart?: string
  rows: PriceStageRow[]
  onChange: (rows: PriceStageRow[]) => void
  categories: { id?: string; _key?: string; name: string; price?: number }[]
  canEdit: boolean
  reminderMode: string
  reminderDays: number
  onReminder: (mode: string, days: number) => void
}) {
  const { t } = useTranslation()
  const tp = (key: string, opts?: Record<string, unknown>) => t(`admin.paymentsConfig.${key}`, opts)
  const sorted = [...rows].sort((a, b) => (a.endsOn || '9999').localeCompare(b.endsOn || '9999'))
  const startDay = eventStart?.slice(0, 10) ?? ''
  const key = (c: { id?: string; _key?: string }) => c._key ?? c.id ?? ''

  const update = (id: string, patch: Partial<PriceStageRow>) => onChange(rows.map(r => r.id === id ? { ...r, ...patch } : r))
  const setPrice = (id: string, cat: string, v: number | undefined) => onChange(rows.map(r => {
    if (r.id !== id) return r
    const prices = { ...r.prices }
    if (v == null) delete prices[cat]; else prices[cat] = v
    return { ...r, prices }
  }))
  const add = () => {
    onChange([...rows, { id: newStageId(), endsOn: '', label: rows.length === 0 ? tp('stageDefaultLabel') : '', prices: {} }])
  }

  // Hinweise: Stufe am/nach Veranstaltungsbeginn, doppeltes Datum, spätere Stufe günstiger als frühere
  const problems: string[] = []
  if (sorted.some(r => !r.endsOn)) problems.push(tp('stageNoDate'))
  if (startDay && sorted.some(r => r.endsOn && r.endsOn >= startDay)) problems.push(tp('stageAfterStart'))
  if (new Set(sorted.filter(r => r.endsOn).map(r => r.endsOn)).size !== sorted.filter(r => r.endsOn).length) problems.push(tp('stageDuplicate'))
  const cheaper = categories.filter(c => {
    let prev: number | undefined
    for (const p of [...sorted.map(r => r.prices[key(c)] ?? c.price), c.price]) {
      if (p == null) continue
      if (prev != null && p < prev) return true
      prev = p
    }
    return false
  })

  const { data: open } = useQuery({
    queryKey: ['open-payments', eventId],
    queryFn: () => apiClient.get<{ count: number }>(`/admin/events/${eventId}/open-payments`).then(r => r.data.count),
    enabled: !!eventId && reminderMode !== 'Off',
  })
  const stagesReminded = reminderMode === 'FirstStage' ? Math.min(1, sorted.length) : sorted.length
  const fmtDay = (iso: string) => {
    const [y, m, d] = iso.split('-').map(Number)
    return iso ? new Date(y, m - 1, d).toLocaleDateString(uiLocale()) : ''
  }

  return (
    <div data-price-stages>
      <p className="text-[0.8rem] text-[color:var(--acf-888888,#888888)] mt-0 mb-3">{tp('stagesIntro')}</p>
      {sorted.length === 0 && <p className="text-[0.82rem] text-[color:var(--acf-c9a227,#c9a227)] mb-3">{tp('stagesEmpty')}</p>}
      <div className="flex flex-col gap-3">
        {sorted.map((r, i) => (
          <div key={r.id} className="rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-0b0b0b,#0b0b0b)] p-3" data-price-stage>
            <div className="flex flex-wrap items-start gap-2 mb-2">
              <span className="text-[0.78rem] text-[color:var(--acf-777777,#777777)] w-full">{tp('stageNumber', { n: i + 1 })}</span>
              <div className="flex-1 min-w-[160px]">
                <label className="block text-[0.8rem] text-[color:var(--acf-aaaaaa,#aaaaaa)]">
                  {tp('stageLabel')}
                  <Translatable source={r.label} inputClassName={inputCls} className="mt-1" disabled={!canEdit}>
                    <input value={r.label} maxLength={80} onChange={e => update(r.id, { label: e.target.value })} disabled={!canEdit}
                      placeholder={tp('stageLabelPlaceholder')} className={inputCls} data-stage-label />
                  </Translatable>
                </label>
              </div>
              <label className="text-[0.8rem] text-[color:var(--acf-aaaaaa,#aaaaaa)]">
                {tp('stageEndsOn')}
                <input type="date" value={r.endsOn} max={startDay || undefined} onChange={e => update(r.id, { endsOn: e.target.value })}
                  disabled={!canEdit} className={`${inputCls} mt-1`} style={{ width: 160 }} data-stage-ends />
              </label>
              {canEdit && (
                <button type="button" onClick={() => onChange(rows.filter(x => x.id !== r.id))} aria-label={tp('stageRemove')}
                  className="mt-[1.45rem] px-3 py-[0.45rem] rounded border border-[color:var(--ac-5a2a2a,#5a2a2a)] bg-[color:var(--ac-2a1010,#2a1010)] text-[color:var(--acf-ee8888,#ee8888)] text-[0.85rem] cursor-pointer">✕</button>
              )}
            </div>
            <div className="grid gap-2 items-center" style={{ gridTemplateColumns: 'minmax(100px, 1fr) 120px' }}>
              {categories.map(c => (
                <div key={key(c)} className="contents">
                  <span className="text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] break-words">{c.name || tp('unnamedCategory')}</span>
                  <Money value={r.prices[key(c)]} onChange={v => setPrice(r.id, key(c), v)} disabled={!canEdit}
                    placeholder={c.price != null ? amount(c.price) : '0'} />
                </div>
              ))}
            </div>
          </div>
        ))}
      </div>
      <p className="text-[0.78rem] text-[color:var(--acf-888888,#888888)] mt-3 mb-2">{tp('stagesAfterLast')}</p>
      {canEdit && sorted.length < 12 && (
        <button type="button" onClick={add} className="px-3 py-1 bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-cccccc,#cccccc)] border border-[color:var(--ac-3a3a3a,#3a3a3a)] rounded text-[0.8rem] cursor-pointer" data-stage-add>
          + {tp('stageAdd')}
        </button>
      )}
      {(problems.length > 0 || cheaper.length > 0) && (
        <div className="mt-3 text-[0.8rem] text-[color:var(--acf-e0a060,#e0a060)]" data-stage-warnings>
          {problems.map(p => <p key={p} className="m-0">⚠ {p}</p>)}
          {cheaper.length > 0 && <p className="m-0">⚠ {tp('stageCheaper', { names: cheaper.map(c => c.name).join(', ') })}</p>}
        </div>
      )}

      {/* Erinnerungen vor dem Ende einer Stufe */}
      <div className="mt-4 pt-3 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)]" data-stage-reminders>
        <p className="text-[0.8rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] font-semibold mb-2">{tp('reminderTitle')}</p>
        <div className="flex flex-col gap-1 mb-2">
          {(['Off', 'EachStage', 'FirstStage'] as const).map(m => (
            <Radio key={m} checked={reminderMode === m} onChange={() => onReminder(m, reminderDays)} disabled={!canEdit}>{tp(`reminder${m}`)}</Radio>
          ))}
        </div>
        {reminderMode !== 'Off' && (
          <>
            <label className="flex items-center gap-2 text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] mb-2">
              <input type="number" min={1} max={60} value={reminderDays} disabled={!canEdit} data-reminder-days
                onChange={e => onReminder(reminderMode, Math.min(60, Math.max(1, Math.round(+e.target.value || 1))))}
                className={inputCls} style={{ width: 80 }} />
              {tp('reminderDaysBefore')}
            </label>
            <div className="rounded border border-[color:var(--ac-6a5520,#6a5520)] bg-[color:var(--ac-2a2208,#2a2208)] px-3 py-2 text-[0.8rem] text-[color:var(--acf-f0d890,#f0d890)]" data-reminder-warning>
              {tp('reminderWarning', { count: open ?? 0, stages: stagesReminded, max: (open ?? 0) * stagesReminded })}
              {sorted.length > 0 && reminderMode === 'EachStage' && (
                <span className="block mt-1 text-[color:var(--acf-d8c47a,#d8c47a)]">
                  {tp('reminderDates', { dates: sorted.filter(r => r.endsOn).map(r => fmtDay(r.endsOn)).join(', ') })}
                </span>
              )}
            </div>
          </>
        )}
      </div>
    </div>
  )
}
