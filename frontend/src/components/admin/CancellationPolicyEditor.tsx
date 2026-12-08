import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { eventDate } from '../../utils/eventDate'
import {
  computeWindows, feeText, formatFrom, formatUntil, PHASE_COLORS, STAGES, stageKey,
  type CancellationLimit, type CancellationPhase, type CancellationPolicy, type CancellationStage, type CancellationUnit,
} from '../../utils/cancellationPolicy'
import { uiLocale } from '../../utils/format'

const inputCls = 'px-[0.6rem] py-[0.4rem] bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm'
const UNITS: CancellationUnit[] = ['Days', 'Weeks', 'Months']

// Farben der Umgebung: Einstellungen (helles Theme) oder Event-Editor (dunkel)
const PALETTE = {
  theme: { card: 'bg-bg border border-border', text: 'text-content', muted: 'text-muted' },
  dark: { card: 'bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-333333,#333333)]', text: 'text-[color:var(--acf-dddddd,#dddddd)]', muted: 'text-[color:var(--acf-888888,#888888)]' },
}

// Storno-Staffel bearbeiten: drei Stufen nacheinander, je mit Ende "nach Ticketkauf" und/oder "spätestens vor
// Veranstaltung", Gebühr der mittleren Stufe, 24-Stunden-Regel und eine Beispiel-Zeitleiste, die live nachrechnet.
// eventStart (Event.startDate, Ortszeit): Im Event-Editor rechnet das Beispiel mit dem echten Termin der Veranstaltung.
export default function CancellationPolicyEditor({ value, onChange, disabled = false, variant = 'theme', eventStart, eventHasTime }: {
  value: CancellationPolicy
  onChange: (p: CancellationPolicy) => void
  disabled?: boolean
  variant?: 'theme' | 'dark'
  eventStart?: string | null
  eventHasTime?: boolean
}) {
  const { t } = useTranslation()
  const tc = (key: string, opts?: Record<string, unknown>) => t(`admin.cancellationPolicy.${key}`, opts)
  const c = PALETTE[variant]
  const setStage = (phase: CancellationPhase, stage: CancellationStage) => onChange({ ...value, [stageKey(phase)]: stage })

  return (
    <div className="flex flex-col gap-3" data-cancellation-policy>
      {STAGES.map((phase, i) => (
        <StageCard key={phase} phase={phase} index={i + 1} stage={value[stageKey(phase)]} policy={value} disabled={disabled}
          palette={c} onChange={s => setStage(phase, s)} onPolicyChange={onChange} />
      ))}

      <div className={`rounded p-3 ${c.card} flex items-center gap-3`}>
        <span className="inline-block w-3 h-3 rounded-full shrink-0" style={{ background: PHASE_COLORS.Closed }} />
        <span className={`text-sm ${c.text}`}>{tc('closedLine')}</span>
      </div>

      <label className={`flex items-start gap-2 text-sm ${c.text} cursor-pointer`}>
        <input type="checkbox" className="mt-[3px]" checked={value.shortNoticeGrace} disabled={disabled}
          onChange={e => onChange({ ...value, shortNoticeGrace: e.target.checked })} />
        <span>
          {tc('grace')}
          <span className={`block text-[0.78rem] ${c.muted}`}>{tc('graceHint')}</span>
        </span>
      </label>

      <Example policy={value} palette={c} eventStart={eventStart} eventHasTime={eventHasTime} />
    </div>
  )
}

