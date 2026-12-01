import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

// Berichte der Orga über Locations: gemeinsame Typen, Sterne, Formular und Anzeige (Übersichtsseite und Bereich in Locations).

export interface ReportOption { id?: string; name: string; price?: string | null; notes?: string | null; booked: boolean }
export interface LocationReport {
  id: string; locationId: string; locationName: string; authorId: string; authorName: string
  eventId?: string | null; eventTitle?: string | null; visitFrom: string; visitTo?: string | null
  title: string; text?: string | null; attendance?: number | null; idealMin?: number | null; idealMax?: number | null; idealNotes?: string | null
  ratingOverall?: number | null; ratingCommunication?: number | null; ratingAccommodation?: number | null
  ratingGrounds?: number | null; ratingCatering?: number | null; ratingValue?: number | null
  wouldBookAgain?: boolean | null; communicationNotes?: string | null; surroundings?: string | null
  pros?: string | null; cons?: string | null; tips?: string | null
  createdAt: string; updatedAt: string; options: ReportOption[]; canEdit: boolean
}
export interface Ratings { overall?: number | null; communication?: number | null; accommodation?: number | null; grounds?: number | null; catering?: number | null; value?: number | null }

export const RATING_KEYS = ['overall', 'communication', 'accommodation', 'grounds', 'catering', 'value'] as const
type RatingKey = typeof RATING_KEYS[number]
const field = (k: RatingKey) => `rating${k[0].toUpperCase()}${k.slice(1)}` as keyof LocationReport

export const inputCls = "block w-full px-[0.55rem] py-[0.55rem] mt-[2px] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm"
export const btnCls = "px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-50"
const labelCls = "text-xs text-[color:var(--acf-888888,#888888)]"

/** "2026-06-12" → "12.06.2026" (ohne Zeitzonen-Verschiebung) */
export function formatDate(d?: string | null) {
  if (!d) return ''
  const [y, m, day] = d.slice(0, 10).split('-')
  return `${day}.${m}.${y}`
}
export const visitRange = (r: { visitFrom: string; visitTo?: string | null }) =>
  r.visitTo && r.visitTo !== r.visitFrom ? `${formatDate(r.visitFrom)} – ${formatDate(r.visitTo)}` : formatDate(r.visitFrom)

/** Sterne zum Anzeigen (auch Durchschnitt mit Nachkommastelle). */
export function Stars({ value, size = 14 }: { value?: number | null; size?: number }) {
  if (value == null) return <span className="text-[color:var(--acf-555555,#555555)] text-xs">–</span>
  const full = Math.round(value)
  return (
    <span title={String(value)} style={{ fontSize: size, letterSpacing: 1 }} className="whitespace-nowrap">
      <span className="text-[color:var(--acf-f5c542,#f5c542)]">{'★'.repeat(full)}</span><span className="text-[color:var(--acf-444444,#444444)]">{'★'.repeat(5 - full)}</span>
      {!Number.isInteger(value) && <span className="text-[color:var(--acf-888888,#888888)] text-xs ml-1">{value.toFixed(1)}</span>}
    </span>
  )
}

function StarInput({ value, onChange, label }: { value: number | null; onChange: (v: number | null) => void; label: string }) {
  return (
    <div className="flex items-center justify-between gap-3 py-1">
      <span className="text-sm text-[color:var(--acf-cccccc,#cccccc)]">{label}</span>
      <span className="flex gap-[2px]" role="radiogroup" aria-label={label}>
        {[1, 2, 3, 4, 5].map(n => (
          <button key={n} type="button" role="radio" aria-checked={value === n} aria-label={`${n}`}
            onClick={() => onChange(value === n ? null : n)}
            className="bg-transparent border-0 p-0 cursor-pointer text-[20px] leading-none"
            style={{ color: value != null && n <= value ? 'var(--acf-f5c542,#f5c542)' : 'var(--acf-444444,#444444)' }}>★</button>
        ))}
      </span>
    </div>
  )
}

interface FormState {
  locationId: string; eventId: string; visitFrom: string; visitTo: string; title: string; text: string
  attendance: string; idealMin: string; idealMax: string; idealNotes: string
  ratings: Record<RatingKey, number | null>; wouldBookAgain: '' | 'yes' | 'no'
  communicationNotes: string; surroundings: string; pros: string; cons: string; tips: string; options: ReportOption[]
}

function initialState(r: LocationReport | undefined, locationId: string): FormState {
  const ratings = Object.fromEntries(RATING_KEYS.map(k => [k, (r?.[field(k)] as number | null | undefined) ?? null])) as Record<RatingKey, number | null>
  const s = (v?: string | number | null) => v == null ? '' : String(v)
  return {
    locationId: r?.locationId ?? locationId, eventId: r?.eventId ?? '', visitFrom: r?.visitFrom ?? new Date().toISOString().slice(0, 10),
    visitTo: s(r?.visitTo), title: s(r?.title), text: s(r?.text), attendance: s(r?.attendance), idealMin: s(r?.idealMin), idealMax: s(r?.idealMax),
    idealNotes: s(r?.idealNotes), ratings, wouldBookAgain: r?.wouldBookAgain == null ? '' : r.wouldBookAgain ? 'yes' : 'no',
    communicationNotes: s(r?.communicationNotes), surroundings: s(r?.surroundings), pros: s(r?.pros), cons: s(r?.cons), tips: s(r?.tips),
    options: r?.options.map(o => ({ ...o })) ?? [],
  }
}

/** Formular zum Schreiben/Ändern eines Berichts (Dialog). */
export function ReportForm({ report, locationId, locations, onClose, onSaved }: {
  report?: LocationReport; locationId?: string; locations: { id: string; name: string }[]; onClose: () => void; onSaved: () => void
}) {
  const { t } = useTranslation()
  const [f, setF] = useState<FormState>(() => initialState(report, locationId ?? ''))
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const { data: events } = useQuery({
    queryKey: ['admin-events-for-reports'],
    queryFn: () => apiClient.get<{ id: string; title: string; startDate: string; locationId?: string | null }[]>('/admin/events').then(r => r.data).catch(() => []),
  })
  const set = <K extends keyof FormState>(k: K, v: FormState[K]) => setF(s => ({ ...s, [k]: v }))
  const num = (v: string) => v.trim() === '' ? null : +v
  const txt = (v: string) => v.trim() === '' ? null : v

  async function save(e: React.FormEvent) {
    e.preventDefault()
    setSaving(true); setError(null)
    const body = {
      locationId: f.locationId, eventId: f.eventId || null, visitFrom: f.visitFrom, visitTo: f.visitTo || null, title: f.title, text: txt(f.text),
      attendance: num(f.attendance), idealMin: num(f.idealMin), idealMax: num(f.idealMax), idealNotes: txt(f.idealNotes),
      ...Object.fromEntries(RATING_KEYS.map(k => [field(k), f.ratings[k]])),
      wouldBookAgain: f.wouldBookAgain === '' ? null : f.wouldBookAgain === 'yes',
      communicationNotes: txt(f.communicationNotes), surroundings: txt(f.surroundings), pros: txt(f.pros), cons: txt(f.cons), tips: txt(f.tips),
      options: f.options.filter(o => o.name.trim()).map(o => ({ name: o.name, price: o.price || null, notes: o.notes || null, booked: o.booked })),
    }
    try {
      if (report) await apiClient.put(`/location-reports/${report.id}`, body)
      else await apiClient.post('/location-reports', body)
      onSaved()
    } catch (err: unknown) {
      setError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.locationReports.saveFailed'))
    } finally {
      setSaving(false)
    }
  }

  const area = (k: 'text' | 'communicationNotes' | 'surroundings' | 'pros' | 'cons' | 'tips' | 'idealNotes', rows = 3, hint?: string) => (
    <label className="block">
      <span className={labelCls}>{t(`admin.locationReports.${k}`)}{hint && <span className="ml-2 text-[color:var(--acf-555555,#555555)]">{hint}</span>}</span>
      <textarea value={f[k]} onChange={e => set(k, e.target.value)} rows={rows} className={`${inputCls} resize-y`} />
    </label>
  )
  const eventsHere = (events ?? []).filter(ev => !f.locationId || !ev.locationId || ev.locationId === f.locationId)

  return (
    <div className="fixed inset-0 z-[1000] flex items-start justify-center overflow-y-auto p-4" style={{ background: 'rgba(0,0,0,0.75)' }}>
      <form onSubmit={save} className="w-full max-w-[760px] my-6 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-333333,#333333)] rounded-xl p-5 sm:p-7 grid gap-4">
        <div className="flex items-center justify-between">
          <h2 className="m-0 text-[17px]">{report ? t('admin.locationReports.editTitle') : t('admin.locationReports.new')}</h2>
          <button type="button" onClick={onClose} aria-label={t('admin.locationReports.cancel')} className="bg-transparent border-0 text-[color:var(--acf-666666,#666666)] text-[22px] leading-none cursor-pointer">×</button>
        </div>

        <div className="grid gap-3 sm:grid-cols-2">
          <label className="block">
            <span className={labelCls}>{t('admin.locationReports.location')}</span>
            <select required value={f.locationId} onChange={e => set('locationId', e.target.value)} className={inputCls}>
              <option value="">–</option>
              {locations.map(l => <option key={l.id} value={l.id}>{l.name}</option>)}
            </select>
          </label>
          <label className="block">
            <span className={labelCls}>{t('admin.locationReports.event')}</span>
            <select value={f.eventId} onChange={e => set('eventId', e.target.value)} className={inputCls}>
              <option value="">{t('admin.locationReports.noEvent')}</option>
              {eventsHere.map(ev => <option key={ev.id} value={ev.id}>{ev.title} ({formatDate(ev.startDate)})</option>)}
            </select>
          </label>
          <label className="block sm:col-span-2">
            <span className={labelCls}>{t('admin.locationReports.titleField')}</span>
            <input required maxLength={200} value={f.title} onChange={e => set('title', e.target.value)} className={inputCls}
              placeholder={t('admin.locationReports.titlePlaceholder')} />
          </label>
          <label className="block">
            <span className={labelCls}>{t('admin.locationReports.visitFrom')}</span>
            <input type="date" required value={f.visitFrom} onChange={e => set('visitFrom', e.target.value)} className={inputCls} />
          </label>
          <label className="block">
            <span className={labelCls}>{t('admin.locationReports.visitTo')}</span>
            <input type="date" min={f.visitFrom} value={f.visitTo} onChange={e => set('visitTo', e.target.value)} className={inputCls} />
          </label>
        </div>

        {area('text', 6)}

        <fieldset className="border border-[color:var(--ac-333333,#333333)] rounded-lg p-4 m-0">
          <legend className="px-1 text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locationReports.occupancy')}</legend>
          <div className="grid gap-3 grid-cols-3">
            {(['attendance', 'idealMin', 'idealMax'] as const).map(k => (
              <label key={k} className="block">
                <span className={labelCls}>{t(`admin.locationReports.${k}`)}</span>
                <input type="number" min={0} inputMode="numeric" value={f[k]} onChange={e => set(k, e.target.value)} className={inputCls} />
              </label>
            ))}
          </div>
          <div className="mt-3">{area('idealNotes', 2, t('admin.locationReports.idealNotesHint'))}</div>
        </fieldset>

        <fieldset className="border border-[color:var(--ac-333333,#333333)] rounded-lg p-4 m-0">
          <legend className="px-1 text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locationReports.ratings')}</legend>
          <div className="grid gap-x-8 sm:grid-cols-2">
            {RATING_KEYS.map(k => (
              <StarInput key={k} label={t(`admin.locationReports.rating.${k}`)} value={f.ratings[k]}
                onChange={v => setF(s => ({ ...s, ratings: { ...s.ratings, [k]: v } }))} />
            ))}
          </div>
          <div className="flex items-center gap-4 mt-3 flex-wrap">
            <span className="text-sm text-[color:var(--acf-cccccc,#cccccc)]">{t('admin.locationReports.wouldBookAgain')}</span>
            {(['yes', 'no', ''] as const).map(v => (
              <label key={v || 'none'} className="flex items-center gap-1 text-sm cursor-pointer">
                <input type="radio" name="again" checked={f.wouldBookAgain === v} onChange={() => set('wouldBookAgain', v)} />
                {t(`admin.locationReports.again.${v || 'unknown'}`)}
              </label>
            ))}
          </div>
        </fieldset>

        {area('communicationNotes', 3, t('admin.locationReports.communicationHint'))}

        <fieldset className="border border-[color:var(--ac-333333,#333333)] rounded-lg p-4 m-0">
          <legend className="px-1 text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locationReports.options')}</legend>
          <p className="text-xs text-[color:var(--acf-666666,#666666)] mt-0 mb-2">{t('admin.locationReports.optionsHint')}</p>
          <div className="grid gap-2">
            {f.options.map((o, i) => {
              const upd = (p: Partial<ReportOption>) => set('options', f.options.map((x, j) => j === i ? { ...x, ...p } : x))
              return (
                <div key={i} className="grid gap-2 sm:grid-cols-[1.3fr_1fr_1.5fr_auto_auto] items-center bg-[color:var(--ac-111111,#111111)] rounded p-2">
                  <input placeholder={t('admin.locationReports.optionName')} value={o.name} onChange={e => upd({ name: e.target.value })} className={`${inputCls} !mt-0`} />
                  <input placeholder={t('admin.locationReports.optionPrice')} value={o.price ?? ''} onChange={e => upd({ price: e.target.value })} className={`${inputCls} !mt-0`} />
                  <input placeholder={t('admin.locationReports.optionNotes')} value={o.notes ?? ''} onChange={e => upd({ notes: e.target.value })} className={`${inputCls} !mt-0`} />
                  <label className="flex items-center gap-1 text-xs text-[color:var(--acf-aaaaaa,#aaaaaa)] whitespace-nowrap">
                    <input type="checkbox" checked={o.booked} onChange={e => upd({ booked: e.target.checked })} /> {t('admin.locationReports.optionBooked')}
                  </label>
                  <button type="button" onClick={() => set('options', f.options.filter((_, j) => j !== i))}
                    className="bg-transparent border-0 text-[color:var(--acf-ff6666,#ff6666)] text-xs cursor-pointer">{t('admin.locationReports.remove')}</button>
                </div>
              )
            })}
          </div>
          <button type="button" onClick={() => set('options', [...f.options, { name: '', price: '', notes: '', booked: false }])}
            className="mt-2 px-3 py-1.5 bg-[color:var(--ac-333333,#333333)] border-0 rounded text-sm text-[color:var(--acf-dddddd,#dddddd)] cursor-pointer">+ {t('admin.locationReports.addOption')}</button>
        </fieldset>

        {area('surroundings', 3, t('admin.locationReports.surroundingsHint'))}
        <div className="grid gap-3 sm:grid-cols-2">
          {area('pros', 3)}
          {area('cons', 3)}
        </div>
        {area('tips', 3)}

        {error && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0">{error}</p>}
        <div className="flex gap-3">
          <button type="submit" disabled={saving} className={btnCls}>{saving ? t('admin.locationReports.saving') : t('admin.locationReports.save')}</button>
          <button type="button" onClick={onClose} className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)]`}>{t('admin.locationReports.cancel')}</button>
        </div>
      </form>
    </div>
  )
}

/** Ein Bericht als Karte, aufklappbar mit allen Angaben. */
export function ReportCard({ report: r, showLocation, onEdit, onDelete }: {
  report: LocationReport; showLocation?: boolean; onEdit: () => void; onDelete: () => void
}) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [confirm, setConfirm] = useState(false)
  const block = (k: 'text' | 'communicationNotes' | 'surroundings' | 'pros' | 'cons' | 'tips', value?: string | null) => value ? (
    <div>
      <p className="text-xs text-[color:var(--acf-888888,#888888)] m-0 mb-1">{t(`admin.locationReports.${k}`)}</p>
      <p className="text-sm text-[color:var(--acf-dddddd,#dddddd)] m-0 whitespace-pre-line">{value}</p>
    </div>
  ) : null
  const ideal = r.idealMin != null || r.idealMax != null
    ? t('admin.locationReports.idealRange', { min: r.idealMin ?? '?', max: r.idealMax ?? '?' }) : null

  return (
    <article className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-333333,#333333)] rounded-lg">
      <button type="button" onClick={() => setOpen(o => !o)} aria-expanded={open}
        className="w-full text-left bg-transparent border-0 px-4 py-3 cursor-pointer text-[color:var(--acf-e8e8e8,#e8e8e8)] grid gap-1">
        <span className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
          <strong className="text-[0.95rem]">{r.title}</strong>
          <Stars value={r.ratingOverall} />
        </span>
        <span className="text-xs text-[color:var(--acf-888888,#888888)]">
          {showLocation && <><span className="text-[color:var(--acf-aaaabb,#aaaabb)]">{r.locationName}</span> · </>}
          {visitRange(r)} · {t('admin.locationReports.by', { name: r.authorName })}
          {r.eventTitle && <> · {r.eventTitle}</>}
          {r.wouldBookAgain != null && <> · {r.wouldBookAgain ? t('admin.locationReports.againYesShort') : t('admin.locationReports.againNoShort')}</>}
        </span>
      </button>
      {open && (
        <div className="px-4 pb-4 grid gap-4 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)] pt-3">
          {block('text', r.text)}
          <div className="grid gap-4 sm:grid-cols-2">
            <div>
              <p className="text-xs text-[color:var(--acf-888888,#888888)] m-0 mb-1">{t('admin.locationReports.occupancy')}</p>
              <p className="text-sm m-0">
                {r.attendance != null && <>{t('admin.locationReports.attendance')}: {r.attendance}<br /></>}
                {ideal && <>{t('admin.locationReports.ideal')}: {ideal}</>}
                {r.attendance == null && !ideal && '–'}
              </p>
              {r.idealNotes && <p className="text-xs text-[color:var(--acf-aaaaaa,#aaaaaa)] mt-1 mb-0 whitespace-pre-line">{r.idealNotes}</p>}
            </div>
            <div>
              <p className="text-xs text-[color:var(--acf-888888,#888888)] m-0 mb-1">{t('admin.locationReports.ratings')}</p>
              {RATING_KEYS.map(k => (
                <div key={k} className="flex justify-between gap-3 text-sm">
                  <span className="text-[color:var(--acf-bbbbbb,#bbbbbb)]">{t(`admin.locationReports.rating.${k}`)}</span>
                  <Stars value={r[field(k)] as number | null} />
                </div>
              ))}
            </div>
          </div>
          {block('communicationNotes', r.communicationNotes)}
          {r.options.length > 0 && (
            <div>
              <p className="text-xs text-[color:var(--acf-888888,#888888)] m-0 mb-1">{t('admin.locationReports.options')}</p>
              <ul className="m-0 pl-5 text-sm grid gap-1">
                {r.options.map(o => (
                  <li key={o.id ?? o.name}>
                    <strong>{o.name}</strong>{o.price && <> – {o.price}</>}
                    {o.booked && <span className="ml-2 text-[11px] px-1.5 py-[1px] rounded bg-[color:var(--ac-1d3b26,#1d3b26)] text-[color:var(--acf-88ff88,#88ff88)]">{t('admin.locationReports.optionBooked')}</span>}
                    {o.notes && <span className="block text-xs text-[color:var(--acf-999999,#999999)]">{o.notes}</span>}
                  </li>
                ))}
              </ul>
            </div>
          )}
          {block('surroundings', r.surroundings)}
          <div className="grid gap-4 sm:grid-cols-2">
            {block('pros', r.pros)}
            {block('cons', r.cons)}
          </div>
          {block('tips', r.tips)}
          {r.canEdit && (
            <div className="flex gap-3 items-center flex-wrap">
              <button type="button" onClick={onEdit} className="bg-transparent border-0 text-[color:var(--acf-8888ff,#8888ff)] text-sm cursor-pointer p-0">{t('admin.locationReports.edit')}</button>
              {!confirm
                ? <button type="button" onClick={() => setConfirm(true)} className="bg-transparent border-0 text-[color:var(--acf-ff8888,#ff8888)] text-sm cursor-pointer p-0">{t('admin.locationReports.delete')}</button>
                : <span className="flex items-center gap-2">
                    <span className="text-[color:var(--acf-ff8888,#ff8888)] text-sm">{t('admin.locationReports.reallyDelete')}</span>
                    <button type="button" onClick={onDelete} className="px-3 py-1 bg-[#6a1a1a] border border-[#aa2a2a] rounded text-[#ff9999] text-sm font-bold cursor-pointer">{t('admin.locationReports.yesDelete')}</button>
                    <button type="button" onClick={() => setConfirm(false)} className="px-3 py-1 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] text-sm cursor-pointer">{t('admin.locationReports.cancel')}</button>
                  </span>}
            </div>
          )}
        </div>
      )}
    </article>
  )
}