function StageCard({ phase, index, stage, policy, disabled, palette: c, onChange, onPolicyChange }: {
  phase: CancellationPhase
  index: number
  stage: CancellationStage
  policy: CancellationPolicy
  disabled: boolean
  palette: typeof PALETTE.theme
  onChange: (s: CancellationStage) => void
  onPolicyChange: (p: CancellationPolicy) => void
}) {
  const { t } = useTranslation()
  const tc = (key: string, opts?: Record<string, unknown>) => t(`admin.cancellationPolicy.${key}`, opts)
  const key = stageKey(phase)
  return (
    <div className={`rounded p-3 ${c.card}`} style={{ borderLeft: `4px solid ${PHASE_COLORS[phase]}`, opacity: stage.enabled ? 1 : 0.75 }}
      data-stage={phase}>
      <label className="flex items-start gap-2 cursor-pointer">
        <input type="checkbox" className="mt-[3px]" checked={stage.enabled} disabled={disabled} aria-label={tc(`${key}Title`)}
          onChange={e => onChange({ ...stage, enabled: e.target.checked })} />
        <span>
          <span className={`text-sm font-semibold ${c.text}`}>{index}. {tc(`${key}Title`)}</span>
          <span className={`block text-[0.78rem] ${c.muted}`}>{tc(`${key}Hint`)}</span>
        </span>
      </label>

      {stage.enabled && (
        <div className="mt-3 pl-6 flex flex-col gap-2">
          {phase === 'Fee' && (
            <div className={`flex flex-wrap items-center gap-2 text-sm ${c.text}`}>
              <span>{tc('feeLabel')}</span>
              <input type="number" min={0} max={policy.feeType === 'Percent' ? 100 : 100000} step={policy.feeType === 'Percent' ? 1 : 0.5}
                value={policy.feeValue} disabled={disabled} aria-label={tc('feeLabel')} className={`${inputCls} w-[90px]`}
                onChange={e => onPolicyChange({ ...policy, feeValue: Math.max(0, +e.target.value || 0) })} />
              <select value={policy.feeType} disabled={disabled} aria-label={tc('feeType')} className={inputCls}
                onChange={e => onPolicyChange({ ...policy, feeType: e.target.value as CancellationPolicy['feeType'] })}>
                <option value="Percent">{tc('feePercent')}</option>
                <option value="Fixed">{tc('feeFixed')}</option>
              </select>
            </div>
          )}
          {phase === 'Transfer' && (
            <label className={`flex items-start gap-2 text-sm ${c.text} cursor-pointer`}>
              <input type="checkbox" className="mt-[3px]" checked={policy.transferNeedsApproval} disabled={disabled}
                onChange={e => onPolicyChange({ ...policy, transferNeedsApproval: e.target.checked })} />
              <span>
                {tc('transferApproval')}
                <span className={`block text-[0.78rem] ${c.muted}`}>{tc(policy.transferNeedsApproval ? 'transferApprovalOn' : 'transferApprovalOff')}</span>
              </span>
            </label>
          )}
          <span className={`text-[0.8rem] ${c.muted}`}>{tc('endsWhen')}</span>
          <LimitRow label={tc('afterPurchase')} limit={stage.afterPurchase} fallback={{ value: 14, unit: 'Days' }} disabled={disabled}
            palette={c} onChange={l => onChange({ ...stage, afterPurchase: l })} />
          <LimitRow label={tc('beforeEvent')} prefix={tc('atLatest')} limit={stage.beforeEvent} fallback={{ value: 4, unit: 'Weeks' }}
            disabled={disabled} palette={c} onChange={l => onChange({ ...stage, beforeEvent: l })} />
          {!stage.afterPurchase && !stage.beforeEvent && (
            <span className={`text-[0.78rem] ${c.muted}`}>{tc('untilEventStart')}</span>
          )}
          {stage.afterPurchase && stage.beforeEvent && (
            <span className={`text-[0.78rem] ${c.muted}`}>{tc('whicheverFirst')}</span>
          )}
        </div>
      )}
    </div>
  )
}

function LimitRow({ label, prefix, limit, fallback, disabled, palette: c, onChange }: {
  label: string
  prefix?: string
  limit?: CancellationLimit | null
  fallback: CancellationLimit
  disabled: boolean
  palette: typeof PALETTE.theme
  onChange: (l: CancellationLimit | null) => void
}) {
  const { t } = useTranslation()
  const tc = (key: string) => t(`admin.cancellationPolicy.${key}`)
  return (
    <div className={`flex flex-wrap items-center gap-2 text-sm ${c.text}`}>
      <input type="checkbox" checked={!!limit} disabled={disabled} aria-label={label}
        onChange={e => onChange(e.target.checked ? fallback : null)} />
      {prefix && <span className={limit ? '' : c.muted}>{prefix}</span>}
      <input type="number" min={0} max={999} step={1} value={limit?.value ?? fallback.value} disabled={disabled || !limit}
        aria-label={`${label} ${tc('amount')}`} className={`${inputCls} w-[72px] disabled:opacity-50`}
        onChange={e => limit && onChange({ ...limit, value: Math.max(0, Math.min(999, Math.floor(+e.target.value || 0))) })} />
      <select value={limit?.unit ?? fallback.unit} disabled={disabled || !limit} aria-label={`${label} ${tc('unit')}`}
        className={`${inputCls} disabled:opacity-50`}
        onChange={e => limit && onChange({ ...limit, unit: e.target.value as CancellationUnit })}>
        {UNITS.map(u => <option key={u} value={u}>{tc(`unit${u}`)}</option>)}
      </select>
      <span className={limit ? '' : c.muted}>{label}</span>
    </div>
  )
}

// Beispiel: Kaufdatum wählbar, Veranstaltung wählbar (Zahlungsdaten) bzw. der echte Termin (Event-Editor); Zeitleiste
// mit den Stufen und Hinweis auf entfallende Stufen
function Example({ policy, palette: c, eventStart, eventHasTime }: {
  policy: CancellationPolicy
  palette: typeof PALETTE.theme
  eventStart?: string | null
  eventHasTime?: boolean
}) {
  const { t, i18n } = useTranslation()
  const tc = (key: string, opts?: Record<string, unknown>) => t(`admin.cancellationPolicy.${key}`, opts)
  const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
  const today = new Date()
  const [purchase, setPurchase] = useState(iso(today))
  const [eventDay, setEventDay] = useState(iso(new Date(today.getFullYear(), today.getMonth() + 6, today.getDate())))

  // Echter Termin der Veranstaltung (ohne Uhrzeit: Beginn des Tages, wie der Server rechnet)
  const fixedEvent = useMemo(() => {
    if (!eventStart) return null
    const d = eventDate(eventStart)
    return isNaN(d.getTime()) ? null : d
  }, [eventStart])

  const { windows, dropped, total, start } = useMemo(() => {
    const p = new Date(`${purchase}T12:00`)
    const e = fixedEvent ?? new Date(`${eventDay}T18:00`)
    const w = e > p ? computeWindows(policy, p, e) : []
    const shown = new Set(w.map(x => x.phase))
    return {
      windows: w,
      dropped: STAGES.filter(s => policy[stageKey(s)].enabled && !shown.has(s)),
      total: Math.max(1, e.getTime() - p.getTime()),
      start: p,
    }
  }, [policy, purchase, eventDay, fixedEvent])

  const lastEnd = windows.length ? windows[windows.length - 1].end : start
  return (
    <div className={`rounded p-3 ${c.card}`} data-example>
      <p className={`text-sm font-semibold ${c.text} m-0 mb-2`}>{tc('exampleTitle')}</p>
      <div className={`flex flex-wrap gap-3 items-center text-[0.82rem] ${c.text} mb-3`}>
        <label className="flex items-center gap-2">{tc('examplePurchase')}
          <input type="date" value={purchase} onChange={e => e.target.value && setPurchase(e.target.value)} className={inputCls} />
        </label>
        {fixedEvent ? (
          <span>{tc('exampleEventFixed', {
            date: fixedEvent.toLocaleString(uiLocale(), eventHasTime
              ? { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' }
              : { day: '2-digit', month: '2-digit', year: 'numeric' }),
          })}</span>
        ) : (
          <label className="flex items-center gap-2">{tc('exampleEvent')}
            <input type="date" value={eventDay} onChange={e => e.target.value && setEventDay(e.target.value)} className={inputCls} />
          </label>
        )}
      </div>

      {/* Zeitleiste vom Kauf bis Veranstaltungsbeginn */}
      <div className="flex w-full h-3 rounded overflow-hidden mb-2" style={{ background: PHASE_COLORS.Closed }} aria-hidden>
        {windows.map(w => (
          <div key={w.phase} style={{ width: `${((w.end.getTime() - w.start.getTime()) / total) * 100}%`, background: PHASE_COLORS[w.phase] }} />
        ))}
      </div>
      <ul className={`list-none p-0 m-0 flex flex-col gap-1 text-[0.82rem] ${c.text}`}>
        {windows.map(w => (
          <li key={w.phase} className="flex items-center gap-2">
            <span className="inline-block w-2.5 h-2.5 rounded-full shrink-0" style={{ background: PHASE_COLORS[w.phase] }} />
            <span>{tc(`${stageKey(w.phase)}Short`, { fee: feeText(policy, i18n.language) })}: {tc('until', { date: formatUntil(w.end, i18n.language) })}</span>
          </li>
        ))}
        <li className="flex items-center gap-2">
          <span className="inline-block w-2.5 h-2.5 rounded-full shrink-0" style={{ background: PHASE_COLORS.Closed }} />
          <span>{windows.length ? tc('closedFrom', { date: formatFrom(lastEnd, i18n.language) }) : tc('closedAlways')}</span>
        </li>
      </ul>
      {dropped.map(s => (
        <p key={s} className="text-[0.78rem] text-[color:var(--acf-c77700,#c77700)] mt-2 mb-0">⚠ {tc('dropped', { stage: tc(`${stageKey(s)}Title`) })}</p>
      ))}
    </div>
  )
}
